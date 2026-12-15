<#
.SYNOPSIS
	Installs the NLBE-Bot updater (Deploy-NlbeBot.ps1) on the server: a dedicated local account with minimal rights and
	a scheduled task that runs the updater every 5 minutes and at startup.

.DESCRIPTION
	Run once from an elevated PowerShell 7, and again to change something: it is safe to repeat. Use -WhatIf first to
	see every change it would make. Nothing about the machine is in the repository: all locations are parameters.

	What it sets up:
	 1. A local account (-AccountName) that no one knows the password of: a random password is generated on every run,
	    handed to the task and discarded. The account cannot be used to sign in interactively when you also follow the
	    manual step in the README (deny the log on rights). It is not an administrator and not the bot's account.
	 2. The updater's scripts in <StateFolder>\bin, writable by administrators only, so the account cannot change the
	    code the task runs. The account's own folders (state, work) are in <StateFolder>.
	 3. Modify rights, and only these, for the account on: the program folder (-InstallFolder), the backup folder
	    (-BackupFolder) and the state folder (-StateFolder).
	 4. The right to query, start and stop the one service (-ServiceName), by adding an entry for the account to the
	    service's security descriptor (sc.exe sdset). Not the right to reconfigure, delete or change the permissions of
	    the service.
	 5. The scheduled task 'NLBE-Bot deploy': every 5 minutes and at startup, one instance at a time, 30 minutes at most.

	What it deliberately does NOT do (#33): the account gets no access to the service profile that holds the bot's user
	secrets (C:\Windows\ServiceProfiles\<service account>), none to the service's registry key, and no administrator or
	service-account rights. It warns when the service's registry key still has an Environment value (the secrets of
	before #33): any local user can read that, so move the secrets first.

	Needs: PowerShell 7 (the task runs pwsh), the GitHub CLI (gh) installed for all users and in the PATH of the account,
	and the bot already installed as a service (see the README).

.PARAMETER InstallFolder
	The program folder of the service (the bot's content root).

.PARAMETER BackupFolder
	Where the updater keeps its backups. Outside of InstallFolder.

.PARAMETER ServiceName
	The name of the Windows service of the bot.

.PARAMETER StateFolder
	The updater's own folder (scripts, failed versions, lock, downloads). Outside of InstallFolder.

.PARAMETER AccountName
	The local account the task runs as. Created when it does not exist. Default svc-nlbe-deploy.

.PARAMETER TaskName
	The name of the scheduled task. Default 'NLBE-Bot deploy'.

.PARAMETER ReadyTimeoutSeconds
	Passed on to the updater. Default 180.

.PARAMETER Uninstall
	Removes the scheduled task (and nothing else: the account, the rights and the folders stay; see the README).

.EXAMPLE
	.\Install-NlbeDeployTask.ps1 -InstallFolder <InstallFolder> -BackupFolder <BackupFolder> -ServiceName <ServiceName> -StateFolder <StateFolder> -WhatIf
#>
#Requires -Version 7.0
[CmdletBinding(SupportsShouldProcess)]
param(
	[Parameter(Mandatory)] [string] $InstallFolder,
	[Parameter(Mandatory)] [string] $BackupFolder,
	[Parameter(Mandatory)] [string] $ServiceName,
	[Parameter(Mandatory)] [string] $StateFolder,
	[ValidatePattern('^[A-Za-z0-9._-]{1,20}$')] [string] $AccountName = 'svc-nlbe-deploy',
	[string] $TaskName = 'NLBE-Bot deploy',
	[int] $ReadyTimeoutSeconds = 180,
	[switch] $Uninstall
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'NlbeDeploy.Functions.ps1')

function Write-Step {
	param([string] $Message)
	Write-Information $Message -InformationAction Continue
}

function Test-Administrator {
	if (-not $IsWindows) { return $false }
	$principal = [Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent())
	return $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

function Get-RandomPassword {
	$bytes = [byte[]]::new(48)
	[Security.Cryptography.RandomNumberGenerator]::Fill($bytes)
	# Letters and digits plus a fixed tail that satisfies the complexity policy.
	return ([Convert]::ToBase64String($bytes) -replace '[^A-Za-z0-9]', '').Substring(0, 32) + 'aA1!'
}

function Grant-Modify {
	[CmdletBinding(SupportsShouldProcess)]
	param([string] $Path, [string] $Account)
	if ($PSCmdlet.ShouldProcess($Path, "Grant Modify to $Account")) {
		New-Item -ItemType Directory -Force $Path | Out-Null
		& icacls.exe $Path /grant "${Account}:(OI)(CI)M" | Out-Null
		if ($LASTEXITCODE -ne 0) { throw "icacls failed for $Path." }
		Write-Step "Modify on $Path for $Account."
	}
}

if (-not $WhatIfPreference -and -not (Test-Administrator)) {
	throw 'Run this script from an elevated PowerShell 7 on Windows (or use -WhatIf).'
}

if ($Uninstall) {
	if ($PSCmdlet.ShouldProcess($TaskName, 'Remove the scheduled task')) {
		Unregister-ScheduledTask -TaskName $TaskName -Confirm:$false -ErrorAction SilentlyContinue
		Write-Step "Removed the task '$TaskName' (the account, the rights and the folders are left as they are)."
	}
	return
}

foreach ($path in $InstallFolder, $BackupFolder, $StateFolder) {
	if (-not [IO.Path]::IsPathRooted($path)) { throw "'$path' is not an absolute path." }
}
$install = [IO.Path]::GetFullPath($InstallFolder).TrimEnd('\') + '\'
foreach ($path in $BackupFolder, $StateFolder) {
	if (([IO.Path]::GetFullPath($path).TrimEnd('\') + '\').StartsWith($install, [StringComparison]::OrdinalIgnoreCase)) {
		throw "'$path' must not be inside the install folder."
	}
}
if (-not (Test-Path -LiteralPath $InstallFolder)) { throw 'The install folder does not exist; install the bot first (see the README).' }
if (-not (Get-Service -Name $ServiceName -ErrorAction SilentlyContinue)) { throw "The service '$ServiceName' does not exist." }

$pwsh = (Get-Process -Id $PID).Path
$machineAccount = "$env:COMPUTERNAME\$AccountName"

# 1. The account.
$password = Get-RandomPassword
$securePassword = [Security.SecureString]::new()
foreach ($character in $password.ToCharArray()) { $securePassword.AppendChar($character) }
if (Get-LocalUser -Name $AccountName -ErrorAction SilentlyContinue) {
	if ($PSCmdlet.ShouldProcess($AccountName, 'Set a new random password')) {
		Set-LocalUser -Name $AccountName -Password $securePassword
		Write-Step "Account $AccountName exists; its password was replaced by a new random one."
	}
}
elseif ($PSCmdlet.ShouldProcess($AccountName, 'Create the local account')) {
	New-LocalUser -Name $AccountName -Password $securePassword -PasswordNeverExpires -UserMayNotChangePassword `
		-Description 'Runs the NLBE-Bot updater. Minimal rights.' | Out-Null
	Write-Step "Created the local account $AccountName."
}
$sid = $null
if (-not $WhatIfPreference -or (Get-LocalUser -Name $AccountName -ErrorAction SilentlyContinue)) {
	$sid = (Get-LocalUser -Name $AccountName).SID.Value
}

# 2. The scripts: readable, not writable, for the account.
$bin = Join-Path $StateFolder 'bin'
if ($PSCmdlet.ShouldProcess($bin, 'Copy the updater scripts and make the folder read-only for the account')) {
	New-Item -ItemType Directory -Force $bin | Out-Null
	Copy-Item (Join-Path $PSScriptRoot 'Deploy-NlbeBot.ps1'), (Join-Path $PSScriptRoot 'NlbeDeploy.Functions.ps1') $bin -Force
	& icacls.exe $bin /inheritance:r /grant '*S-1-5-32-544:(OI)(CI)F' '*S-1-5-18:(OI)(CI)F' "${machineAccount}:(OI)(CI)RX" | Out-Null
	if ($LASTEXITCODE -ne 0) { throw "icacls failed for $bin." }
	Write-Step "Copied the scripts to $bin (full control for administrators and SYSTEM, read for $AccountName)."
}

# 3. Folder rights.
Grant-Modify -Path $StateFolder -Account $machineAccount
Grant-Modify -Path $BackupFolder -Account $machineAccount
Grant-Modify -Path $InstallFolder -Account $machineAccount

# 4. The service: query, start and stop only.
if ($sid -and $PSCmdlet.ShouldProcess("service $ServiceName", "Allow $machineAccount to query, start and stop it")) {
	$current = (& sc.exe sdshow $ServiceName | Where-Object { $_ -match '^D:' } | Select-Object -First 1)
	if (-not $current) { throw "Could not read the security descriptor of $ServiceName." }
	$wanted = Get-ServiceDescriptorWithAce -Descriptor $current -Sid $sid
	if ($wanted -ne $current) {
		& sc.exe sdset $ServiceName $wanted | Out-Null
		if ($LASTEXITCODE -ne 0) { throw "sc.exe sdset failed for $ServiceName." }
		Write-Step "Allowed $machineAccount to query, start and stop the service."
	}
	else {
		Write-Step "$machineAccount already may query, start and stop the service."
	}
}

# 5. Warn about secrets this account could read.
$serviceKey = "HKLM:\SYSTEM\CurrentControlSet\Services\$ServiceName"
if ($IsWindows -and (Get-ItemProperty -Path $serviceKey -Name Environment -ErrorAction SilentlyContinue)) {
	Write-Warning "The registry key of the service still has an Environment value. Any local user, also $AccountName, can read it. Move the secrets to the service account's user secrets and remove the value first (#33)."
}

# 6. The task.
$arguments = "-NoProfile -NonInteractive -ExecutionPolicy Bypass -File `"$(Join-Path $bin 'Deploy-NlbeBot.ps1')`"" +
	" -InstallFolder `"$InstallFolder`" -BackupFolder `"$BackupFolder`" -ServiceName `"$ServiceName`"" +
	" -StateFolder `"$StateFolder`" -ReadyTimeoutSeconds $ReadyTimeoutSeconds"
if ($PSCmdlet.ShouldProcess($TaskName, "Register the scheduled task as $machineAccount")) {
	$action = New-ScheduledTaskAction -Execute $pwsh -Argument $arguments -WorkingDirectory $bin
	$triggers = @(
		(New-ScheduledTaskTrigger -AtStartup),
		(New-ScheduledTaskTrigger -Once -At (Get-Date) -RepetitionInterval (New-TimeSpan -Minutes 5))
	)
	$settings = New-ScheduledTaskSettingsSet -MultipleInstances IgnoreNew -ExecutionTimeLimit (New-TimeSpan -Minutes 30) `
		-StartWhenAvailable -RunOnlyIfNetworkAvailable -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries
	Register-ScheduledTask -TaskName $TaskName -Action $action -Trigger $triggers -Settings $settings `
		-User $machineAccount -Password $password -RunLevel Limited -Force | Out-Null
	Write-Step "Registered the task '$TaskName': every 5 minutes and at startup, as $machineAccount."
}
$password = $null

Write-Step 'Done. Remaining manual steps (see the README): deny interactive and remote log on for the account, check gh is reachable for it, run the updater once by hand with -WhatIf.'
