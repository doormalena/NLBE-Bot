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
	    that are not in the package. botstate.json, deploy-status.json and logs\ are never touched.
	 5. Starts the service and waits for the bot's ready line of the new version in its log. When it does not appear in
	    time, restores the backup and starts the previous version again.
	 6. Writes the outcome to deploy-status.json in the program folder; the bot reports it in Bot Test.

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
	return ConvertTo-DeployVersion ([Diagnostics.FileVersionInfo]::GetVersionInfo($dll).ProductVersion)
}

function Get-RelativeFilePath {
	param([string] $Root)
	$prefix = (Resolve-Path -LiteralPath $Root).Path.TrimEnd('\') + '\'
	Get-ChildItem -LiteralPath $Root -Recurse -File -Force | ForEach-Object { $_.FullName.Substring($prefix.Length) }
}

function Wait-ServiceStatus {
	param([string] $Status, [int] $Seconds)
	$service = Get-Service -Name $ServiceName
	try {
		$service.WaitForStatus($Status, [TimeSpan]::FromSeconds($Seconds))
		return $true
	}
	catch [System.ServiceProcess.TimeoutException] {
		return $false
	}
}

function Invoke-ServiceStop {
	$service = Get-Service -Name $ServiceName
	if ($service.Status -eq 'Stopped') { return $true }
	Write-DeployLog Information "Stopping service $ServiceName."
	if ($service.Status -ne 'StopPending') { $service.Stop() }
	return (Wait-ServiceStatus -Status 'Stopped' -Seconds 60)
}

function Invoke-ServiceStart {
	$service = Get-Service -Name $ServiceName
	if ($service.Status -eq 'Running') { return }
	Write-DeployLog Information "Starting service $ServiceName."
	if ($service.Status -ne 'StartPending') { $service.Start() }
}

function Wait-BotReady {
	<# Polls the bot's log files until the ready line of this version, written after -Since, appears. #>
	param([string] $ReadyVersion, [DateTimeOffset] $Since)
	$deadline = [DateTimeOffset]::Now.AddSeconds($ReadyTimeoutSeconds)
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
	} while ([DateTimeOffset]::Now -lt $deadline)
	return $false
}

function Copy-ProgramFile {
	<# Applies a replacement plan from a source folder (the package or a backup) to the install folder. #>
	param([string] $Source, $Plan)
	$root = (Resolve-Path -LiteralPath $InstallFolder).Path.TrimEnd('\')
	foreach ($relative in $Plan.Copy) {
		$target = Join-Path $root $relative
		$directory = Split-Path $target -Parent
		if (-not (Test-Path -LiteralPath $directory)) { New-Item -ItemType Directory -Path $directory | Out-Null }
		Copy-Item -LiteralPath (Join-Path $Source $relative) -Destination $target -Force
	}
	Write-DeployLog Information "Replaced $(@($Plan.Copy).Count) files."
	foreach ($relative in $Plan.Remove) {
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
	$root = (Resolve-Path -LiteralPath $InstallFolder).Path.TrimEnd('\')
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
	$status = Get-DeployStatus -Outcome $Outcome -PreviousVersion $PreviousVersion -Version $NewVersion -Reason $Reason
	Write-FileAtomic -Path (Join-Path $InstallFolder 'deploy-status.json') -Content (ConvertTo-DeployStatusJson $status)
	Write-DeployLog Information "Wrote deploy-status.json: $Outcome $PreviousVersion -> $NewVersion$(if ($Reason) { " ($Reason)" })."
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
	$output = & $Gh attestation verify $Package --repo $script:Repository `
		--signer-workflow "$script:Repository/.github/workflows/release.yml" --source-ref refs/heads/main `
		--deny-self-hosted-runners --bundle $bundleFile 2>&1
	$exit = $LASTEXITCODE
	foreach ($line in @($output) | Where-Object { $_ } | Select-Object -First 15) {
		Write-DeployLog Debug "gh: $line"
	}
	if ($exit -eq 0) { return 'verified' }
	Write-DeployLog Error "gh attestation verify failed with exit code $exit."
	return 'failed'
}

function Invoke-Deployment {
	[CmdletBinding(SupportsShouldProcess)]
	[OutputType([int])]
	param()
	$state = Get-DeployState -Path (Join-Path $StateFolder 'state.json')
	$statePath = Join-Path $StateFolder 'state.json'

	$installed = Get-InstalledVersion $InstallFolder
	if (-not $installed) {
		Write-DeployLog Error 'NLBE-Bot.dll was not found in the install folder; install the bot by hand first (see the README).'
		return 1
	}
	$service = Get-Service -Name $ServiceName -ErrorAction Stop
	Write-DeployLog Debug "Installed version is v$installed; the service is $($service.Status)."

	# 1. The release.
	$requested = $null
	if ($Version) {
		$requested = ConvertTo-DeployVersion $Version
		if (-not $requested) { Write-DeployLog Error "'$Version' is not a version like 3.8.31."; return 1 }
	}
	try {
		$release = if ($requested) { Invoke-GitHubApi "repos/$script:Repository/releases/tags/v$requested" } else { Invoke-GitHubApi "repos/$script:Repository/releases/latest" }
	}
	catch [InvalidOperationException] {
		Write-DeployLog Warning "The release could not be checked: $($_.Exception.Message)"
		return 2
	}
	$choice = Select-Release -Release $release -InstalledVersion $installed -State $state -Requested $requested
	if ($choice.Action -eq 'Skip') {
		Write-DeployLog Debug "No deployment: $($choice.Reason)"
		return 0
	}
	$new = $choice.Version
	$releaseUrl = "https://github.com/$script:Repository/releases/tag/v$new"
	if (-not $requested -and $service.Status -ne 'Running') {
		Write-DeployLog Warning "Release v$new is available, but the service is $($service.Status); it is not updated while it is stopped. Start it or run with -Version."
		return 0
	}
	Write-DeployLog Information "Release v$new found (installed: v$installed): $releaseUrl"
	if (-not $PSCmdlet.ShouldProcess("service $ServiceName", "Download, verify, back up and install v$new, replacing v$installed")) {
		Write-DeployLog Information "Would deploy v$new."
		return 0
	}

	$refuse = {
		param([string] $Reason, [string] $Message)
		Write-DeployLog Error "Release v$new refused ($Reason): $Message"
		Add-FailedVersion $state $new | Out-Null
		Save-DeployState -State $state -Path $statePath
		Write-StatusFile -Outcome 'refused' -PreviousVersion $installed -NewVersion $new -Reason $Reason
		return 3
	}
	# A transient failure is retried by the next run; after a few runs the release is refused.
	$transient = {
		param([string] $Message)
		Write-DeployLog Warning $Message
		$count = Register-DownloadFailure $state $new
		if ($count -ge $script:MaxDownloadFailures) {
			Save-DeployState -State $state -Path $statePath
			return & $refuse 'download-failed' "It failed $count runs in a row."
		}
		Save-DeployState -State $state -Path $statePath
		return 2
	}

	# 2. Download.
	$asset = Find-PackageAsset -Release $release -Version $new
	if (-not $asset) { return & $refuse 'package-invalid' "The release has no $(Get-PackageAssetName $new) asset." }
	$work = Join-Path $StateFolder "work\v$new"
	if (Test-Path -LiteralPath $work) { Remove-Item -LiteralPath $work -Recurse -Force }
	New-Item -ItemType Directory -Path $work | Out-Null
	$zip = Join-Path $work $asset.name
	$downloaded = $false
	for ($attempt = 1; $attempt -le 3 -and -not $downloaded; $attempt++) {
		try {
			Write-DeployLog Information "Downloading $($asset.name) ($([math]::Round($asset.size / 1MB, 1)) MB), attempt $attempt."
			Invoke-WebRequest -Uri $asset.browser_download_url -OutFile $zip -TimeoutSec 600 -UserAgent 'NLBE-Bot-Deploy'
			$downloaded = $true
		}
		catch {
			Write-DeployLog Warning "Download attempt $attempt failed: $($_.Exception.Message)"
			if ($attempt -lt 3) { Start-Sleep -Seconds (5 * $attempt) }
		}
	}
	if (-not $downloaded) { return & $transient "The package could not be downloaded." }
	$digest = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant()
	if ($asset.digest -and $asset.digest -ne "sha256:$digest") {
		return & $transient 'The downloaded package does not match the digest GitHub lists for it.'
	}
	Write-DeployLog Information "Downloaded; sha256 $digest."

	# 2b. Attestation.
	if ($AllowUnattested -and $requested) {
		Write-DeployLog Warning 'The attestation is not verified: -AllowUnattested was given.'
	}
	else {
		$verdict = Invoke-AttestationVerification -Package $zip -WorkFolder $work
		if ($verdict -eq 'unavailable') { return & $transient 'The attestation could not be checked.' }
		if ($verdict -ne 'verified') { return & $refuse 'attestation-failed' 'The package has no valid attestation from the release workflow.' }
		Write-DeployLog Information 'Attestation verified: the package was built by the release workflow on main.'
	}

	# 2c. Archive.
	Add-Type -AssemblyName System.IO.Compression.FileSystem
	$archive = [IO.Compression.ZipFile]::OpenRead($zip)
	try {
		$entries = @($archive.Entries | ForEach-Object FullName)
		$totalSize = ($archive.Entries | Measure-Object Length -Sum).Sum
	}
	finally {
		$archive.Dispose()
	}
	$problems = @(Test-PackageEntry $entries)
	if ($totalSize -gt 1GB) { $problems += 'The package is unreasonably large.' }
	if ($problems.Count -gt 0) { return & $refuse 'package-invalid' ($problems -join ' ') }
	$extract = Join-Path $work 'package'
	[IO.Compression.ZipFile]::ExtractToDirectory($zip, $extract)
	$packageVersion = ConvertTo-DeployVersion ([Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $extract 'NLBE-Bot.dll')).ProductVersion)
	if ($packageVersion -ne $new) { return & $refuse 'package-invalid' "The package contains v$packageVersion, not v$new." }
	Write-DeployLog Information "The package is complete ($($entries.Count) entries)."

	# 3. Requirements.
	try {
		$runtimes = @(& $Dotnet --list-runtimes)
		if ($LASTEXITCODE -ne 0) { throw "dotnet --list-runtimes exited with code $LASTEXITCODE." }
	}
	catch {
		return & $refuse 'requirements-not-met' "The installed .NET runtimes could not be listed: $($_.Exception.Message)"
	}
	$missing = @(Get-RequiredFramework (Get-Content -LiteralPath (Join-Path $extract 'NLBE-Bot.runtimeconfig.json') -Raw) |
		Where-Object { -not (Test-FrameworkAvailable $_ $runtimes) })
	if ($missing.Count -gt 0) {
		return & $refuse 'requirements-not-met' "Missing: $(($missing | ForEach-Object { "$($_.Name) $($_.Version)" }) -join ', ')."
	}
	Write-DeployLog Information 'The requirements are met.'

	# 4-6. Stop, back up, replace.
	if (-not (Invoke-ServiceStop)) {
		Write-DeployLog Error 'The service did not stop in time; nothing was changed.'
		return & $refuse 'install-failed' 'The service did not stop in time.'
	}
	$backup = Backup-ProgramFolder $installed
	$installFailed = $false
	try {
		$plan = Get-ReplacementPlan -PackageFiles (Get-RelativeFilePath $extract) -InstalledFiles (Get-RelativeFilePath $InstallFolder)
		Copy-ProgramFile -Source $extract -Plan $plan
	}
	catch {
		$installFailed = $true
		Write-DeployLog Error "Installing v$new failed: $($_.Exception.Message)"
	}

	# 7-8. Start and check.
	$ready = $false
	if (-not $installFailed) {
		$since = [DateTimeOffset]::Now
		try {
			Invoke-ServiceStart
			Write-DeployLog Information "Waiting up to $ReadyTimeoutSeconds seconds for v$new to be ready."
			$ready = Wait-BotReady -ReadyVersion $new -Since $since
		}
		catch {
			Write-DeployLog Error "Starting v$new failed: $($_.Exception.Message)"
		}
	}
	if ($ready) {
		Write-DeployLog Information "v$new is ready."
		Clear-FailedVersion $state $new | Out-Null
		$state.downloadFailures = [pscustomobject]@{ version = $null; count = 0 }
		$state.holdUpTo = $null
		if ($requested) {
			# A manual deployment of an older version holds the automatic updates until a newer release appears.
			try {
				$latest = ConvertTo-DeployVersion (Invoke-GitHubApi "repos/$script:Repository/releases/latest").tag_name
				if ($latest -and (Compare-DeployVersion $new $latest) -lt 0) {
					$state.holdUpTo = $latest
					Write-DeployLog Information "Automatic updates are held until a release newer than v$latest appears."
				}
			}
			catch {
				Write-DeployLog Warning "The latest release could not be checked: $($_.Exception.Message)"
			}
		}
		Save-DeployState -State $state -Path $statePath
		Write-StatusFile -Outcome 'updated' -PreviousVersion $installed -NewVersion $new
		Write-DeployLog Information "Deployment of v$new finished."
		return 0
	}

	# Roll back.
	$reason = if ($installFailed) { 'install-failed' } else { 'not-ready' }
	Write-DeployLog Error "v$new did not become ready ($reason); rolling back to v$installed."
	Add-FailedVersion $state $new | Out-Null
	Save-DeployState -State $state -Path $statePath
	try {
		if (-not (Invoke-ServiceStop)) { throw 'The service did not stop in time.' }
		$restorePlan = Get-ReplacementPlan -PackageFiles (Get-RelativeFilePath $backup) -InstalledFiles (Get-RelativeFilePath $InstallFolder)
		Copy-ProgramFile -Source $backup -Plan $restorePlan
		$since = [DateTimeOffset]::Now
		Invoke-ServiceStart
		if (-not (Wait-BotReady -ReadyVersion $installed -Since $since)) { throw "v$installed did not become ready." }
	}
	catch {
		Write-DeployLog Error "The rollback to v$installed failed: $($_.Exception.Message) Manual intervention is needed; the backup is $(Split-Path $backup -Leaf)."
		return 5
	}
	Write-DeployLog Error "Rolled back: v$installed is running again."
	Write-StatusFile -Outcome 'rolled-back' -PreviousVersion $installed -NewVersion $new -Reason $reason
	return 4
}

# Main.

$exitCode = 1
$lock = $null
try {
	foreach ($pair in @(@('InstallFolder', $InstallFolder), @('BackupFolder', $BackupFolder), @('StateFolder', $StateFolder))) {
		if (-not [IO.Path]::IsPathRooted($pair[1])) { throw "$($pair[0]) must be an absolute path." }
	}
	if (-not (Test-Path -LiteralPath $InstallFolder)) { throw 'The install folder does not exist.' }
	$InstallFolder = (Resolve-Path -LiteralPath $InstallFolder).Path.TrimEnd('\')
	$install = $InstallFolder + '\'
	foreach ($pair in @(@('BackupFolder', $BackupFolder), @('StateFolder', $StateFolder))) {
		if (([IO.Path]::GetFullPath($pair[1]).TrimEnd('\') + '\').StartsWith($install, [StringComparison]::OrdinalIgnoreCase)) {
			throw "$($pair[0]) must not be inside the install folder."
		}
	}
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
		if (-not $script:DryRun) {
			foreach ($name in Get-ExpiredDeployLog -FileNames (Get-ChildItem -LiteralPath $script:LogFolder -Filter 'nlbe-deploy-*.log' | ForEach-Object Name)) {
				Remove-Item -LiteralPath (Join-Path $script:LogFolder $name) -Force
			}
		}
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
exit $exitCode
