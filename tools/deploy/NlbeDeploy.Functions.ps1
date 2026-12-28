<#
.SYNOPSIS
	The logic of Deploy-NlbeBot.ps1 that does not touch the machine: version and release selection, the file
	replacement plan, ready-line matching, deploy-status.json, the log line format and the failed-version memory.

.DESCRIPTION
	Dot-sourced by Deploy-NlbeBot.ps1 (it must stay next to it) and by the Pester tests. Nothing here starts, stops
	or deletes anything, so it can be tested without a service.
#>

# Files and folders of the program folder that belong to the bot's runtime and are never replaced, restored or removed.
# The first segment of a relative path is compared, so 'logs\' covers everything below it.
# botstate.json.bak is the bot's previous state and botstate.json.tmp the one it is writing. blitzkit-tanks.pb is the
# bot's copy of the BlitzKit tank definitions, so a restart after an update does not depend on BlitzKit. hof-backups\ has
# the backups of the Hall of Fame for nlbe restorehof.
$script:ProtectedNames = @('botstate.json', 'botstate.json.bak', 'botstate.json.tmp', 'deploy-status.json', 'blitzkit-tanks.pb', 'blitzkit-tanks.pb.tmp', 'hof-backups', 'logs')

# Files a package must contain to count as complete.
$script:RequiredPackageFiles = @(
	'NLBE-Bot.exe', 'NLBE-Bot.dll', 'NLBE-Bot.deps.json', 'NLBE-Bot.runtimeconfig.json',
	'WorldOfTanksBlitzApi.dll', 'appsettings.json'
)

# The reason codes of deploy-status.json (see the contract in CLAUDE.md).
$script:ReasonCodes = @('not-ready', 'attestation-failed', 'requirements-not-met', 'download-failed', 'package-invalid', 'install-failed')
$script:Outcomes = @('updated', 'rolled-back', 'refused')

$script:Repository = 'doormalena/NLBE-Bot'

# Versions.

function ConvertTo-DeployVersion {
	<# Returns the MajorMinorPatch of a tag ('v3.8.32'), a version ('3.8.32') or an informational version ('3.8.32+Sha.abc'), or $null. #>
	param([string] $Text)
	if ($Text -match '^\s*v?(?<v>\d+\.\d+\.\d+)(?:[+-].*)?\s*$') {
		return $Matches['v']
	}
	return $null
}

function Compare-DeployVersion {
	<# -1, 0 or 1 like CompareTo, for two MajorMinorPatch strings. #>
	param([string] $Left, [string] $Right)
	return ([version] $Left).CompareTo([version] $Right)
}

# Release selection.

function Select-Release {
	<#
		Decides what to do with the latest release (an object like the GitHub API returns: tag_name, draft, prerelease).
		Returns Action ('Install' or 'Skip'), the Version and the Reason in words (for the log).
		-State: the failed-version memory (see Get-DeployState). -Requested: a version given by hand: it is installed
		even when it failed before, and an older one is allowed (a manual rollback).
	#>
	param(
		[Parameter(Mandatory)] $Release,
		[string] $InstalledVersion,
		$State,
		[string] $Requested
	)

	$version = ConvertTo-DeployVersion $Release.tag_name
	if (-not $version) {
		return [pscustomobject]@{ Action = 'Skip'; Version = $null; Reason = "The tag '$($Release.tag_name)' is not a version." }
	}
	if ($Release.draft -or $Release.prerelease) {
		return [pscustomobject]@{ Action = 'Skip'; Version = $version; Reason = "Release v$version is a draft or pre-release." }
	}
	if ($InstalledVersion -and (Compare-DeployVersion $version $InstalledVersion) -eq 0) {
		return [pscustomobject]@{ Action = 'Skip'; Version = $version; Reason = "v$version is already installed." }
	}
	if ($Requested) {
		return [pscustomobject]@{ Action = 'Install'; Version = $version; Reason = "v$version was requested." }
	}
	if ($InstalledVersion -and (Compare-DeployVersion $version $InstalledVersion) -lt 0) {
		return [pscustomobject]@{ Action = 'Skip'; Version = $version; Reason = "The latest release v$version is older than the installed v$InstalledVersion." }
	}
	if ($State -and $State.failedVersions -contains $version) {
		return [pscustomobject]@{ Action = 'Skip'; Version = $version; Reason = "v$version failed before; a newer release or a run with -Version retries it." }
	}
	if ($State -and $State.holdUpTo -and (Compare-DeployVersion $version $State.holdUpTo) -le 0) {
		return [pscustomobject]@{ Action = 'Skip'; Version = $version; Reason = "Automatic updates are held up to v$($State.holdUpTo) after a manual deployment of an older version." }
	}
	return [pscustomobject]@{ Action = 'Install'; Version = $version; Reason = "v$version is newer than the installed version." }
}

function Get-PackageAssetName {
	param([Parameter(Mandatory)] [string] $Version)
	return "NLBE-Bot-$Version-win-x64.zip"
}

function Find-PackageAsset {
	<# The package asset of a release, or $null. Only a download URL on this repository's releases is accepted. #>
	param([Parameter(Mandatory)] $Release, [Parameter(Mandatory)] [string] $Version)
	$name = Get-PackageAssetName $Version
	$prefix = "https://github.com/$script:Repository/releases/download/"
	$asset = @($Release.assets) | Where-Object { $_.name -eq $name } | Select-Object -First 1
	if ($asset -and ([string] $asset.browser_download_url).StartsWith($prefix, [StringComparison]::Ordinal)) {
		return $asset
	}
	return $null
}

# Failed-version memory (the updater's own state file, never in the bot folder).

function Get-DeployState {
	<# Reads the state file; a missing or damaged file gives an empty state. #>
	param([Parameter(Mandatory)] [string] $Path)
	$state = [pscustomobject]@{ failedVersions = @(); holdUpTo = $null; downloadFailures = [pscustomobject]@{ version = $null; count = 0 } }
	if (Test-Path -LiteralPath $Path) {
		try {
			$json = Get-Content -LiteralPath $Path -Raw | ConvertFrom-Json
			$state.failedVersions = @($json.failedVersions | Where-Object { $_ })
			$state.holdUpTo = $json.holdUpTo
			if ($json.downloadFailures) { $state.downloadFailures = $json.downloadFailures }
		}
		catch {
			return $state
		}
	}
	return $state
}

function Add-FailedVersion {
	param([Parameter(Mandatory)] $State, [Parameter(Mandatory)] [string] $Version)
	if ($State.failedVersions -notcontains $Version) {
		$State.failedVersions = @($State.failedVersions) + $Version
	}
	return $State
}

function Clear-FailedVersion {
	param([Parameter(Mandatory)] $State, [Parameter(Mandatory)] [string] $Version)
	$State.failedVersions = @($State.failedVersions | Where-Object { $_ -ne $Version })
	return $State
}

function Register-DownloadFailure {
	<# Counts consecutive download failures of one version; returns the new count. #>
	param([Parameter(Mandatory)] $State, [Parameter(Mandatory)] [string] $Version)
	if ($State.downloadFailures.version -eq $Version) {
		$State.downloadFailures.count = [int] $State.downloadFailures.count + 1
	}
	else {
		$State.downloadFailures = [pscustomobject]@{ version = $Version; count = 1 }
	}
	return [int] $State.downloadFailures.count
}

function Save-DeployState {
	param([Parameter(Mandatory)] $State, [Parameter(Mandatory)] [string] $Path)
	Write-FileAtomic -Path $Path -Content ($State | ConvertTo-Json -Depth 4)
}

function Write-FileAtomic {
	<# Writes a temp file next to the target and moves it over the target, so a reader never sees a half-written file. #>
	param([Parameter(Mandatory)] [string] $Path, [Parameter(Mandatory)] [string] $Content)
	$temp = "$Path.tmp"
	[IO.File]::WriteAllText($temp, $Content, [Text.UTF8Encoding]::new($false))
	[IO.File]::Move($temp, $Path, $true)
}

# deploy-status.json.

function Get-DeployStatus {
	<# The content of deploy-status.json as an ordered hashtable, in the shape of the contract. #>
	param(
		[Parameter(Mandatory)] [string] $Outcome,
		[Parameter(Mandatory)] [string] $PreviousVersion,
		[Parameter(Mandatory)] [string] $Version,
		[string] $Reason,
		[string] $ScriptsFingerprint,
		[datetime] $TimeUtc = [datetime]::UtcNow,
		[guid] $Id = [guid]::NewGuid()
	)
	if ($Outcome -notin $script:Outcomes) { throw "Unknown outcome '$Outcome'." }
	if ($Outcome -eq 'updated' -and $Reason) { throw 'An update has no reason.' }
	if ($Outcome -ne 'updated' -and $Reason -notin $script:ReasonCodes) { throw "Unknown reason '$Reason'." }
	return [ordered]@{
		id = $Id.ToString()
		outcome = $Outcome
		previousVersion = $PreviousVersion
		version = $Version
		timeUtc = $TimeUtc.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", [Globalization.CultureInfo]::InvariantCulture)
		reason = if ($Reason) { $Reason } else { $null }
		releaseUrl = "https://github.com/$script:Repository/releases/tag/v$Version"
		scriptsFingerprint = if ($ScriptsFingerprint) { $ScriptsFingerprint } else { $null }
	}
}

function Get-ScriptsFingerprint {
	<#
		The fingerprint of the scripts the updater runs, for deploy-status.json: the SHA-256 (lowercase hex) of the text with
		one line '<name> <SHA-256 of the file>' per script, in this order and each ended by LF. The bot calculates the same
		for the scripts in its package (DeployScriptsCheck.cs), so change both together.
	#>
	param([Parameter(Mandatory)] [string] $Folder)
	$text = ''
	foreach ($name in 'Deploy-NlbeBot.ps1', 'NlbeDeploy.Functions.ps1') {
		$text += "$name $((Get-FileHash -LiteralPath (Join-Path $Folder $name) -Algorithm SHA256 -ErrorAction Stop).Hash.ToLowerInvariant())`n"
	}
	return [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($text))).ToLowerInvariant()
}

function ConvertTo-DeployStatusJson {
	param([Parameter(Mandatory)] $Status)
	return ($Status | ConvertTo-Json -Depth 3)
}

# Log format of the bot's Serilog files: 2026-12-15 20:21:07.022 +01:00 [INF] Deploy: <message>

function Format-DeployLogLine {
	param(
		[Parameter(Mandatory)] [ValidateSet('Debug', 'Information', 'Warning', 'Error')] [string] $Level,
		[Parameter(Mandatory)] [string] $Message,
		[DateTimeOffset] $Time = [DateTimeOffset]::Now
	)
	$code = switch ($Level) { 'Debug' { 'DBG' } 'Information' { 'INF' } 'Warning' { 'WRN' } 'Error' { 'ERR' } }
	$stamp = $Time.ToString('yyyy-MM-dd HH:mm:ss.fff zzz', [Globalization.CultureInfo]::InvariantCulture)
	# One line per entry: the Serilog files and the log review read line by line.
	$clean = ($Message -replace '[\r\n]+', ' ').Trim()
	return "$stamp [$code] Deploy: $clean"
}

function Get-DeployLogFileName {
	param([DateTimeOffset] $Time = [DateTimeOffset]::Now)
	return 'nlbe-deploy-{0}.log' -f $Time.ToString('yyyyMMdd', [Globalization.CultureInfo]::InvariantCulture)
}

function Get-ExpiredDeployLog {
	<# The names of the deploy logs older than -Days days (by the date in the name). #>
	param([string[]] $FileNames, [DateTimeOffset] $Now = [DateTimeOffset]::Now, [int] $Days = 30)
	$limit = $Now.Date.AddDays(-$Days)
	foreach ($name in $FileNames) {
		if ($name -match '^nlbe-deploy-(?<d>\d{8})\.log$') {
			$date = [datetime]::ParseExact($Matches['d'], 'yyyyMMdd', [Globalization.CultureInfo]::InvariantCulture)
			if ($date -lt $limit) { $name }
		}
	}
}

# Ready detection.

function Test-ReadyLine {
	<# True when the line is the bot's ready line of exactly this version (MajorMinorPatch), at or after -Since. #>
	param([Parameter(Mandatory)] [string] $Line, [Parameter(Mandatory)] [string] $Version, [DateTimeOffset] $Since = [DateTimeOffset]::MinValue)
	$escaped = [regex]::Escape($Version)
	if ($Line -notmatch "Client \(v$escaped(\+[^)]*)?\) is ready to process events") { return $false }
	if ($Line -match '^(?<t>\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}\.\d{3} [+-]\d{2}:\d{2}) ') {
		$time = [DateTimeOffset]::Parse($Matches['t'], [Globalization.CultureInfo]::InvariantCulture)
		return $time -ge $Since
	}
	return $false
}

# Package checks and the file replacement plan.

function Test-PackageEntry {
	<# Checks the entry names of the package archive. Returns the problems (empty when the package is complete and safe). #>
	param([string[]] $Entries)
	$problems = [Collections.Generic.List[string]]::new()
	$names = @($Entries | ForEach-Object { ($_ -replace '/', '\').TrimEnd('\') } | Where-Object { $_ })
	foreach ($name in $names) {
		if ([IO.Path]::IsPathRooted($name) -or $name.StartsWith('\') -or $name -match '(^|\\)\.\.(\\|$)' -or $name -match ':') {
			$problems.Add("Unsafe entry name: $name")
		}
	}
	foreach ($required in $script:RequiredPackageFiles) {
		if ($names -notcontains $required) { $problems.Add("Missing file: $required") }
	}
	return $problems.ToArray()
}

function Test-ProtectedPath {
	param([Parameter(Mandatory)] [string] $RelativePath)
	$first = ($RelativePath -replace '/', '\').TrimStart('\').Split('\')[0]
	return $script:ProtectedNames -contains $first.ToLowerInvariant()
}

function Get-ReplacementPlan {
	<#
		Compares the files of the package with the files in the program folder (both as relative paths of files only).
		Copy: every package file that is not protected. Remove: every installed file that is not in the package and not
		protected. Protected files and the logs folder are never in the plan.
	#>
	param([string[]] $PackageFiles, [string[]] $InstalledFiles)
	$normalize = { param($p) ($p -replace '/', '\').TrimStart('\') }
	$package = @($PackageFiles | ForEach-Object { & $normalize $_ } | Where-Object { -not (Test-ProtectedPath $_) })
	$installed = @($InstalledFiles | ForEach-Object { & $normalize $_ } | Where-Object { -not (Test-ProtectedPath $_) })
	$packageSet = [Collections.Generic.HashSet[string]]::new([string[]] $package, [StringComparer]::OrdinalIgnoreCase)
	return [pscustomobject]@{
		Copy = $package
		Remove = @($installed | Where-Object { -not $packageSet.Contains($_) })
	}
}

# Backups.

function Get-BackupName {
	param([Parameter(Mandatory)] [string] $Version, [DateTime] $Time = [DateTime]::Now)
	return 'NLBE-Bot-v{0}-{1}' -f $Version, $Time.ToString('yyyyMMdd-HHmmss', [Globalization.CultureInfo]::InvariantCulture)
}

function Get-ExpiredBackup {
	<# The names of the backups beyond the newest -Keep, by the timestamp in the name. Other names are never returned. #>
	param([string[]] $Names, [int] $Keep = 5)
	$backups = @($Names | Where-Object { $_ -match '^NLBE-Bot-v\d+\.\d+\.\d+-\d{8}-\d{6}$' } |
		Sort-Object { $_.Substring($_.Length - 15) } -Descending)
	if ($backups.Count -gt $Keep) { return @($backups | Select-Object -Skip $Keep) }
	return @()
}

# Requirements.

function Get-RequiredFramework {
	<# The frameworks (Name, Version) a NLBE-Bot.runtimeconfig.json asks for. #>
	param([Parameter(Mandatory)] [string] $RuntimeConfigJson)
	$config = ($RuntimeConfigJson | ConvertFrom-Json).runtimeOptions
	$frameworks = @()
	if ($config.frameworks) { $frameworks += $config.frameworks }
	if ($config.framework) { $frameworks += $config.framework }
	foreach ($f in $frameworks) {
		[pscustomobject]@{ Name = $f.name; Version = $f.version }
	}
}

function Test-FrameworkAvailable {
	<#
		True when `dotnet --list-runtimes` output has the framework in the same major version at or above the required
		one (the default roll-forward policy of the runtime).
	#>
	param([Parameter(Mandatory)] $Required, [string[]] $RuntimeLines)
	$needed = [version] ($Required.Version -replace '[-+].*$', '')
	foreach ($line in $RuntimeLines) {
		if ($line -match '^\s*(?<n>\S+) (?<v>\d+\.\d+\.\d+)(?:[-+]\S*)? \[') {
			if ($Matches['n'] -ne $Required.Name) { continue }
			$have = [version] $Matches['v']
			if ($have.Major -eq $needed.Major -and $have -ge $needed) { return $true }
		}
	}
	return $false
}

# Attestation.

function Read-SnappyLength {
	<# Reads the uncompressed length (a varint) at the start of a Snappy block and moves the cursor behind it. #>
	[OutputType([int])]
	param([byte[]] $Data, $Cursor)
	$length = 0
	$shift = 0
	do {
		$b = [int] $Data[$Cursor.Pos++]
		$length = $length -bor (($b -band 0x7F) -shl $shift)
		$shift += 7
	} while ($b -band 0x80)
	return $length
}

function Copy-SnappyLiteral {
	<# Copies a literal to the output; returns how many bytes it wrote. #>
	[OutputType([int])]
	param([byte[]] $Data, $Cursor, [int] $Tag, [byte[]] $Out, [int] $OutPos)
	$len = $Tag -shr 2
	if ($len -ge 60) {
		$count = $len - 59
		$len = 0
		for ($i = 0; $i -lt $count; $i++) { $len = $len -bor ([int] $Data[$Cursor.Pos++] -shl (8 * $i)) }
	}
	$len++
	[Array]::Copy($Data, $Cursor.Pos, $Out, $OutPos, $len)
	$Cursor.Pos += $len
	return $len
}

function Copy-SnappyBackReference {
	<# Copies earlier output (a 1, 2 or 4 byte offset copy); returns how many bytes it wrote. #>
	[OutputType([int])]
	param([byte[]] $Data, $Cursor, [int] $Tag, [byte[]] $Out, [int] $OutPos)
	$offsetBytes = switch ($Tag -band 3) { 1 { 1 } 2 { 2 } default { 4 } }
	$offset = 0
	for ($i = 0; $i -lt $offsetBytes; $i++) { $offset = $offset -bor ([int] $Data[$Cursor.Pos++] -shl (8 * $i)) }
	if ($offsetBytes -eq 1) {
		$len = (($Tag -shr 2) -band 7) + 4
		$offset = $offset -bor (($Tag -shr 5) -shl 8)
	}
	else {
		$len = ($Tag -shr 2) + 1
	}
	if ($offset -le 0 -or $offset -gt $OutPos) { throw 'Invalid Snappy data.' }
	for ($i = 0; $i -lt $len; $i++) { $Out[$OutPos + $i] = $Out[$OutPos + $i - $offset] }
	return $len
}

function ConvertFrom-SnappyBlock {
	<# Decompresses a Snappy block (GitHub stores attestation bundles that way, as the 'bundle_url' blob). #>
	param([Parameter(Mandatory)] [byte[]] $Data)
	$cursor = [pscustomobject]@{ Pos = 0 }
	$length = Read-SnappyLength $Data $cursor
	if ($length -gt 16MB) { throw 'Snappy data is too large.' }
	$out = [byte[]]::new($length)
	$written = 0
	while ($cursor.Pos -lt $Data.Length) {
		$tag = [int] $Data[$cursor.Pos++]
		if (($tag -band 3) -eq 0) {
			$written += Copy-SnappyLiteral -Data $Data -Cursor $cursor -Tag $tag -Out $out -OutPos $written
		}
		else {
			$written += Copy-SnappyBackReference -Data $Data -Cursor $cursor -Tag $tag -Out $out -OutPos $written
		}
	}
	if ($written -ne $length) { throw 'Invalid Snappy data.' }
	return $out
}

# Service security (used by Install-NlbeDeployTask.ps1).

function Get-ServiceDescriptorWithAce {
	<#
		Adds an allow entry for a SID to the DACL of a service security descriptor (the output of `sc.exe sdshow`), and
		replaces an earlier entry of that SID, so running it again changes nothing. Default rights: query configuration
		and status, enumerate dependents, start, stop, interrogate, user-defined control and read the descriptor. No
		right to change the configuration, delete the service or change its security.
	#>
	param(
		[Parameter(Mandatory)] [string] $Descriptor,
		[Parameter(Mandatory)] [string] $Sid,
		[string] $Rights = 'CCLCSWRPWPLOCRRC'
	)
	$ace = "(A;;$Rights;;;$Sid)"
	$existing = '\(A;;[A-Z]*;;;' + [regex]::Escape($Sid) + '\)'
	$clean = [regex]::Replace($Descriptor.Trim(), $existing, '')
	$sacl = $clean.IndexOf('S:', [StringComparison]::Ordinal)
	if ($sacl -ge 0) { return $clean.Insert($sacl, $ace) }
	return $clean + $ace
}
