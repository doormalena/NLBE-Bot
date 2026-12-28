<#
.SYNOPSIS
	Pull-based updater of NLBE-Bot: installs the latest GitHub release on this server, verifies where it came from,
	and rolls back when the new version does not start.

.DESCRIPTION
	Meant to run every few minutes from a scheduled task (see Install-NlbeDeployTask.ps1), and by hand to deploy or roll
	back to a specific version. Needs PowerShell 7, the GitHub CLI (gh, no sign-in needed) and network access to GitHub.
	The updater has no secrets: it only reads public GitHub data (the release, its package and the package's
	attestation), and its account has no access to the bot's secrets.

	Each run:
	 1. Asks the public GitHub API for the latest release (or the one named by -Version). Stops when that version is
	    installed, failed before, or is older than the installed one.
	 2. Downloads NLBE-Bot-<version>-win-x64.zip and verifies its build attestation (gh attestation verify, signer
	    workflow release.yml on main). Without a verified attestation nothing is installed.
	 3. Checks that the archive is complete and that the .NET runtime the package needs is installed.
	 4. Stops the service, backs up the program folder (not logs\), replaces the program files and removes the files
	    that are not in the package. botstate.json, deploy-status.json, blitzkit-tanks.pb,
	    hof-backups\ and logs\ are never touched.
	 5. Starts the service and waits for the bot's ready line of the new version in its log. When it does not appear in
	    time, restores the backup and starts the previous version again.
	 6. Writes the outcome to deploy-status.json in the program folder, with a fingerprint of the scripts that ran; the bot
	    reports it in Bot Test, and warns when these scripts are older than those of the new version.

	Everything is logged to <InstallFolder>\logs\nlbe-deploy-yyyyMMdd.log in the format of the bot's own log files
	(kept for 30 days). The updater's state (failed versions) is kept in -StateFolder, not in the program folder.

	Exit codes:
	  0  Done: updated, nothing to do, or what-if.
	  1  Error: invalid parameters or an unexpected failure (nothing was changed, or see the log).
	  2  The release or its package could not be fetched (network, rate limit); will be retried.
	  3  Release refused (attestation, requirements, package, download failed repeatedly); the running version was not changed.
	  4  The new version did not start and the previous version was restored.
	  5  The service could not be restored: manual intervention is needed.
	  9  Another run is in progress.

.PARAMETER InstallFolder
	The program folder of the service (the bot's content root): NLBE-Bot.exe, botstate.json, logs\.

.PARAMETER BackupFolder
	Where the backups of the program folder are kept. Outside of InstallFolder.

.PARAMETER ServiceName
	The name of the Windows service of the bot.

.PARAMETER StateFolder
	The updater's own folder: the failed versions, the lock file, the download folder and the GitHub CLI's cache.
	Outside of InstallFolder.

.PARAMETER Version
	Deploy this release (for example 3.8.31) instead of the latest, also when it is older (a manual rollback) or failed
	before. Automatic updates then wait for a release newer than the latest one.

.PARAMETER AllowUnattested
	Only with -Version: install a release without a verified attestation (releases from before attestations existed).
	Logged as a warning. Use only for a version you trust.

.PARAMETER ReadyTimeoutSeconds
	How long the new version gets to log that it is ready. Default 180.

.PARAMETER KeepBackups
	How many backups are kept. Default 5.

.PARAMETER Gh
	The GitHub CLI command. Default gh.

.PARAMETER Dotnet
	The dotnet command used to list the installed runtimes. Default dotnet.

.EXAMPLE
	.\Deploy-NlbeBot.ps1 -InstallFolder <InstallFolder> -BackupFolder <BackupFolder> -ServiceName <ServiceName> -StateFolder <StateFolder> -WhatIf

	Shows what a run would do.

.EXAMPLE
	.\Deploy-NlbeBot.ps1 -InstallFolder <InstallFolder> -BackupFolder <BackupFolder> -ServiceName <ServiceName> -StateFolder <StateFolder> -Version 3.8.31

	Deploys (rolls back to) release v3.8.31.
#>
[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSReviewUnusedParameter', '', Justification = 'Used by the functions of this script.')]
[CmdletBinding(SupportsShouldProcess)]
param(
	[Parameter(Mandatory)] [string] $InstallFolder,
	[Parameter(Mandatory)] [string] $BackupFolder,
	[Parameter(Mandatory)] [string] $ServiceName,
	[Parameter(Mandatory)] [string] $StateFolder,
	[string] $Version,
	[switch] $AllowUnattested,
	[ValidateRange(30, 3600)] [int] $ReadyTimeoutSeconds = 180,
	[ValidateRange(1, 100)] [int] $KeepBackups = 5,
	[string] $Gh = 'gh',
	[string] $Dotnet = 'dotnet'
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'NlbeDeploy.Functions.ps1')

$script:MaxDownloadFailures = 3
$script:LogFolder = Join-Path $InstallFolder 'logs'
$script:DryRun = [bool] $WhatIfPreference
$script:ScriptsFingerprint = $null

# Small wrappers around the machine, so the tests can replace them.

function Get-CurrentTime {
	return [DateTimeOffset]::Now
}

function Get-ServiceObject {
	return Get-Service -Name $ServiceName -ErrorAction Stop
}

function Invoke-ServiceControl {
	<# Runs sc.exe; returns the output lines and the exit code. #>
	param([string[]] $Arguments)
	$output = @(& sc.exe @Arguments)
	return [pscustomobject]@{ Output = $output; ExitCode = $LASTEXITCODE }
}

function Get-ServiceProcessId {
	<#
		The ID of the service's process (0 when it has none). It comes from sc.exe, which needs only the right to query this
		service. Win32_Service needs the right to list all services, which Windows gives to administrators and to accounts
		that are signed in, but not to the account of a scheduled task.
	#>
	$result = Invoke-ServiceControl @('queryex', $ServiceName)
	$line = $result.Output | Where-Object { $_ -match '^\s*PID\s*:\s*\d+\s*$' } | Select-Object -First 1
	if ($result.ExitCode -ne 0 -or -not $line) {
		throw "The process of the service $ServiceName could not be read (sc.exe exit code $($result.ExitCode)): $(($result.Output | Where-Object { $_ }) -join ' ')"
	}
	return [int] ($line -replace '\D')
}

function Test-ProcessRunning {
	<# Whether a process with this ID exists; lists processes without opening one, so it works for a process of another account. #>
	param([int] $Id)
	return [bool] (Get-Process -Id $Id -ErrorAction SilentlyContinue)
}

function Get-FileProductVersion {
	param([string] $Path)
	return [Diagnostics.FileVersionInfo]::GetVersionInfo($Path).ProductVersion
}

function Invoke-Gh {
	<# Runs the GitHub CLI; returns the output lines and the exit code. #>
	param([string[]] $Arguments)
	$output = @(& $Gh @Arguments 2>&1)
	return [pscustomobject]@{ Output = $output; ExitCode = $LASTEXITCODE }
}

function Invoke-Dotnet {
	<# Runs the dotnet command; returns the output lines and the exit code. #>
	param([string[]] $Arguments)
	$output = @(& $Dotnet @Arguments)
	return [pscustomobject]@{ Output = $output; ExitCode = $LASTEXITCODE }
}

function ConvertTo-NativePath {
	<# The replacement plan uses backslashes; this makes a relative path usable on the platform it runs on. #>
	param([string] $RelativePath)
	return $RelativePath -replace '[\\/]', [string] [IO.Path]::DirectorySeparatorChar
}

function Write-DeployLog {
	param([ValidateSet('Debug', 'Information', 'Warning', 'Error')] [string] $Level = 'Information', [Parameter(Mandatory)] [string] $Message)
	$line = Format-DeployLogLine -Level $Level -Message $Message
	if ($script:DryRun) { $line = "[what if] $line" }
	Write-Information $line -InformationAction Continue
	if ($script:DryRun) { return }
	try {
		$path = Join-Path $script:LogFolder (Get-DeployLogFileName)
		[IO.File]::AppendAllText($path, $line + [Environment]::NewLine, [Text.UTF8Encoding]::new($false))
	}
	catch {
		Write-Information "Could not write the log file: $($_.Exception.Message)" -InformationAction Continue
	}
}

function Invoke-GitHubApi {
	param([Parameter(Mandatory)] [string] $Path)
	$headers = @{ Accept = 'application/vnd.github+json'; 'X-GitHub-Api-Version' = '2022-11-28'; 'User-Agent' = 'NLBE-Bot-Deploy' }
	try {
		return Invoke-RestMethod -Uri "https://api.github.com/$Path" -Headers $headers -TimeoutSec 30
	}
	catch {
		$response = $_.Exception.Response
		$status = if ($response) { [int] $response.StatusCode } else { 0 }
		if (($status -in 403, 429) -and $response.Headers.Contains('X-RateLimit-Remaining')) {
			$reset = ''
			if ($response.Headers.Contains('X-RateLimit-Reset')) {
				$reset = ' It resets at ' + [DateTimeOffset]::FromUnixTimeSeconds([long] ($response.Headers.GetValues('X-RateLimit-Reset') | Select-Object -First 1)).ToLocalTime().ToString('HH:mm') + '.'
			}
			throw [InvalidOperationException]::new("The GitHub API rate limit is reached.$reset")
		}
		throw [InvalidOperationException]::new("The GitHub API call $Path failed (HTTP $status): $($_.Exception.Message)")
	}
}

function Get-InstalledVersion {
	param([string] $Folder)
	$dll = Join-Path $Folder 'NLBE-Bot.dll'
	if (-not (Test-Path -LiteralPath $dll)) { return $null }
	return ConvertTo-DeployVersion (Get-FileProductVersion $dll)
}

function Get-RelativeFilePath {
	param([string] $Root)
	$prefix = (Resolve-Path -LiteralPath $Root).Path.TrimEnd('\', '/') + [IO.Path]::DirectorySeparatorChar
	Get-ChildItem -LiteralPath $Root -Recurse -File -Force | ForEach-Object { $_.FullName.Substring($prefix.Length) }
}

function Wait-ServiceStatus {
	param([string] $Status, [int] $Seconds)
	$service = Get-ServiceObject
	try {
		$service.WaitForStatus($Status, [TimeSpan]::FromSeconds($Seconds))
		return $true
	}
	catch {
		# System.ServiceProcess.TimeoutException (that assembly exists on Windows only), wrapped by the method call.
		for ($exception = $_.Exception; $exception; $exception = $exception.InnerException) {
			if ($exception.GetType().Name -eq 'TimeoutException') { return $false }
		}
		throw
	}
}

function Wait-ProcessExit {
	param([int] $Id, [int] $Seconds)
	$deadline = (Get-CurrentTime).AddSeconds($Seconds)
	while (Test-ProcessRunning $Id) {
		if ((Get-CurrentTime) -ge $deadline) { return $false }
		Start-Sleep -Seconds 1
	}
	return $true
}

function Invoke-ServiceStop {
	<# Stops the service and waits until its process has exited: Windows reports the service as stopped just before that, while the process still holds the program files. #>
	$service = Get-ServiceObject
	if ($service.Status -eq 'Stopped') { return $true }
	$processId = Get-ServiceProcessId
	Write-DeployLog Information "Stopping service $ServiceName."
	if ($service.Status -ne 'StopPending') { $service.Stop() }
	if (-not (Wait-ServiceStatus -Status 'Stopped' -Seconds 60)) { return $false }
	if ($processId -gt 0 -and -not (Wait-ProcessExit -Id $processId -Seconds 60)) {
		Write-DeployLog Warning "The service $ServiceName is stopped, but its process $processId has not exited."
		return $false
	}
	return $true
}

function Invoke-ServiceStart {
	$service = Get-ServiceObject
	if ($service.Status -eq 'Running') { return }
	Write-DeployLog Information "Starting service $ServiceName."
	if ($service.Status -ne 'StartPending') { $service.Start() }
}

function Wait-BotReady {
	<# Polls the bot's log files until the ready line of this version, written after -Since, appears. #>
	param([string] $ReadyVersion, [DateTimeOffset] $Since)
	$deadline = (Get-CurrentTime).AddSeconds($ReadyTimeoutSeconds)
	do {
		$files = Get-ChildItem -LiteralPath $script:LogFolder -Filter 'nlbe-bot-*.log' -ErrorAction SilentlyContinue |
			Where-Object { $_.LastWriteTime -ge $Since.LocalDateTime.AddMinutes(-1) }
		foreach ($file in $files) {
			# The bot keeps its log file open for writing, so share it.
			$stream = [IO.FileStream]::new($file.FullName, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete)
			$reader = [IO.StreamReader]::new($stream)
			try {
				while ($null -ne ($line = $reader.ReadLine())) {
					if (Test-ReadyLine -Line $line -Version $ReadyVersion -Since $Since) { return $true }
				}
			}
			finally {
				$reader.Dispose()
			}
		}
		Start-Sleep -Seconds 3
	} while ((Get-CurrentTime) -lt $deadline)
	return $false
}

function Copy-ProgramFile {
	<# Applies a replacement plan from a source folder (the package or a backup) to the install folder. #>
	param([string] $Source, $Plan)
	$root = (Resolve-Path -LiteralPath $InstallFolder).Path.TrimEnd('\', '/')
	foreach ($relative in $Plan.Copy | ForEach-Object { ConvertTo-NativePath $_ }) {
		$target = Join-Path $root $relative
		$directory = Split-Path $target -Parent
		if (-not (Test-Path -LiteralPath $directory)) { New-Item -ItemType Directory -Path $directory | Out-Null }
		Copy-Item -LiteralPath (Join-Path $Source $relative) -Destination $target -Force
	}
	Write-DeployLog Information "Replaced $(@($Plan.Copy).Count) files."
	foreach ($relative in $Plan.Remove | ForEach-Object { ConvertTo-NativePath $_ }) {
		Write-DeployLog Information "Removing $relative (not in the version being installed)."
		Remove-Item -LiteralPath (Join-Path $root $relative) -Force
	}
	# Remove folders that became empty, deepest first; never the log folder.
	Get-ChildItem -LiteralPath $root -Recurse -Directory -Force |
		Where-Object { -not (Test-ProtectedPath ($_.FullName.Substring($root.Length + 1))) } |
		Sort-Object { $_.FullName.Length } -Descending |
		Where-Object { -not (Get-ChildItem -LiteralPath $_.FullName -Force) } |
		ForEach-Object { Remove-Item -LiteralPath $_.FullName -Force }
}

function Backup-ProgramFolder {
	param([string] $PreviousVersion)
	$name = Get-BackupName -Version $PreviousVersion
	$target = Join-Path $BackupFolder $name
	Write-DeployLog Information "Backing up the program folder to the backup folder as $name."
	$root = (Resolve-Path -LiteralPath $InstallFolder).Path.TrimEnd('\', '/')
	$count = 0
	foreach ($relative in (Get-RelativeFilePath $root)) {
		# The logs are not part of a backup; deploy-status.json describes an outcome, not the program.
		if ((Test-ProtectedPath $relative) -and $relative -ne 'botstate.json') { continue }
		$destination = Join-Path $target $relative
		New-Item -ItemType Directory -Force (Split-Path $destination -Parent) | Out-Null
		Copy-Item -LiteralPath (Join-Path $root $relative) -Destination $destination
		$count++
	}
	Write-DeployLog Information "Backed up $count files."
	$old = Get-ExpiredBackup -Names (Get-ChildItem -LiteralPath $BackupFolder -Directory | ForEach-Object Name) -Keep $KeepBackups
	foreach ($oldName in $old) {
		Write-DeployLog Information "Removing the old backup $oldName."
		Remove-Item -LiteralPath (Join-Path $BackupFolder $oldName) -Recurse -Force
	}
	return $target
}

function Write-StatusFile {
	param([string] $Outcome, [string] $PreviousVersion, [string] $NewVersion, [string] $Reason)
	$status = Get-DeployStatus -Outcome $Outcome -PreviousVersion $PreviousVersion -Version $NewVersion -Reason $Reason -ScriptsFingerprint $script:ScriptsFingerprint
	Write-FileAtomic -Path (Join-Path $InstallFolder 'deploy-status.json') -Content (ConvertTo-DeployStatusJson $status)
	Write-DeployLog Information "Wrote deploy-status.json: $Outcome $PreviousVersion -> $NewVersion$(if ($Reason) { " ($Reason)" })."
}

function Initialize-ScriptsFingerprint {
	<# Remembers which scripts this run uses, for deploy-status.json. A failure never stops the deployment. #>
	$script:ScriptsFingerprint = $null
	try {
		$script:ScriptsFingerprint = Get-ScriptsFingerprint $PSScriptRoot
	}
	catch {
		Write-DeployLog Warning "The fingerprint of the deployment scripts could not be calculated: $($_.Exception.Message)"
	}
}

function Invoke-AttestationVerification {
	<# Returns 'verified', 'failed' (no or invalid attestation) or 'unavailable' (GitHub could not be reached). #>
	param([string] $Package, [string] $WorkFolder)
	$hash = (Get-FileHash -LiteralPath $Package -Algorithm SHA256).Hash.ToLowerInvariant()
	try {
		$response = Invoke-GitHubApi "repos/$script:Repository/attestations/sha256:$hash"
	}
	catch [InvalidOperationException] {
		if ($_.Exception.Message -match 'HTTP 404') {
			Write-DeployLog Error 'GitHub has no attestation for this package.'
			return 'failed'
		}
		Write-DeployLog Warning "The attestation could not be fetched: $($_.Exception.Message)"
		return 'unavailable'
	}
	$bundles = [Collections.Generic.List[string]]::new()
	try {
		foreach ($attestation in @($response.attestations)) {
			if ($attestation.bundle) {
				$bundles.Add(($attestation.bundle | ConvertTo-Json -Depth 50 -Compress))
			}
			elseif ($attestation.bundle_url -and ([string] $attestation.bundle_url).StartsWith('https://', [StringComparison]::Ordinal)) {
				# The bundle is a Snappy-compressed JSON blob.
				$data = (Invoke-WebRequest -Uri $attestation.bundle_url -TimeoutSec 30 -UserAgent 'NLBE-Bot-Deploy').Content
				$bundles.Add([Text.Encoding]::UTF8.GetString((ConvertFrom-SnappyBlock $data)).Trim())
			}
		}
	}
	catch {
		Write-DeployLog Warning "The attestation bundle could not be fetched: $($_.Exception.Message)"
		return 'unavailable'
	}
	if ($bundles.Count -eq 0) {
		Write-DeployLog Error 'GitHub has no attestation for this package.'
		return 'failed'
	}
	$bundleFile = Join-Path $WorkFolder 'attestations.jsonl'
	[IO.File]::WriteAllLines($bundleFile, $bundles, [Text.UTF8Encoding]::new($false))

	# No token: gh must not use credentials and keeps its cache in the updater's own folder.
	foreach ($name in 'GH_TOKEN', 'GITHUB_TOKEN', 'GH_ENTERPRISE_TOKEN', 'GITHUB_ENTERPRISE_TOKEN') {
		Remove-Item "Env:$name" -ErrorAction SilentlyContinue
	}
	$env:GH_CONFIG_DIR = Join-Path $StateFolder 'gh'
	$env:GH_PROMPT_DISABLED = '1'
	$env:GH_NO_UPDATE_NOTIFIER = '1'
	$result = Invoke-Gh @('attestation', 'verify', $Package, '--repo', $script:Repository,
		'--signer-workflow', "$script:Repository/.github/workflows/release.yml", '--source-ref', 'refs/heads/main',
		'--deny-self-hosted-runners', '--bundle', $bundleFile)
	$exit = $result.ExitCode
	foreach ($line in @($result.Output) | Where-Object { $_ } | Select-Object -First 15) {
		Write-DeployLog Debug "gh: $line"
	}
	if ($exit -eq 0) { return 'verified' }
	Write-DeployLog Error "gh attestation verify failed with exit code $exit."
	return 'failed'
}

function Invoke-Refusal {
	<# The release is not installed and the running version was not changed: remember it and tell the bot. #>
	[OutputType([bool])]
	param($Context, [string] $Reason, [string] $Message)
	Write-DeployLog Error "Release v$($Context.New) refused ($Reason): $Message"
	Add-FailedVersion $Context.State $Context.New | Out-Null
	Save-DeployState -State $Context.State -Path $Context.StatePath
	Write-StatusFile -Outcome 'refused' -PreviousVersion $Context.Installed -NewVersion $Context.New -Reason $Reason
	$Context.Exit = 3
	return $false
}

function Invoke-TransientFailure {
	<# A failure the next run may not have: retried, and only refused after a few runs in a row. #>
	[OutputType([bool])]
	param($Context, [string] $Message)
	Write-DeployLog Warning $Message
	$count = Register-DownloadFailure $Context.State $Context.New
	Save-DeployState -State $Context.State -Path $Context.StatePath
	if ($count -ge $script:MaxDownloadFailures) {
		return Invoke-Refusal -Context $Context -Reason 'download-failed' -Message "It failed $count runs in a row."
	}
	$Context.Exit = 2
	return $false
}

function Invoke-Download {
	[OutputType([bool])]
	param([string] $Uri, [string] $OutFile)
	for ($attempt = 1; $attempt -le 3; $attempt++) {
		try {
			Write-DeployLog Information "Downloading the package, attempt $attempt."
			Invoke-WebRequest -Uri $Uri -OutFile $OutFile -TimeoutSec 600 -UserAgent 'NLBE-Bot-Deploy'
			return $true
		}
		catch {
			Write-DeployLog Warning "Download attempt $attempt failed: $($_.Exception.Message)"
			if ($attempt -lt 3) { Start-Sleep -Seconds (5 * $attempt) }
		}
	}
	return $false
}

# The phases of a deployment. Each returns $true to continue, or $false after setting Context.Exit.

function Resolve-Release {
	[OutputType([bool])]
	param($Context)
	$path = if ($Context.Requested) { "repos/$script:Repository/releases/tags/v$($Context.Requested)" } else { "repos/$script:Repository/releases/latest" }
	try {
		$Context.Release = Invoke-GitHubApi $path
	}
	catch [InvalidOperationException] {
		Write-DeployLog Warning "The release could not be checked: $($_.Exception.Message)"
		$Context.Exit = 2
		return $false
	}
	$choice = Select-Release -Release $Context.Release -InstalledVersion $Context.Installed -State $Context.State -Requested $Context.Requested
	$Context.Exit = 0
	if ($choice.Action -eq 'Skip') {
		Write-DeployLog Debug "No deployment: $($choice.Reason)"
		return $false
	}
	$Context.New = $choice.Version
	$status = (Get-ServiceObject).Status
	if (-not $Context.Requested -and $status -ne 'Running') {
		Write-DeployLog Warning "Release v$($Context.New) is available, but the service is $status; it is not updated while it is stopped. Start it or run with -Version."
		return $false
	}
	Write-DeployLog Information "Release v$($Context.New) found (installed: v$($Context.Installed)): https://github.com/$script:Repository/releases/tag/v$($Context.New)"
	return $true
}

function Receive-Package {
	[OutputType([bool])]
	param($Context)
	$asset = Find-PackageAsset -Release $Context.Release -Version $Context.New
	if (-not $asset) { return Invoke-Refusal -Context $Context -Reason 'package-invalid' -Message "The release has no $(Get-PackageAssetName $Context.New) asset." }
	$Context.Work = Join-Path $StateFolder "work\v$($Context.New)"
	if (Test-Path -LiteralPath $Context.Work) { Remove-Item -LiteralPath $Context.Work -Recurse -Force }
	New-Item -ItemType Directory -Path $Context.Work | Out-Null
	$Context.Zip = Join-Path $Context.Work $asset.name
	if (-not (Invoke-Download -Uri $asset.browser_download_url -OutFile $Context.Zip)) {
		return Invoke-TransientFailure $Context 'The package could not be downloaded.'
	}
	$digest = (Get-FileHash -LiteralPath $Context.Zip -Algorithm SHA256).Hash.ToLowerInvariant()
	if ($asset.digest -and $asset.digest -ne "sha256:$digest") {
		return Invoke-TransientFailure $Context 'The downloaded package does not match the digest GitHub lists for it.'
	}
	Write-DeployLog Information "Downloaded $($asset.name) ($([math]::Round($asset.size / 1MB, 1)) MB); sha256 $digest."
	return $true
}

function Confirm-Attestation {
	[OutputType([bool])]
	param($Context)
	if ($AllowUnattested -and $Context.Requested) {
		Write-DeployLog Warning 'The attestation is not verified: -AllowUnattested was given.'
		return $true
	}
	$verdict = Invoke-AttestationVerification -Package $Context.Zip -WorkFolder $Context.Work
	if ($verdict -eq 'unavailable') { return Invoke-TransientFailure $Context 'The attestation could not be checked.' }
	if ($verdict -ne 'verified') { return Invoke-Refusal -Context $Context -Reason 'attestation-failed' -Message 'The package has no valid attestation from the release workflow.' }
	Write-DeployLog Information 'Attestation verified: the package was built by the release workflow on main.'
	return $true
}

function Confirm-Package {
	[OutputType([bool])]
	param($Context)
	Add-Type -AssemblyName System.IO.Compression.FileSystem
	$archive = [IO.Compression.ZipFile]::OpenRead($Context.Zip)
	try {
		$entries = @($archive.Entries | ForEach-Object FullName)
		$totalSize = ($archive.Entries | Measure-Object Length -Sum).Sum
	}
	finally {
		$archive.Dispose()
	}
	$problems = @(Test-PackageEntry $entries)
	if ($totalSize -gt 1GB) { $problems += 'The package is unreasonably large.' }
	if ($problems.Count -gt 0) { return Invoke-Refusal -Context $Context -Reason 'package-invalid' -Message ($problems -join ' ') }
	$Context.Extract = Join-Path $Context.Work 'package'
	[IO.Compression.ZipFile]::ExtractToDirectory($Context.Zip, $Context.Extract)
	$packageVersion = Get-InstalledVersion $Context.Extract
	if ($packageVersion -ne $Context.New) { return Invoke-Refusal -Context $Context -Reason 'package-invalid' -Message "The package contains v$packageVersion, not v$($Context.New)." }
	Write-DeployLog Information "The package is complete ($($entries.Count) entries)."
	return $true
}

function Confirm-Requirement {
	[OutputType([bool])]
	param($Context)
	try {
		$result = Invoke-Dotnet @('--list-runtimes')
		if ($result.ExitCode -ne 0) { throw "dotnet --list-runtimes exited with code $($result.ExitCode)." }
		$runtimes = @($result.Output)
	}
	catch {
		return Invoke-Refusal -Context $Context -Reason 'requirements-not-met' -Message "The installed .NET runtimes could not be listed: $($_.Exception.Message)"
	}
	$config = Get-Content -LiteralPath (Join-Path $Context.Extract 'NLBE-Bot.runtimeconfig.json') -Raw
	$missing = @(Get-RequiredFramework $config | Where-Object { -not (Test-FrameworkAvailable $_ $runtimes) })
	if ($missing.Count -gt 0) {
		return Invoke-Refusal -Context $Context -Reason 'requirements-not-met' -Message "Missing: $(($missing | ForEach-Object { "$($_.Name) $($_.Version)" }) -join ', ')."
	}
	Write-DeployLog Information 'The requirements are met.'
	return $true
}

function Install-NewVersion {
	<# Stops the service, backs up and replaces the files. An install error is not fatal here: it leads to the rollback. #>
	[OutputType([bool])]
	param($Context)
	if (-not (Invoke-ServiceStop)) {
		Write-DeployLog Error 'The service did not stop in time; nothing was changed.'
		try { Invoke-ServiceStart }
		catch { Write-DeployLog Error "The service could not be started again: $($_.Exception.Message)" }
		return Invoke-Refusal -Context $Context -Reason 'install-failed' -Message 'The service did not stop in time.'
	}
	$Context.Backup = Backup-ProgramFolder $Context.Installed
	try {
		$plan = Get-ReplacementPlan -PackageFiles (Get-RelativeFilePath $Context.Extract) -InstalledFiles (Get-RelativeFilePath $InstallFolder)
		Copy-ProgramFile -Source $Context.Extract -Plan $plan
	}
	catch {
		$Context.InstallFailed = $true
		Write-DeployLog Error "Installing v$($Context.New) failed: $($_.Exception.Message)"
	}
	return $true
}

function Invoke-NewVersionStart {
	<# Starts the new version and waits for its ready line. #>
	[OutputType([bool])]
	param($Context)
	if ($Context.InstallFailed) { return $false }
	$since = Get-CurrentTime
	try {
		Invoke-ServiceStart
		Write-DeployLog Information "Waiting up to $ReadyTimeoutSeconds seconds for v$($Context.New) to be ready."
		return (Wait-BotReady -ReadyVersion $Context.New -Since $since)
	}
	catch {
		Write-DeployLog Error "Starting v$($Context.New) failed: $($_.Exception.Message)"
		return $false
	}
}

function Complete-Update {
	[OutputType([int])]
	param($Context)
	$state = $Context.State
	Write-DeployLog Information "v$($Context.New) is ready."
	Clear-FailedVersion $state $Context.New | Out-Null
	$state.downloadFailures = [pscustomobject]@{ version = $null; count = 0 }
	$state.holdUpTo = $null
	if ($Context.Requested) {
		# A manual deployment of an older version holds the automatic updates until a newer release appears.
		try {
			$latest = ConvertTo-DeployVersion (Invoke-GitHubApi "repos/$script:Repository/releases/latest").tag_name
			if ($latest -and (Compare-DeployVersion $Context.New $latest) -lt 0) {
				$state.holdUpTo = $latest
				Write-DeployLog Information "Automatic updates are held until a release newer than v$latest appears."
			}
		}
		catch {
			Write-DeployLog Warning "The latest release could not be checked: $($_.Exception.Message)"
		}
	}
	Save-DeployState -State $state -Path $Context.StatePath
	Write-StatusFile -Outcome 'updated' -PreviousVersion $Context.Installed -NewVersion $Context.New
	Write-DeployLog Information "Deployment of v$($Context.New) finished."
	return 0
}

function Restore-PreviousVersion {
	[OutputType([int])]
	param($Context)
	$reason = if ($Context.InstallFailed) { 'install-failed' } else { 'not-ready' }
	Write-DeployLog Error "v$($Context.New) did not become ready ($reason); rolling back to v$($Context.Installed)."
	Add-FailedVersion $Context.State $Context.New | Out-Null
	Save-DeployState -State $Context.State -Path $Context.StatePath
	try {
		if (-not (Invoke-ServiceStop)) { throw 'The service did not stop in time.' }
		$plan = Get-ReplacementPlan -PackageFiles (Get-RelativeFilePath $Context.Backup) -InstalledFiles (Get-RelativeFilePath $InstallFolder)
		Copy-ProgramFile -Source $Context.Backup -Plan $plan
		$since = Get-CurrentTime
		Invoke-ServiceStart
		if (-not (Wait-BotReady -ReadyVersion $Context.Installed -Since $since)) { throw "v$($Context.Installed) did not become ready." }
	}
	catch {
		Write-DeployLog Error "The rollback to v$($Context.Installed) failed: $($_.Exception.Message) Manual intervention is needed; the backup is $(Split-Path $Context.Backup -Leaf)."
		return 5
	}
	Write-DeployLog Error "Rolled back: v$($Context.Installed) is running again."
	Write-StatusFile -Outcome 'rolled-back' -PreviousVersion $Context.Installed -NewVersion $Context.New -Reason $reason
	return 4
}

function Invoke-Deployment {
	[CmdletBinding(SupportsShouldProcess)]
	[OutputType([int])]
	param()
	$statePath = Join-Path $StateFolder 'state.json'
	$context = [pscustomobject]@{
		State = Get-DeployState -Path $statePath; StatePath = $statePath; Installed = Get-InstalledVersion $InstallFolder
		Requested = $null; Release = $null; New = $null; Work = $null; Zip = $null; Extract = $null; Backup = $null
		InstallFailed = $false; Exit = 0
	}
	if (-not $context.Installed) {
		Write-DeployLog Error 'NLBE-Bot.dll was not found in the install folder; install the bot by hand first (see the README).'
		return 1
	}
	$service = Get-ServiceObject
	Write-DeployLog Debug "Installed version is v$($context.Installed); the service is $($service.Status)."
	if ($Version) {
		$context.Requested = ConvertTo-DeployVersion $Version
		if (-not $context.Requested) { Write-DeployLog Error "'$Version' is not a version like 3.8.31."; return 1 }
	}

	if (-not (Resolve-Release $context)) { return $context.Exit }
	if (-not $PSCmdlet.ShouldProcess("service $ServiceName", "Download, verify, back up and install v$($context.New), replacing v$($context.Installed)")) {
		Write-DeployLog Information "Would deploy v$($context.New)."
		return 0
	}
	Initialize-ScriptsFingerprint
	foreach ($phase in 'Receive-Package', 'Confirm-Attestation', 'Confirm-Package', 'Confirm-Requirement', 'Install-NewVersion') {
		if (-not (& $phase $context)) { return $context.Exit }
	}
	if (Invoke-NewVersionStart $context) { return (Complete-Update $context) }
	return (Restore-PreviousVersion $context)
}

# Main.

function Assert-DeployFolder {
	<# Throws when a folder parameter is unusable: not absolute, missing, or a backup/state folder inside the install folder. #>
	foreach ($pair in @(@('InstallFolder', $InstallFolder), @('BackupFolder', $BackupFolder), @('StateFolder', $StateFolder))) {
		if (-not [IO.Path]::IsPathRooted($pair[1])) { throw "$($pair[0]) must be an absolute path." }
	}
	if (-not (Test-Path -LiteralPath $InstallFolder)) { throw 'The install folder does not exist.' }
	$separator = [IO.Path]::DirectorySeparatorChar
	$install = (Resolve-Path -LiteralPath $InstallFolder).Path.TrimEnd('\', '/') + $separator
	foreach ($pair in @(@('BackupFolder', $BackupFolder), @('StateFolder', $StateFolder))) {
		if (([IO.Path]::GetFullPath($pair[1]).TrimEnd('\', '/') + $separator).StartsWith($install, [StringComparison]::OrdinalIgnoreCase)) {
			throw "$($pair[0]) must not be inside the install folder."
		}
	}
}

function Clear-ExpiredLogFile {
	foreach ($name in Get-ExpiredDeployLog -FileNames (Get-ChildItem -LiteralPath $script:LogFolder -Filter 'nlbe-deploy-*.log' | ForEach-Object Name)) {
		Remove-Item -LiteralPath (Join-Path $script:LogFolder $name) -Force
	}
}

function Invoke-DeployMain {
	[OutputType([int])]
	param()
	$exitCode = 1
	$lock = $null
	try {
		Assert-DeployFolder
		$InstallFolder = (Resolve-Path -LiteralPath $InstallFolder).Path.TrimEnd('\', '/')
		$script:LogFolder = Join-Path $InstallFolder 'logs'
		$mayRun = $true
		if (-not $script:DryRun) {
			New-Item -ItemType Directory -Force $script:LogFolder, $BackupFolder, $StateFolder | Out-Null
			try {
				# One run at a time.
				$lock = [IO.File]::Open((Join-Path $StateFolder 'deploy.lock'), [IO.FileMode]::OpenOrCreate, [IO.FileAccess]::ReadWrite, [IO.FileShare]::None)
			}
			catch [IO.IOException] {
				Write-DeployLog Debug 'Another run is in progress.'
				$exitCode = 9
				$mayRun = $false
			}
		}
		if ($mayRun) {
			if (-not $script:DryRun) { Clear-ExpiredLogFile }
			$exitCode = Invoke-Deployment
		}
	}
	catch {
		Write-DeployLog Error "The updater failed: $($_.Exception.GetType().Name): $($_.Exception.Message)"
		$exitCode = 1
	}
	finally {
		if ($lock) {
			# Only the run that holds the lock cleans the download folder.
			$workRoot = Join-Path $StateFolder 'work'
			if (Test-Path -LiteralPath $workRoot) { Remove-Item -LiteralPath $workRoot -Recurse -Force -ErrorAction SilentlyContinue }
			$lock.Dispose()
		}
	}
	return $exitCode
}

# The tests dot-source this file to reach the functions; only a real run starts the updater.
if ($MyInvocation.InvocationName -ne '.') {
	exit (Invoke-DeployMain)
}
