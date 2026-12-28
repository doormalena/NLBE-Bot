<#
.SYNOPSIS
	Brings the deployment scripts on this server to those of a release of NLBE-Bot, by default the latest one, after
	verifying where they came from.

.DESCRIPTION
	The updater never replaces its own code. An administrator runs this script when the deployment scripts changed; the bot
	warns about that in Bot Test. Never run the copy in the program folder of the bot: the updater's account can write
	there. It needs PowerShell 7, the GitHub CLI (gh, no sign-in needed) and
	network access to GitHub, but no copy of the repository. It never touches the bot, its service or the scheduled task.

	Before it changes anything, it:
	 1. gets the release from the public GitHub API, and the commit its tag points to;
	 2. downloads the package of the release and verifies its build attestation for exactly that commit (gh attestation
	    verify, signer workflow release.yml on main). Without a verified attestation nothing is changed;
	 3. downloads the scripts of tools/deploy at that commit, and checks each against its hash in git and for syntax
	    errors.

	Then it replaces the scripts that differ:
	 - in -Folder, all scripts of the release. A script that the release does not have is left alone;
	 - in <StateFolder>\bin, the copy of the scheduled task, only the scripts the installer puts there. The rights on the
	   folder and the files stay as they are.
	The previous versions are kept in <Folder>\previous-scripts. When a replacement fails, all files are put back.

.PARAMETER Folder
	The folder with the scripts for runs by hand. Default: the folder of this script. It must be outside of the state
	folder and the program folder of the bot, because the updater's account can write there.

.PARAMETER StateFolder
	The updater's own folder (see Deploy-NlbeBot.ps1). When given, <StateFolder>\bin is updated too if it exists, and
	nothing is replaced while a deployment is running.

.PARAMETER Version
	Use the scripts of this release (for example 3.25.1) instead of the latest.

.PARAMETER Gh
	The GitHub CLI command. Default gh.

.EXAMPLE
	.\Update-NlbeDeployScripts.ps1 -StateFolder <StateFolder> -WhatIf

	Verifies the latest release and shows which scripts would change.

.EXAMPLE
	.\Update-NlbeDeployScripts.ps1 -StateFolder <StateFolder>

	Updates the scripts next to this script and the copy of the scheduled task.
#>
#Requires -Version 7.0
[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSReviewUnusedParameter', '', Justification = 'Used by the functions of this script.')]
[CmdletBinding(SupportsShouldProcess)]
param(
	[string] $Folder = $PSScriptRoot,
	[string] $StateFolder,
	[string] $Version,
	[string] $Gh = 'gh'
)

$ErrorActionPreference = 'Stop'
# This script can replace that file by the one of an older release. So it only uses functions that the file has had since
# v3.25.1, and has its own version of the few steps it shares with Deploy-NlbeBot.ps1.
. (Join-Path $PSScriptRoot 'NlbeDeploy.Functions.ps1')

$script:SourceRepository = 'doormalena/NLBE-Bot'
$script:InstallerScript = 'Install-NlbeDeployTask.ps1'
# What the installer copies to <StateFolder>\bin.
$script:TaskScripts = @('Deploy-NlbeBot.ps1', 'NlbeDeploy.Functions.ps1')

# Small wrappers around the machine, so the tests can replace them.

function Write-Step {
	param([string] $Message)
	Write-Information $Message -InformationAction Continue
}

function Test-Administrator {
	if (-not $IsWindows) { return $false }
	$principal = [Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent())
	return $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

function Invoke-Gh {
	<# Runs the GitHub CLI; returns the output lines and the exit code. #>
	param([string[]] $Arguments)
	$output = @(& $Gh @Arguments 2>&1)
	return [pscustomobject]@{ Output = $output; ExitCode = $LASTEXITCODE }
}

function Write-ScriptFile {
	<# Replaces a file in one step, so a reader never sees half of it. An existing file keeps its access rights; a new one gets those of the folder. #>
	param([string] $Path, [byte[]] $Content)
	$new = "$Path.new"
	try {
		[IO.File]::WriteAllBytes($new, $Content)
		if ([IO.File]::Exists($Path)) { [IO.File]::Replace($new, $Path, [NullString]::Value) }
		else { [IO.File]::Move($new, $Path) }
	}
	finally {
		[IO.File]::Delete($new)
	}
}

# The release and its scripts.

function Get-GitHubResource {
	<# Reads from the public GitHub API, without a token. Returns nothing when it does not exist (HTTP 404). #>
	param([string] $Path)
	try {
		return Invoke-RestMethod -Uri "https://api.github.com/repos/$script:SourceRepository/$Path" -TimeoutSec 30 -Headers @{
			Accept = 'application/vnd.github+json'; 'X-GitHub-Api-Version' = '2022-11-28'; 'User-Agent' = 'NLBE-Bot-Deploy'
		}
	}
	catch [Microsoft.PowerShell.Commands.HttpResponseException] {
		$status = [int] $_.Exception.Response.StatusCode
		if ($status -eq 404) { return }
		throw "GitHub refused the request for $Path (HTTP $status; 403 or 429 can mean that the rate limit is reached, try again in an hour)."
	}
	catch {
		throw "GitHub could not be reached for ${Path}: $($_.Exception.Message)"
	}
}

function Get-RequestedRelease {
	<# The release to take the scripts from: its version, its package and the commit its tag points to. #>
	$path = 'releases/latest'
	$name = 'published release'
	if ($Version) {
		$requested = ConvertTo-DeployVersion $Version
		if (-not $requested) { throw "'$Version' is not a version like 3.25.1." }
		$path = "releases/tags/v$requested"
		$name = "release v$requested"
	}
	$release = Get-GitHubResource $path
	if (-not $release) { throw "There is no $name." }
	$number = ConvertTo-DeployVersion $release.tag_name
	if (-not $number -or ($Version -and $number -ne $requested)) { throw "GitHub returned the unexpected release '$($release.tag_name)'." }
	if ($release.draft -or $release.prerelease) { throw "Release v$number is a draft or pre-release." }
	$package = Find-PackageAsset -Release $release -Version $number
	if (-not $package) { throw "Release v$number has no package." }
	return [pscustomobject]@{ Version = $number; Package = $package; Commit = Get-TagCommit $release.tag_name }
}

function Get-TagCommit {
	<# The commit of a tag. An annotated tag points to a tag object first. #>
	param([string] $Tag)
	$target = (Get-GitHubResource "git/ref/tags/$Tag").object
	for ($depth = 0; $target.type -eq 'tag' -and $depth -lt 5; $depth++) {
		$target = (Get-GitHubResource "git/tags/$($target.sha)").object
	}
	if ($target.type -ne 'commit' -or $target.sha -notmatch '^[0-9a-f]{40}$') { throw "The commit of $Tag could not be found." }
	return $target.sha
}

function Save-AttestationBundle {
	<# Writes the attestations GitHub has for a package to a file that gh can read without signing in. #>
	param([string] $Digest, [string] $Path)
	$lines = foreach ($attestation in (Get-GitHubResource "attestations/$Digest").attestations) {
		if ($attestation.bundle) {
			ConvertTo-Json $attestation.bundle -Depth 50 -Compress
		}
		elseif ("$($attestation.bundle_url)" -like 'https://*') {
			$compressed = (Invoke-WebRequest -Uri $attestation.bundle_url -TimeoutSec 30 -UserAgent 'NLBE-Bot-Deploy').Content
			[Text.Encoding]::UTF8.GetString((ConvertFrom-SnappyBlock $compressed)).Trim()
		}
	}
	if (-not $lines) { throw 'GitHub has no attestation for the package of this release; its scripts are not used.' }
	[IO.File]::WriteAllLines($Path, [string[]] @($lines))
}

function Invoke-GhWithoutCredential {
	<# Runs gh without the tokens and settings of the administrator, and restores the environment of the session. #>
	param([string[]] $Arguments, [string] $ConfigFolder)
	$temporary = @{
		GH_TOKEN = $null; GITHUB_TOKEN = $null; GH_ENTERPRISE_TOKEN = $null; GITHUB_ENTERPRISE_TOKEN = $null
		GH_CONFIG_DIR = $ConfigFolder; GH_PROMPT_DISABLED = '1'; GH_NO_UPDATE_NOTIFIER = '1'
	}
	$saved = @{}
	foreach ($name in $temporary.Keys) { $saved[$name] = [Environment]::GetEnvironmentVariable($name) }
	try {
		foreach ($name in $temporary.Keys) { [Environment]::SetEnvironmentVariable($name, $temporary[$name] ?? [NullString]::Value) }
		return Invoke-Gh $Arguments
	}
	finally {
		foreach ($name in $saved.Keys) { [Environment]::SetEnvironmentVariable($name, $saved[$name] ?? [NullString]::Value) }
	}
}

function Assert-ReleaseOrigin {
	<# Throws unless the release workflow on main built the package of the release from the commit of its tag. #>
	param($Release, [string] $WorkFolder)
	$package = Join-Path $WorkFolder $Release.Package.name
	Invoke-WebRequest -Uri $Release.Package.browser_download_url -OutFile $package -TimeoutSec 600 -UserAgent 'NLBE-Bot-Deploy'
	$digest = 'sha256:' + (Get-FileHash -LiteralPath $package -Algorithm SHA256).Hash.ToLowerInvariant()
	if ($Release.Package.digest -ne $digest) { throw 'The downloaded package does not match the digest GitHub lists for it.' }
	$bundle = Join-Path $WorkFolder 'attestations.jsonl'
	Save-AttestationBundle -Digest $digest -Path $bundle
	$result = Invoke-GhWithoutCredential -ConfigFolder (Join-Path $WorkFolder 'gh') -Arguments @(
		'attestation', 'verify', $package, '--repo', $script:SourceRepository, '--bundle', $bundle
		'--signer-workflow', "$script:SourceRepository/.github/workflows/release.yml"
		'--source-ref', 'refs/heads/main', '--source-digest', $Release.Commit, '--deny-self-hosted-runners'
	)
	if ($result.ExitCode -ne 0) {
		throw "The attestation of the package was not verified for commit $($Release.Commit) (gh exit code $($result.ExitCode)): $($result.Output -join ' ')"
	}
}

function Get-GitBlobHash {
	<# The hash git gives to the content of a file. Git defines it as SHA-1; what protects the scripts is the attested commit. #>
	param([byte[]] $Content)
	$header = [Text.Encoding]::ASCII.GetBytes("blob $($Content.Length)`0")
	return [Convert]::ToHexString([Security.Cryptography.SHA1]::HashData([byte[]] ($header + $Content))).ToLowerInvariant()
}

function Get-ReleaseScript {
	<# The scripts of tools/deploy at a commit (Name, Content), checked. They stay in memory until they are installed. #>
	param([string] $Commit)
	$entries = @(Get-GitHubResource "contents/tools/deploy?ref=$Commit" | ForEach-Object { $_ } |
		Where-Object { $_.type -eq 'file' -and $_.name -match '^[A-Za-z0-9][A-Za-z0-9._-]*\.ps1$' })
	foreach ($required in $script:TaskScripts + $script:InstallerScript) {
		if ($entries.name -notcontains $required) { throw "The release has no $required." }
	}
	foreach ($entry in $entries) {
		$content = [Convert]::FromBase64String((Get-GitHubResource "git/blobs/$($entry.sha)").content)
		if ((Get-GitBlobHash $content) -ne $entry.sha) { throw "The download of $($entry.name) does not match the commit of the release." }
		$syntaxErrors = $null
		[Management.Automation.Language.Parser]::ParseInput([Text.Encoding]::UTF8.GetString($content), [ref] $null, [ref] $syntaxErrors) | Out-Null
		if ($syntaxErrors) { throw "$($entry.name) of the release has a syntax error: $($syntaxErrors[0].Message)" }
		[pscustomobject]@{ Name = $entry.name; Content = $content; Hash = $entry.sha }
	}
}

function Get-VerifiedScript {
	<# Verifies the release in a temporary folder and returns its scripts. #>
	param($Release)
	# .NET instead of cmdlets: this folder is also needed with -WhatIf.
	$work = [IO.Directory]::CreateTempSubdirectory('nlbe-scripts-').FullName
	try {
		Assert-ReleaseOrigin -Release $Release -WorkFolder $work
		return Get-ReleaseScript $Release.Commit
	}
	finally {
		Remove-Item -LiteralPath $work -Recurse -Force -WhatIf:$false -Confirm:$false -ErrorAction SilentlyContinue
	}
}

# The files on this server.

function Assert-ScriptFolder {
	<# Throws when a folder is unusable. #>
	foreach ($path in @($Folder, $StateFolder) | Where-Object { $_ }) {
		if (-not [IO.Path]::IsPathFullyQualified($path)) { throw "'$path' is not an absolute path." }
		if (-not (Test-Path -LiteralPath $path -PathType Container)) { throw "The folder '$path' does not exist." }
	}
	if (-not $StateFolder) { return }
	$separator = [IO.Path]::DirectorySeparatorChar
	$state = [IO.Path]::GetFullPath($StateFolder).TrimEnd('\', '/') + $separator
	if (([IO.Path]::GetFullPath($Folder).TrimEnd('\', '/') + $separator).StartsWith($state, [StringComparison]::OrdinalIgnoreCase)) {
		throw "'$Folder' must not be inside the state folder: the updater's account can write there."
	}
}

function Get-TaskScriptFolder {
	<# The folder with the scheduled task's copy of the scripts, or nothing when there is none to update. #>
	if (-not $StateFolder) {
		Write-Step '-StateFolder was not given: the copy of the scheduled task is not checked, nor whether a deployment is running.'
		return
	}
	$bin = Join-Path $StateFolder 'bin'
	if (Test-Path -LiteralPath $bin) { return $bin }
	Write-Step "$StateFolder has no bin folder, so the scheduled task is not installed; only $Folder is checked."
}

function Get-ScriptTarget {
	<# The folders to update, each with the scripts of the release that belong there and the ones that differ. #>
	param([object[]] $Scripts, [string] $Bin)
	$targets = @([pscustomobject]@{ Path = $Folder; Label = 'folder'; Scripts = $Scripts; Changes = @() })
	if ($Bin) {
		$targets += [pscustomobject]@{ Path = $Bin; Label = 'bin'; Scripts = @($Scripts | Where-Object Name -In $script:TaskScripts); Changes = @() }
	}
	foreach ($target in $targets) {
		$target.Changes = @(foreach ($item in $target.Scripts) {
			$path = Join-Path $target.Path $item.Name
			$previous = if (Test-Path -LiteralPath $path) { , [IO.File]::ReadAllBytes($path) }
			if ($null -eq $previous -or (Get-GitBlobHash $previous) -ne $item.Hash) {
				[pscustomobject]@{ Name = $item.Name; Path = $path; Content = $item.Content; Previous = $previous; Label = $target.Label }
			}
		})
		$target
	}
}

function Backup-Script {
	<# Keeps the previous scripts in -Folder, where the updater's account cannot change them. Returns the backup folder, or nothing. #>
	param([object[]] $Changes)
	$existing = @($Changes | Where-Object { $null -ne $_.Previous })
	if ($existing.Count -eq 0) { return }
	$backup = Join-Path $Folder 'previous-scripts' ([DateTime]::Now.ToString('yyyyMMdd-HHmmss', [Globalization.CultureInfo]::InvariantCulture))
	foreach ($change in $existing) {
		$directory = Join-Path $backup $change.Label
		[IO.Directory]::CreateDirectory($directory) | Out-Null
		[IO.File]::WriteAllBytes((Join-Path $directory $change.Name), $change.Previous)
	}
	return $backup
}

function Undo-ScriptChange {
	<# Puts the previous files back; returns the paths for which that failed. #>
	param([object[]] $Changes)
	foreach ($change in $Changes) {
		try {
			if ($null -eq $change.Previous) { [IO.File]::Delete($change.Path) }
			else { Write-ScriptFile -Path $change.Path -Content $change.Previous }
		}
		catch {
			$change.Path
		}
	}
}

function Install-ScriptChange {
	<# Replaces the files, all or none: also when it is interrupted, the files that were replaced are put back. #>
	param([object[]] $Changes, [string] $Backup)
	$replaced = [Collections.Generic.List[object]]::new()
	$failure = $null
	$completed = $false
	try {
		foreach ($change in $Changes) {
			Write-ScriptFile -Path $change.Path -Content $change.Content
			$replaced.Add($change)
		}
		$completed = $true
	}
	catch {
		$failure = "Replacing $($change.Path) failed: $($_.Exception.Message)"
	}
	finally {
		$left = if (-not $completed) { @(Undo-ScriptChange $replaced) }
	}
	if ($completed) { return }
	if ($left) { throw "$failure These files could not be put back: $($left -join ', '). Copy them from $Backup." }
	throw "$failure The scripts that were already replaced were put back."
}

function Write-TargetReport {
	param($Target, [string] $Verb)
	$current = @($Target.Scripts.Name | Where-Object { $_ -notin $Target.Changes.Name })
	$parts = @(
		if ($Target.Changes) { "$Verb $($Target.Changes.Name -join ', ')" }
		if ($current) { "already current: $($current -join ', ')" }
	)
	Write-Step "$($Target.Path): $($parts -join '; ')."
}

function Write-UpdateReport {
	<# Says per folder what changed, and whether the installer has to run again. #>
	param([object[]] $Targets, [object[]] $Approved, [string] $Bin)
	foreach ($target in $Targets) {
		Write-TargetReport -Target $target -Verb $(if ($target -in $Approved) { 'updated' } else { 'would update' })
	}
	if ($Targets[0].Changes.Name -contains $script:InstallerScript -and ($Bin -or -not $StateFolder)) {
		Write-Step "$script:InstallerScript changed: if the scheduled task is installed, run it again with the same parameters as before (see the README)."
	}
}

function Lock-Deployment {
	<# Takes the lock of the updater, so no deployment runs while its scripts are replaced. #>
	try {
		return [IO.File]::Open((Join-Path $StateFolder 'deploy.lock'), [IO.FileMode]::OpenOrCreate, [IO.FileAccess]::ReadWrite, [IO.FileShare]::None)
	}
	catch [IO.IOException] {
		throw 'A deployment is running, or its lock file cannot be opened. Nothing was changed; try again in a few minutes.'
	}
}

function Update-DeployScript {
	[CmdletBinding(SupportsShouldProcess)]
	param()
	if (-not $WhatIfPreference -and -not (Test-Administrator)) {
		throw 'Run this script from an elevated PowerShell 7 on Windows (or use -WhatIf).'
	}
	Assert-ScriptFolder
	$bin = Get-TaskScriptFolder

	$release = Get-RequestedRelease
	$scripts = @(Get-VerifiedScript $release)
	Write-Step "The scripts of v$($release.Version) are verified (commit $($release.Commit))."

	$lock = if ($StateFolder -and -not $WhatIfPreference) { Lock-Deployment }
	try {
		$targets = @(Get-ScriptTarget -Scripts $scripts -Bin $bin)
		$approved = @($targets | Where-Object { $_.Changes -and $PSCmdlet.ShouldProcess($_.Path, "Replace $($_.Changes.Name -join ', ') by v$($release.Version)") })
		$changes = @($approved.Changes)
		if ($changes) {
			$backup = Backup-Script $changes
			Install-ScriptChange -Changes $changes -Backup $backup
			if ($backup) { Write-Step "The previous scripts are in $backup." }
		}
	}
	finally {
		if ($lock) { $lock.Dispose() }
	}
	Write-UpdateReport -Targets $targets -Approved $approved -Bin $bin
}

# The tests dot-source this file to reach the functions; only a real run updates the scripts.
if ($MyInvocation.InvocationName -ne '.') {
	Update-DeployScript
}
