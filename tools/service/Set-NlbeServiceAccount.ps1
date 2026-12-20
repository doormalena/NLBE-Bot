<#
.SYNOPSIS
	Runs the NLBE-Bot Windows service as the virtual account NT SERVICE\<ServiceName> with minimal rights, and moves its
	two secrets from the service's registry Environment value to that account's user secrets file (#33).

.DESCRIPTION
	Run once from an elevated PowerShell 7 on the server, and again to change something: it is safe to repeat. Use
	-WhatIf first to see every change it would make. Nothing about the machine is in the repository.

	What it does:
	 1. Registers the Event Log source the bot writes to (.NET Runtime, in the Application log) when it does not exist,
	    because a virtual account cannot create a source at runtime.
	 2. Asks for the Discord token and the Wargaming application ID with masked input (never as an argument, never
	    echoed, never logged) and writes them to the user secrets file of the service account:
	    <ServiceProfilesFolder>\<ServiceName>\AppData\Roaming\Microsoft\UserSecrets\<UserSecretsId>\secrets.json.
	    The id is read from NLBE-Bot.csproj (or -UserSecretsId). The folder and the file only allow SYSTEM, the
	    administrators and the service account (read). A secret that is already in the file is kept unless
	    -ResetSecrets is given; other settings in the file are kept.
	 3. Gives the service account Modify, and only that, on -ContentRoot (botstate.json, logs\, appsettings*.json).
	 4. Sets the service to run as NT SERVICE\<ServiceName> (sc.exe config obj=) with an unrestricted service SID.
	 5. Removes the Environment value from the service's registry key, but only when the secrets file holds both
	    secrets, so nothing is lost.

	It does not restart the service: do that afterwards (see the README). The updater (Deploy-NlbeBot.ps1) is not
	changed: its own account still can only query, start and stop the service and write to the install folder, and
	has no access to the secrets file or the registry value.

.PARAMETER ContentRoot
	The program folder of the service (the bot's content root). Default C:\ProgramData\NLBEBot.

.PARAMETER ServiceName
	The name of the Windows service; also the name of the virtual account and of its profile folder. Default NLBE-Bot.

.PARAMETER UserSecretsId
	The UserSecretsId of the bot. Default: read from NLBE-Bot\NLBE-Bot.csproj next to the tools folder.

.PARAMETER ServiceProfilesFolder
	The folder of the profiles of service accounts. Default C:\Windows\ServiceProfiles.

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
	[string] $UserSecretsId,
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

function Get-UserSecretsIdFromProject {
	<# Reads the UserSecretsId from the csproj of the bot, or from -UserSecretsId when given. #>
	$id = $UserSecretsId
	if (-not $id) {
		$project = Join-Path $PSScriptRoot '../../NLBE-Bot/NLBE-Bot.csproj'
		if (-not (Test-Path -LiteralPath $project)) {
			throw 'Could not find NLBE-Bot.csproj to read the UserSecretsId from; pass -UserSecretsId.'
		}
		$id = ([xml] (Get-Content -LiteralPath $project -Raw)).SelectSingleNode('//UserSecretsId').InnerText
	}
	if ($id -notmatch '^[0-9a-fA-F]{8}(-[0-9a-fA-F]{4}){3}-[0-9a-fA-F]{12}$') { throw "'$id' is not a valid UserSecretsId." }
	return $id
}

function Get-SecretsFolder {
	param([string] $Id)
	return Join-Path $ServiceProfilesFolder (Join-Path $ServiceName (Join-Path 'AppData' (Join-Path 'Roaming' (Join-Path 'Microsoft' (Join-Path 'UserSecrets' $Id)))))
}

function Read-ExistingSecret {
	<# The settings in the secrets file, as an ordered dictionary (empty when there is no file). #>
	param([string] $File)
	$settings = [ordered]@{}
	if (Test-Path -LiteralPath $File) {
		$json = Get-Content -LiteralPath $File -Raw | ConvertFrom-Json -AsHashtable
		foreach ($key in $json.Keys) { $settings[$key] = $json[$key] }
	}
	return $settings
}

function Set-RestrictedAcl {
	<# Only SYSTEM and the administrators (full control) and the service account (read) get access. #>
	[CmdletBinding(SupportsShouldProcess)]
	param([string] $Path, [string] $Account)
	if ($PSCmdlet.ShouldProcess($Path, "Restrict access to SYSTEM, Administrators and $Account (read)")) {
		$arguments = @($Path, '/inheritance:r', '/grant', '*S-1-5-18:(OI)(CI)F', '*S-1-5-32-544:(OI)(CI)F', "${Account}:(OI)(CI)R")
		if ((Invoke-IcaclsTool $arguments) -ne 0) { throw "icacls failed for $Path." }
	}
}

function Set-ServiceSecret {
	<# Prompts for the missing secrets and writes the secrets file. Returns $true when the file holds both secrets. #>
	[CmdletBinding(SupportsShouldProcess)]
	[OutputType([bool])]
	param([string] $Account)
	$folder = Get-SecretsFolder (Get-UserSecretsIdFromProject)
	$file = Join-Path $folder 'secrets.json'
	$settings = Read-ExistingSecret $file
	$changed = $false

	foreach ($key in $script:SecretKeys.Keys) {
		if ($settings.Contains($key) -and $settings[$key] -and -not $ResetSecrets) {
			Write-Step "$($script:SecretKeys[$key]) is already in the secrets file; kept (use -ResetSecrets to replace it)."
			continue
		}
		if ($WhatIfPreference) {
			Write-Step "WhatIf: would ask for the $($script:SecretKeys[$key]) and store it in the secrets file."
			continue
		}
		$value = Read-SecretValue "$($script:SecretKeys[$key]) (typed input is hidden)"
		if (-not $value) { throw "No value given for the $($script:SecretKeys[$key]); nothing was written." }
		$settings[$key] = $value
		$changed = $true
	}

	if ($changed -and $PSCmdlet.ShouldProcess($file, 'Write the secrets file')) {
		New-Item -ItemType Directory -Force $folder | Out-Null
		Set-RestrictedAcl -Path $folder -Account $Account
		[IO.File]::WriteAllText($file, ($settings | ConvertTo-Json), [Text.UTF8Encoding]::new($false))
		Set-RestrictedAcl -Path $file -Account $Account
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
		Write-Step "The service $ServiceName now runs as $Account (effective at its next start)."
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

	# 1. The Event Log source of the bot's Event Log provider.
	if (Test-EventLogSource $script:EventSource) {
		Write-Step "Event Log source '$($script:EventSource)' exists."
	}
	elseif ($PSCmdlet.ShouldProcess($script:EventSource, 'Register the Event Log source')) {
		Register-EventLogSource -Source $script:EventSource -LogName $script:EventLogName
		Write-Step "Registered the Event Log source '$($script:EventSource)'."
	}

	# 2. The secrets file in the profile of the service account.
	$secretsComplete = Set-ServiceSecret -Account $account

	# 3. The content root.
	if ($PSCmdlet.ShouldProcess($ContentRoot, "Grant Modify to $account")) {
		if ((Invoke-IcaclsTool @($ContentRoot, '/grant', "${account}:(OI)(CI)M")) -ne 0) { throw "icacls failed for $ContentRoot." }
		Write-Step "Modify on $ContentRoot for $account."
	}

	# 4. The service account.
	Set-ServiceAccount -Account $account

	# 5. The old place of the secrets.
	if (-not (Test-ServiceEnvironmentValue $ServiceName)) {
		Write-Step 'The service has no Environment value in the registry.'
	}
	elseif (-not $secretsComplete) {
		Write-Warning 'The registry Environment value is kept: the secrets file does not hold both secrets yet. Run the script again.'
	}
	elseif ($PSCmdlet.ShouldProcess("registry key of $ServiceName", 'Remove the Environment value')) {
		Clear-ServiceEnvironmentValue $ServiceName
		Write-Step 'Removed the Environment value from the registry key of the service.'
	}

	Write-Step 'Done. Next: restart the service, check botstate.json and the logs, and regenerate the Discord token (see the README).'
}

# The tests dot-source this file to reach the functions; only a real run sets up.
if ($MyInvocation.InvocationName -ne '.') {
	Set-ServiceAccountSetup
}
