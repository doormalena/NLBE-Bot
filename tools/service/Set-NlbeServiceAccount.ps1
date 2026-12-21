<#
.SYNOPSIS
	Runs the NLBE-Bot Windows service as the virtual account NT SERVICE\<ServiceName> with minimal rights, and moves its
	two secrets from the service's registry Environment value to that account's user secrets file (#33).

.DESCRIPTION
	Run once from an elevated PowerShell 7 on the server, and again to change something or to repair an earlier run: it
	is safe to repeat. Use -WhatIf first to see every change it would make. Nothing about the machine is in the repository.

	What it does:
	 1. Registers the Event Log source the bot writes to (.NET Runtime, in the Application log) when it does not exist,
	    because a virtual account cannot create a source at runtime.
	 2. Gives the service account Modify, and only that, on -ContentRoot (botstate.json, logs\, appsettings*.json).
	 3. Sets the service to run as NT SERVICE\<ServiceName> (sc.exe config obj=) with an unrestricted service SID.
	 4. Makes sure Windows has a profile for the account (the ProfileList in the registry). Windows creates it the first
	    time the service starts as the account, so the script starts the service once when there is none. A folder at
	    <ServiceProfilesFolder>\<ServiceName> that Windows did not register (an earlier version of this script created
	    it) makes Windows log the service on with a temporary profile, so the script moves it aside first and takes the
	    secrets over from it.
	 5. Asks for the Discord token and the Wargaming application ID with masked input (never as an argument, never
	    echoed, never logged) and writes them to the user secrets file in that profile:
	    <profile>\AppData\Roaming\Microsoft\UserSecrets\<UserSecretsId>\secrets.json. The folder and the file only
	    allow SYSTEM, the administrators and the service account (read); the script checks the file's access list
	    afterwards. A secret that is already in the file is kept unless -ResetSecrets is given; other settings are kept.
	 6. Removes the Environment value from the service's registry key (the old secrets, or an APPDATA override), but
	    only when the secrets file holds both secrets, so nothing is lost.
	 7. Restarts the service when something changed, so it runs with its account and secrets.

	The updater (Deploy-NlbeBot.ps1) is not changed: its own account still can only query, start and stop the service and
	write to the install folder, and has no access to the secrets file or the registry value.

.PARAMETER ContentRoot
	The program folder of the service (the bot's content root). Default C:\ProgramData\NLBEBot.

.PARAMETER ServiceName
	The name of the Windows service; also the name of the virtual account and of its profile folder. Default NLBE-Bot.

.PARAMETER UserSecretsId
	The UserSecretsId of the bot (the UserSecretsId in NLBE-Bot.csproj; a test keeps the default in step with it), so the
	script works from a copy of the tools folder without the repository.

.PARAMETER ServiceProfilesFolder
	The folder of the profiles of service accounts, where an unregistered profile folder is looked for. Default
	C:\Windows\ServiceProfiles.

.PARAMETER ResetSecrets
	Ask for both secrets again, also when they are already in the secrets file (for example after regenerating the token).

.EXAMPLE
	.\Set-NlbeServiceAccount.ps1 -WhatIf
#>
#Requires -Version 7.0
[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSReviewUnusedParameter', '', Justification = 'Used by the functions of this script.')]
[CmdletBinding(SupportsShouldProcess)]
param(
	[string] $ContentRoot = 'C:\ProgramData\NLBEBot',
	[ValidatePattern('^[A-Za-z0-9._-]{1,80}$')] [string] $ServiceName = 'NLBE-Bot',
	[string] $UserSecretsId = 'a2a1dbc7-2786-42fe-9349-55d40d0b3123',
	[string] $ServiceProfilesFolder = 'C:\Windows\ServiceProfiles',
	[switch] $ResetSecrets
)

$ErrorActionPreference = 'Stop'

$script:SecretKeys = [ordered]@{
	'NLBEBot:DiscordToken'          = 'Discord token'
	'NLBEBot:WotbApi:ApplicationId' = 'Wargaming application ID'
}
$script:EventSource = '.NET Runtime'
$script:EventLogName = 'Application'
$script:ProfileWaitSeconds = 60

function Write-Step {
	param([string] $Message)
	Write-Information $Message -InformationAction Continue
}

# Small wrappers around the machine, so the tests can replace them.

function Test-Administrator {
	if (-not $IsWindows) { return $false }
	$principal = [Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent())
	return $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

function Invoke-IcaclsTool {
	<# Runs icacls.exe and returns its exit code. #>
	param([string[]] $Arguments)
	& icacls.exe @Arguments | Out-Null
	return $LASTEXITCODE
}

function Invoke-ServiceControl {
	<# Runs sc.exe; returns the exit code. #>
	param([string[]] $Arguments)
	& sc.exe @Arguments | Out-Null
	return $LASTEXITCODE
}

function Get-ServiceStartName {
	param([string] $Name)
	return (Get-CimInstance -ClassName Win32_Service -Filter "Name='$Name'").StartName
}

function Invoke-ServiceRestart {
	param([string] $Name)
	Restart-Service -Name $Name -Force
}

function Invoke-ServiceStop {
	param([string] $Name)
	Stop-Service -Name $Name -Force
}

function Get-AccountSid {
	param([string] $Account)
	return ([Security.Principal.NTAccount] $Account).Translate([Security.Principal.SecurityIdentifier]).Value
}

function Get-ProfilePath {
	<# The profile folder Windows registered for the account (ProfileList), or $null when it has none. #>
	param([string] $Sid)
	if (-not $IsWindows) { return $null }
	$entry = Get-ItemProperty -Path "HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList\$Sid" -Name ProfileImagePath -ErrorAction SilentlyContinue
	if (-not $entry) { return $null }
	return [Environment]::ExpandEnvironmentVariables($entry.ProfileImagePath)
}

function Get-AclEntryCount {
	<# The number of entries in the access list of a file or folder. #>
	param([string] $Path)
	return @((Get-Acl -LiteralPath $Path).Access).Count
}

function Test-EventLogSource {
	param([string] $Source)
	if (-not $IsWindows) { return $true }
	return [Diagnostics.EventLog]::SourceExists($Source)
}

function Register-EventLogSource {
	param([string] $Source, [string] $LogName)
	[Diagnostics.EventLog]::CreateEventSource($Source, $LogName)
}

function Test-ServiceEnvironmentValue {
	param([string] $Name)
	if (-not $IsWindows) { return $false }
	return [bool] (Get-ItemProperty -Path "HKLM:\SYSTEM\CurrentControlSet\Services\$Name" -Name Environment -ErrorAction SilentlyContinue)
}

function Clear-ServiceEnvironmentValue {
	param([string] $Name)
	Remove-ItemProperty -Path "HKLM:\SYSTEM\CurrentControlSet\Services\$Name" -Name Environment
}

function Read-SecretValue {
	<# Masked input; returns the typed text, empty when nothing was typed. #>
	param([string] $Prompt)
	$secure = Read-Host -Prompt $Prompt -AsSecureString
	return (ConvertFrom-SecureString -SecureString $secure -AsPlainText).Trim()
}

function Read-SecretsFileText {
	param([string] $Path)
	return [IO.File]::ReadAllText($Path)
}

# The steps.

function Get-UserSecretsId {
	<# Returns -UserSecretsId, after checking that it is a GUID, so no path can be injected into the secrets folder. #>
	if ($UserSecretsId -notmatch '^[0-9a-fA-F]{8}(-[0-9a-fA-F]{4}){3}-[0-9a-fA-F]{12}$') { throw "'$UserSecretsId' is not a valid UserSecretsId." }
	return $UserSecretsId
}

function Get-SecretsFolder {
	param([string] $ProfilePath, [string] $Id)
	return Join-Path $ProfilePath (Join-Path 'AppData' (Join-Path 'Roaming' (Join-Path 'Microsoft' (Join-Path 'UserSecrets' $Id))))
}

function Read-ExistingSecret {
	<# The settings in a secrets file, as an ordered dictionary (empty when there is no file). An administrator who owns a
	file that an earlier version of this script left without any access entry gets read access first. #>
	param([string] $File)
	$settings = [ordered]@{}
	if (-not $File -or -not (Test-Path -LiteralPath $File)) { return $settings }
	try {
		$text = Read-SecretsFileText $File
	}
	catch {
		$denied = $false
		for ($exception = $_.Exception; $exception; $exception = $exception.InnerException) {
			if ($exception -is [UnauthorizedAccessException]) { $denied = $true }
		}
		if (-not $denied) { throw }
		if ((Invoke-IcaclsTool @($File, '/grant', '*S-1-5-32-544:F')) -ne 0) { throw "icacls failed for $File." }
		$text = Read-SecretsFileText $File
	}
	$json = $text | ConvertFrom-Json -AsHashtable
	foreach ($key in $json.Keys) { $settings[$key] = $json[$key] }
	return $settings
}

function Set-RestrictedAcl {
	<# Only SYSTEM and the administrators (full control) and the service account (read) get access. The inheritance flags
	are for a folder only: icacls accepts them for a file, but then grants nothing and leaves the file without access. #>
	[CmdletBinding(SupportsShouldProcess)]
	param([string] $Path, [string] $Account, [switch] $Folder)
	if ($PSCmdlet.ShouldProcess($Path, "Restrict access to SYSTEM, Administrators and $Account (read)")) {
		$flags = if ($Folder) { '(OI)(CI)' } else { '' }
		$arguments = @($Path, '/inheritance:r', '/grant', "*S-1-5-18:${flags}F", "*S-1-5-32-544:${flags}F", "${Account}:${flags}R")
		if ((Invoke-IcaclsTool $arguments) -ne 0) { throw "icacls failed for $Path." }
		if ((Get-AclEntryCount $Path) -lt 3) { throw "The access list of $Path does not hold the three entries; check it with icacls." }
	}
}

function Resolve-ServiceProfile {
	<# Returns the profile folder of the account; starts the service once when Windows has not created it yet. #>
	[CmdletBinding(SupportsShouldProcess)]
	[OutputType([string])]
	param([string] $Account)
	$sid = Get-AccountSid $Account
	$path = Get-ProfilePath $sid
	if ($path) {
		Write-Step "The profile of $Account is $path."
		return $path
	}

	$expected = Join-Path $ServiceProfilesFolder $ServiceName
	if (Test-Path -LiteralPath $expected) {
		$aside = "$ServiceName.unregistered-$(Get-Date -Format 'yyyyMMddHHmmss')"
		if ($PSCmdlet.ShouldProcess($expected, "Stop the service and move the folder Windows did not register as a profile aside, to $aside")) {
			Invoke-ServiceStop $ServiceName
			Rename-Item -LiteralPath $expected -NewName $aside
			$script:SetAsideFolder = Join-Path $ServiceProfilesFolder $aside
			Write-Step "Moved $expected aside to ${aside}: Windows did not register it as a profile, so it gave the service a temporary profile."
		}
	}
	if (-not $PSCmdlet.ShouldProcess("service $ServiceName", "Start it once, so Windows creates the profile of $Account")) {
		return $expected
	}
	try {
		Invoke-ServiceRestart $ServiceName
	}
	catch {
		# The bot may stop at once without its secrets; Windows has created the profile by then.
		Write-Step "The service did not keep running ($($_.Exception.Message)); that is expected without secrets."
	}
	for ($second = 0; -not ($path = Get-ProfilePath $sid) -and $second -lt $script:ProfileWaitSeconds; $second++) {
		Start-Sleep -Seconds 1
	}
	if (-not $path) { throw "Windows did not create a profile for $Account; see the User Profile Service events in the Application log." }
	$script:Changed = $true
	Write-Step "Windows created the profile of ${Account}: $path."
	return $path
}

function Set-ServiceSecret {
	<# Prompts for the missing secrets and writes the secrets file. Returns $true when the file holds both secrets. #>
	[CmdletBinding(SupportsShouldProcess)]
	[OutputType([bool])]
	param([string] $Account, [string] $ProfilePath)
	$id = Get-UserSecretsId
	$folder = Get-SecretsFolder $ProfilePath $id
	$file = Join-Path $folder 'secrets.json'
	$settings = Read-ExistingSecret $file
	$setAside = if ($script:SetAsideFolder) { Read-ExistingSecret (Join-Path (Get-SecretsFolder $script:SetAsideFolder $id) 'secrets.json') } else { @{} }
	$changed = $false

	foreach ($key in $script:SecretKeys.Keys) {
		$name = $script:SecretKeys[$key]
		if ($settings.Contains($key) -and $settings[$key] -and -not $ResetSecrets) {
			Write-Step "$name is already in the secrets file; kept (use -ResetSecrets to replace it)."
			continue
		}
		if ($setAside.Contains($key) -and $setAside[$key] -and -not $ResetSecrets) {
			$settings[$key] = $setAside[$key]
			$changed = $true
			Write-Step "$name taken over from the folder that was moved aside."
			continue
		}
		if ($WhatIfPreference) {
			Write-Step "WhatIf: would ask for the $name and store it in the secrets file."
			continue
		}
		$value = Read-SecretValue "$name (typed input is hidden)"
		if (-not $value) { throw "No value given for the $name; nothing was written." }
		$settings[$key] = $value
		$changed = $true
	}

	if ($changed -and $PSCmdlet.ShouldProcess($file, 'Write the secrets file')) {
		New-Item -ItemType Directory -Force $folder | Out-Null
		Set-RestrictedAcl -Path $folder -Account $Account -Folder
		[IO.File]::WriteAllText($file, ($settings | ConvertTo-Json), [Text.UTF8Encoding]::new($false))
		Set-RestrictedAcl -Path $file -Account $Account
		$script:Changed = $true
		Write-Step "Wrote the secrets file (values not shown): $file"
	}

	foreach ($key in $script:SecretKeys.Keys) {
		if (-not ($settings.Contains($key) -and $settings[$key])) { return $false }
	}
	return $true
}

function Set-ServiceAccount {
	[CmdletBinding(SupportsShouldProcess)]
	param([string] $Account)
	if ((Get-ServiceStartName $ServiceName) -eq $Account) {
		Write-Step "The service $ServiceName already runs as $Account."
		return
	}
	if ($PSCmdlet.ShouldProcess("service $ServiceName", "Run it as $Account")) {
		if ((Invoke-ServiceControl @('config', $ServiceName, 'obj=', $Account)) -ne 0) { throw "sc.exe config failed for $ServiceName." }
		if ((Invoke-ServiceControl @('sidtype', $ServiceName, 'unrestricted')) -ne 0) { throw "sc.exe sidtype failed for $ServiceName." }
		$script:Changed = $true
		Write-Step "The service $ServiceName now runs as $Account."
	}
}

function Set-ServiceAccountSetup {
	[CmdletBinding(SupportsShouldProcess)]
	param()
	if (-not $WhatIfPreference -and -not (Test-Administrator)) {
		throw 'Run this script from an elevated PowerShell 7 on Windows (or use -WhatIf).'
	}
	if (-not (Test-Path -LiteralPath $ContentRoot)) { throw "The content root '$ContentRoot' does not exist; install the bot first (see the README)." }
	if (-not (Get-Service -Name $ServiceName -ErrorAction SilentlyContinue)) { throw "The service '$ServiceName' does not exist." }
	$account = "NT SERVICE\$ServiceName"
	$script:Changed = $false
	$script:SetAsideFolder = $null

	# 1. The Event Log source of the bot's Event Log provider.
	if (Test-EventLogSource $script:EventSource) {
		Write-Step "Event Log source '$($script:EventSource)' exists."
	}
	elseif ($PSCmdlet.ShouldProcess($script:EventSource, 'Register the Event Log source')) {
		Register-EventLogSource -Source $script:EventSource -LogName $script:EventLogName
		Write-Step "Registered the Event Log source '$($script:EventSource)'."
	}

	# 2. The content root.
	if ($PSCmdlet.ShouldProcess($ContentRoot, "Grant Modify to $account")) {
		if ((Invoke-IcaclsTool @($ContentRoot, '/grant', "${account}:(OI)(CI)M")) -ne 0) { throw "icacls failed for $ContentRoot." }
		Write-Step "Modify on $ContentRoot for $account."
	}

	# 3. The service account.
	Set-ServiceAccount -Account $account

	# 4. The profile of the service account.
	$profilePath = Resolve-ServiceProfile -Account $account

	# 5. The secrets file in that profile.
	$secretsComplete = Set-ServiceSecret -Account $account -ProfilePath $profilePath

	# 6. The old place of the secrets.
	if (-not (Test-ServiceEnvironmentValue $ServiceName)) {
		Write-Step 'The service has no Environment value in the registry.'
	}
	elseif (-not $secretsComplete) {
		Write-Warning 'The registry Environment value is kept: the secrets file does not hold both secrets yet. Run the script again.'
	}
	elseif ($PSCmdlet.ShouldProcess("registry key of $ServiceName", 'Remove the Environment value')) {
		Clear-ServiceEnvironmentValue $ServiceName
		$script:Changed = $true
		Write-Step 'Removed the Environment value from the registry key of the service.'
	}

	# 7. Run with the new account and secrets.
	if ($script:Changed -and $PSCmdlet.ShouldProcess("service $ServiceName", 'Restart it')) {
		Invoke-ServiceRestart $ServiceName
		Write-Step "Restarted the service $ServiceName."
	}

	if ($script:SetAsideFolder) {
		Write-Warning "$($script:SetAsideFolder) still holds a copy of the secrets file. Delete it once the bot runs: Remove-Item -Recurse -Force '$($script:SetAsideFolder)'"
	}
	Write-Step 'Done. Next: check the logs and botstate.json, and regenerate the Discord token if it was ever in the registry (see the README).'
}

# The tests dot-source this file to reach the functions; only a real run sets up.
if ($MyInvocation.InvocationName -ne '.') {
	Set-ServiceAccountSetup
}
