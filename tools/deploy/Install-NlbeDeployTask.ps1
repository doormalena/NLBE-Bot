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
	 5. The right to log on as a batch job, without which Windows never starts the task.
	 6. The scheduled task 'NLBE-Bot deploy': every 5 minutes and at startup, at normal priority, one instance at
	    a time, 30 minutes at most.

	What it deliberately does NOT do (#33): the account gets no access to the service profile that holds the bot's user
	secrets (C:\Windows\ServiceProfiles\<service account>), none to the service's registry key, and no administrator or
	service-account rights. It warns when the Environment value in the service's registry key can hold secrets (as before
	#33): any local user can read that, so move the secrets first. A value with only APPDATA, a folder path, is fine.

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
[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSReviewUnusedParameter', '', Justification = 'Used by the functions of this script.')]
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

# Normal. Without it, Windows uses 7 (background), and the bot is offline longer when the server is busy during an update.
$script:TaskPriority = 4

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
	<# Runs sc.exe; returns the output lines and the exit code. #>
	param([string[]] $Arguments)
	$output = @(& sc.exe @Arguments)
	return [pscustomobject]@{ Output = $output; ExitCode = $LASTEXITCODE }
}

function Add-BatchLogonRight {
	<# Gives an account "Log on as a batch job" (SeBatchLogonRight), next to the rights and accounts that are there. Windows has no cmdlet or tool that only adds a right. #>
	param([string] $Sid)
	Add-Type -Namespace NlbeDeploy -Name AccountRights -MemberDefinition @'
[StructLayout(LayoutKind.Sequential)]
struct ObjectAttributes { public int Length; public IntPtr RootDirectory, ObjectName; public uint Attributes; public IntPtr SecurityDescriptor, SecurityQualityOfService; }

[StructLayout(LayoutKind.Sequential)]
struct UnicodeString { public ushort Length, MaximumLength; [MarshalAs(UnmanagedType.LPWStr)] public string Buffer; }

[DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
static extern bool ConvertStringSidToSidW(string text, out IntPtr sid);

[DllImport("kernel32.dll")]
static extern IntPtr LocalFree(IntPtr memory);

[DllImport("advapi32.dll")]
static extern uint LsaOpenPolicy(IntPtr systemName, ref ObjectAttributes attributes, uint access, out IntPtr policy);

[DllImport("advapi32.dll")]
static extern uint LsaAddAccountRights(IntPtr policy, IntPtr sid, UnicodeString[] rights, uint count);

[DllImport("advapi32.dll")]
static extern int LsaNtStatusToWinError(uint status);

[DllImport("advapi32.dll")]
static extern uint LsaClose(IntPtr policy);

// Returns the Windows error code, 0 when it succeeded.
public static int Add(string account, string right)
{
	IntPtr sid;
	if (!ConvertStringSidToSidW(account, out sid)) { return Marshal.GetLastWin32Error(); }
	ObjectAttributes attributes = new ObjectAttributes();
	IntPtr policy;
	uint status = LsaOpenPolicy(IntPtr.Zero, ref attributes, 0x810, out policy); // POLICY_CREATE_ACCOUNT | POLICY_LOOKUP_NAMES
	if (status == 0)
	{
		UnicodeString name = new UnicodeString { Buffer = right, Length = (ushort)(right.Length * 2), MaximumLength = (ushort)(right.Length * 2 + 2) };
		status = LsaAddAccountRights(policy, sid, new[] { name }, 1);
		LsaClose(policy);
	}
	LocalFree(sid);
	return LsaNtStatusToWinError(status);
}
'@
	$code = [NlbeDeploy.AccountRights]::Add($Sid, 'SeBatchLogonRight')
	if ($code -ne 0) { throw "The right to log on as a batch job could not be given: $([ComponentModel.Win32Exception]::new($code).Message)" }
}

function Get-ServiceEnvironmentEntry {
	<# The 'NAME=value' entries of the Environment value in the registry key of the service. They can hold secrets: never show them. #>
	param([string] $Name)
	if (-not $IsWindows) { return }
	return (Get-ItemProperty -Path "HKLM:\SYSTEM\CurrentControlSet\Services\$Name" -Name Environment -ErrorAction SilentlyContinue).Environment
}

function Get-PossibleSecretName {
	<# The names of the entries that can hold a secret: all, except APPDATA, which only holds the folder of the user secrets. Text without a name can be a secret itself, so it is not shown. #>
	param([string[]] $Entry)
	foreach ($item in $Entry | Where-Object { $_ }) {
		$name, $value = $item -split '=', 2
		if ($null -eq $value) { 'an entry without a name' }
		elseif ($name -ne 'APPDATA') { $name }
	}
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
		if ((Invoke-IcaclsTool @($Path, '/grant', "${Account}:(OI)(CI)M")) -ne 0) { throw "icacls failed for $Path." }
		Write-Step "Modify on $Path for $Account."
	}
}

function Set-DeployAccount {
	<# Creates the account, or gives an existing one a new random password. Returns the password. #>
	[CmdletBinding(SupportsShouldProcess)]
	[OutputType([string])]
	param()
	$plain = Get-RandomPassword
	$secureText = [Security.SecureString]::new()
	foreach ($character in $plain.ToCharArray()) { $secureText.AppendChar($character) }
	if (Get-LocalUser -Name $AccountName -ErrorAction SilentlyContinue) {
		if ($PSCmdlet.ShouldProcess($AccountName, 'Set a new random password')) {
			Set-LocalUser -Name $AccountName -Password $secureText
			Write-Step "Account $AccountName exists; its password was replaced by a new random one."
		}
	}
	elseif ($PSCmdlet.ShouldProcess($AccountName, 'Create the local account')) {
		New-LocalUser -Name $AccountName -Password $secureText -PasswordNeverExpires -UserMayNotChangePassword `
			-Description 'Runs the NLBE-Bot updater. Minimal rights.' | Out-Null
		Write-Step "Created the local account $AccountName."
	}
	return $plain
}

function Grant-ServiceControl {
	<# Adds the account's entry to the service's security descriptor: query, start and stop only. #>
	[CmdletBinding(SupportsShouldProcess)]
	param([string] $Sid, [string] $MachineAccount)
	if ($Sid -and $PSCmdlet.ShouldProcess("service $ServiceName", "Allow $MachineAccount to query, start and stop it")) {
		$current = (Invoke-ServiceControl @('sdshow', $ServiceName)).Output | Where-Object { $_ -match '^D:' } | Select-Object -First 1
		if (-not $current) { throw "Could not read the security descriptor of $ServiceName." }
		$wanted = Get-ServiceDescriptorWithAce -Descriptor $current -Sid $Sid
		if ($wanted -ne $current) {
			if ((Invoke-ServiceControl @('sdset', $ServiceName, $wanted)).ExitCode -ne 0) { throw "sc.exe sdset failed for $ServiceName." }
			Write-Step "Allowed $MachineAccount to query, start and stop the service."
		}
		else {
			Write-Step "$MachineAccount already may query, start and stop the service."
		}
	}
}

function Grant-BatchLogon {
	<# Without this right, Windows registers the task but never starts it: it only gives the right by itself when the task is made in the Task Scheduler window. #>
	[CmdletBinding(SupportsShouldProcess)]
	param([string] $Sid, [string] $MachineAccount)
	if ($PSCmdlet.ShouldProcess($MachineAccount, 'Allow the account to log on as a batch job')) {
		Add-BatchLogonRight -Sid $Sid
		Write-Step "Allowed $MachineAccount to log on as a batch job."
	}
}

function Register-DeployTask {
	[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSAvoidUsingPlainTextForPassword', '', Justification = 'Register-ScheduledTask takes the password of the account as plain text.')]
	[CmdletBinding(SupportsShouldProcess)]
	param([string] $Bin, [string] $MachineAccount, [string] $AccountSecret)
	$pwsh = (Get-Process -Id $PID).Path
	$arguments = "-NoProfile -NonInteractive -ExecutionPolicy Bypass -File `"$(Join-Path $Bin 'Deploy-NlbeBot.ps1')`"" +
		" -InstallFolder `"$InstallFolder`" -BackupFolder `"$BackupFolder`" -ServiceName `"$ServiceName`"" +
		" -StateFolder `"$StateFolder`" -ReadyTimeoutSeconds $ReadyTimeoutSeconds"
	if ($PSCmdlet.ShouldProcess($TaskName, "Register the scheduled task as $MachineAccount")) {
		$action = New-ScheduledTaskAction -Execute $pwsh -Argument $arguments -WorkingDirectory $Bin
		$triggers = @(
			(New-ScheduledTaskTrigger -AtStartup),
			(New-ScheduledTaskTrigger -Once -At (Get-Date) -RepetitionInterval (New-TimeSpan -Minutes 5))
		)
		$settings = New-ScheduledTaskSettingsSet -Priority $script:TaskPriority -MultipleInstances IgnoreNew -ExecutionTimeLimit (New-TimeSpan -Minutes 30) `
			-StartWhenAvailable -RunOnlyIfNetworkAvailable -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries
		Register-ScheduledTask -TaskName $TaskName -Action $action -Trigger $triggers -Settings $settings `
			-User $MachineAccount -Password $AccountSecret -RunLevel Limited -Force | Out-Null
		Write-Step "Registered the task '$TaskName': every 5 minutes and at startup, as $MachineAccount."
	}
}

function Assert-InstallTarget {
	<# Throws when the folders or the service cannot be used. #>
	foreach ($path in $InstallFolder, $BackupFolder, $StateFolder) {
		if (-not [IO.Path]::IsPathRooted($path)) { throw "'$path' is not an absolute path." }
	}
	$separator = [IO.Path]::DirectorySeparatorChar
	$install = [IO.Path]::GetFullPath($InstallFolder).TrimEnd('\', '/') + $separator
	foreach ($path in $BackupFolder, $StateFolder) {
		if (([IO.Path]::GetFullPath($path).TrimEnd('\', '/') + $separator).StartsWith($install, [StringComparison]::OrdinalIgnoreCase)) {
			throw "'$path' must not be inside the install folder."
		}
	}
	if (-not (Test-Path -LiteralPath $InstallFolder)) { throw 'The install folder does not exist; install the bot first (see the README).' }
	if (-not (Get-Service -Name $ServiceName -ErrorAction SilentlyContinue)) { throw "The service '$ServiceName' does not exist." }
}

function Install-DeployTask {
	[CmdletBinding(SupportsShouldProcess)]
	param()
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

	Assert-InstallTarget

	$machineAccount = "$env:COMPUTERNAME\$AccountName"

	# 1. The account.
	$accountSecret = Set-DeployAccount
	$sid = $null
	if (-not $WhatIfPreference -or (Get-LocalUser -Name $AccountName -ErrorAction SilentlyContinue)) {
		$sid = (Get-LocalUser -Name $AccountName).SID.Value
	}

	# 2. The scripts: readable, not writable, for the account.
	$bin = Join-Path $StateFolder 'bin'
	if ($PSCmdlet.ShouldProcess($bin, 'Copy the updater scripts and make the folder read-only for the account')) {
		New-Item -ItemType Directory -Force $bin | Out-Null
		Copy-Item (Join-Path $PSScriptRoot 'Deploy-NlbeBot.ps1'), (Join-Path $PSScriptRoot 'NlbeDeploy.Functions.ps1') $bin -Force
		$exit = Invoke-IcaclsTool @($bin, '/inheritance:r', '/grant', '*S-1-5-32-544:(OI)(CI)F', '*S-1-5-18:(OI)(CI)F', "${machineAccount}:(OI)(CI)RX")
		if ($exit -ne 0) { throw "icacls failed for $bin." }
		Write-Step "Copied the scripts to $bin (full control for administrators and SYSTEM, read for $AccountName)."
	}

	# 3. Folder rights.
	Grant-Modify -Path $StateFolder -Account $machineAccount
	Grant-Modify -Path $BackupFolder -Account $machineAccount
	Grant-Modify -Path $InstallFolder -Account $machineAccount

	# 4. The service: query, start and stop only.
	Grant-ServiceControl -Sid $sid -MachineAccount $machineAccount

	# 5. The task runs as a batch job.
	Grant-BatchLogon -Sid $sid -MachineAccount $machineAccount

	# 6. Warn about secrets this account could read.
	$possibleSecrets = @(Get-PossibleSecretName (Get-ServiceEnvironmentEntry $ServiceName))
	if ($possibleSecrets) {
		Write-Warning "The Environment value in the registry key of the service can hold secrets ($($possibleSecrets -join ', ')). Any local user, also $AccountName, can read it. Run tools/service/Set-NlbeServiceAccount.ps1 first: it moves the secrets to the service account's user secrets and removes the value (#33)."
	}

	# 7. The task.
	Register-DeployTask -Bin $bin -MachineAccount $machineAccount -AccountSecret $accountSecret

	Write-Step 'Done. Remaining manual steps (see the README): deny interactive and remote log on for the account, check gh is reachable for it, run the updater once by hand with -WhatIf.'
}

# The tests dot-source this file to reach the functions; only a real run installs.
if ($MyInvocation.InvocationName -ne '.') {
	Install-DeployTask
}
