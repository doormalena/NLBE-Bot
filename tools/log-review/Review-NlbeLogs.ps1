<#
.SYNOPSIS
	Daily review of the NLBE-Bot logs: builds a digest of everything logged since the last review and lets Claude
	open GitHub issues for new bugs.

.DESCRIPTION
	Meant to run daily from a scheduled task. It reads the bot's logs and the updater's logs (a failed, refused or rolled-back
	deployment is logged at Error by the updater, so it ends up in the digest). The digest only holds warnings, errors and how often each message was
	logged, grouped by message with the numbers replaced, and with anything that looks like a secret masked. Claude can
	only read the digest and the code, and list or create issues (label from-logs); it does not change code.

	Needs PowerShell 7, the GitHub CLI (gh, signed in) and Claude Code (claude, signed in). The folders are parameters,
	so nothing about the machine or the server is in the repository.

.PARAMETER LogFolder
	The folder with the bot's nlbe-bot-*.log files and the updater's nlbe-deploy-*.log files (see tools/deploy), for example the logs folder of the server share.

.PARAMETER RepoFolder
	A checkout of this repository; Claude runs there to read the code.

.PARAMETER WorkFolder
	Where each run's digest, summary and transcript (runs\<yyyyMMdd-HHmm>) and the time of the last review are kept.

.EXAMPLE
	# Install: copy the script outside the checkout, so switching branches doesn't change the script the task runs.
	$work = "$env:USERPROFILE\NLBE-LogReview"
	Copy-Item tools\log-review\Review-NlbeLogs.ps1 $work
	$arguments = "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File `"$work\Review-NlbeLogs.ps1`"" +
		" -LogFolder `"<log folder>`" -RepoFolder `"<repository checkout>`" -WorkFolder `"$work`""
	Register-ScheduledTask -TaskName 'NLBE-Bot log review' `
		-Action (New-ScheduledTaskAction -Execute 'C:\Program Files\PowerShell\7\pwsh.exe' -Argument $arguments -WorkingDirectory $work) `
		-Trigger (New-ScheduledTaskTrigger -Daily -At 18:00) `
		-Settings (New-ScheduledTaskSettingsSet -StartWhenAvailable -RunOnlyIfNetworkAvailable -ExecutionTimeLimit (New-TimeSpan -Hours 1)) `
		-Principal (New-ScheduledTaskPrincipal -UserId "$env:USERDOMAIN\$env:USERNAME" -LogonType Interactive)

	StartWhenAvailable runs a missed review as soon as the machine is back on.

.EXAMPLE
	.\Review-NlbeLogs.ps1 -LogFolder <log folder> -RepoFolder <repository checkout> -WorkFolder <work folder> -DigestOnly

	Only writes the digest, to check what Claude would get.
#>
[CmdletBinding()]
param(
	[Parameter(Mandatory)] [string] $LogFolder,
	[Parameter(Mandatory)] [string] $RepoFolder,
	[Parameter(Mandatory)] [string] $WorkFolder,
	# The GitHub repository the issues are created in.
	[string] $Repo = 'doormalena/NLBE-Bot',
	# How far back the first review, or one after a long break, looks.
	[int] $MaxDays = 7,
	# The Claude Code command.
	[string] $Claude = 'claude',
	# Only write the digest: no Claude run, and the last review time is not updated.
	[switch] $DigestOnly
)

$ErrorActionPreference = 'Stop'
$workFolder = $WorkFolder
$stateFile = Join-Path $workFolder 'last-review.txt'
$runFolder = Join-Path $workFolder ('runs\' + (Get-Date -Format 'yyyyMMdd-HHmm'))
New-Item -ItemType Directory -Force $runFolder | Out-Null
Start-Transcript -Path (Join-Path $runFolder 'transcript.txt') | Out-Null

try {
	$now = [DateTimeOffset]::Now
	$since = $now.AddDays(-1)
	if (Test-Path $stateFile) {
		$since = [DateTimeOffset]::Parse((Get-Content $stateFile -Raw).Trim(), [Globalization.CultureInfo]::InvariantCulture)
	}
	if ($since -lt $now.AddDays(-$MaxDays)) {
		$since = $now.AddDays(-$MaxDays)
	}
	Write-Information "Reviewing the logs from $since to $now." -InformationAction Continue

	$linePattern = '^(?<time>\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}\.\d{3} [+-]\d{2}:\d{2}) \[(?<level>\w{3})\] (?<source>[\w.]+): (?<message>.*?)(?: \{".*\})?$'
	$files = Get-ChildItem $LogFolder -File | Where-Object { $_.Name -like 'nlbe-bot-*.log' -or $_.Name -like 'nlbe-deploy-*.log' } |
		Where-Object { $_.LastWriteTime -ge $since.LocalDateTime } |
		Sort-Object Name

	function Hide-Secret([string] $text) {
		$text = $text -replace '[A-Za-z0-9_-]{20,}\.[A-Za-z0-9_-]{5,}\.[A-Za-z0-9_-]{20,}', '***token***'
		$text = $text -replace '(Bot |Bearer |(?i:token)["'':=]+\s*)[A-Za-z0-9._-]{20,}', '$1***'
		$text = $text -replace '(?i)(application_id=)[^&\s"]+', '$1***'
		$text = $text -replace '\b[0-9a-f]{32}\b', '***hex***'
		return $text
	}

	function Get-Key([string] $source, [string] $message) {
		$normalized = $message -replace '"[^"]*"', '"…"' -replace '\d+([.:,]\d+)*', '#'
		return "$source | $normalized"
	}

	$groups = @{}
	$current = $null
	$lineCount = 0
	foreach ($file in $files) {
		# The bot keeps today's file open for writing, so share it.
		$stream = [IO.FileStream]::new($file.FullName, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete)
		$reader = [IO.StreamReader]::new($stream)
		while ($null -ne ($line = $reader.ReadLine())) {
			$match = [regex]::Match($line, $linePattern)
			if (-not $match.Success) {
				if ($current -and $current.Detail.Count -lt 6 -and $line.Trim()) {
					$current.Detail.Add((Hide-Secret $line.Trim()))
				}
				continue
			}
			$current = $null
			$time = [DateTimeOffset]::Parse($match.Groups['time'].Value, [Globalization.CultureInfo]::InvariantCulture)
			if ($time -le $since -or $time -gt $now) { continue }
			$lineCount++
			$level = $match.Groups['level'].Value
			$source = $match.Groups['source'].Value
			$message = Hide-Secret $match.Groups['message'].Value
			$key = Get-Key $source $message
			if (-not $groups.ContainsKey($key)) {
				$groups[$key] = [pscustomobject]@{
					Level = $level; Source = $source; Sample = $message; Count = 0
					First = $time; Last = $time; Detail = [Collections.Generic.List[string]]::new()
				}
			}
			$group = $groups[$key]
			$group.Count++
			$group.Last = $time
			if ($level -in 'WRN', 'ERR', 'FTL' -and $group.Count -eq 1) { $current = $group }
		}
		$reader.Dispose()
	}

	$problems = $groups.Values | Where-Object Level -in 'WRN', 'ERR', 'FTL' |
		Sort-Object @{ Expression = { @{ FTL = 0; ERR = 1; WRN = 2 }[$_.Level] } }, @{ Expression = 'Count'; Descending = $true }
	$frequent = $groups.Values | Where-Object { $_.Level -notin 'WRN', 'ERR', 'FTL' -and $_.Sample -notmatch '(?i)heartbeat' } |
		Sort-Object Count -Descending | Select-Object -First 25

	$digest = [Text.StringBuilder]::new()
	[void]$digest.AppendLine("# NLBE-Bot log digest $($since.ToString('yyyy-MM-dd HH:mm')) to $($now.ToString('yyyy-MM-dd HH:mm'))")
	[void]$digest.AppendLine("Files: $($files.Name -join ', '). Lines in the period: $lineCount.")
	[void]$digest.AppendLine("`n## Warnings and errors (grouped, numbers replaced by #)")
	if (-not $problems) { [void]$digest.AppendLine('None.') }
	foreach ($p in $problems) {
		[void]$digest.AppendLine("- [$($p.Level)] x$($p.Count), $($p.First.ToString('MM-dd HH:mm'))..$($p.Last.ToString('MM-dd HH:mm')) $($p.Source): $($p.Sample)")
		foreach ($d in $p.Detail) { [void]$digest.AppendLine("    $d") }
	}
	[void]$digest.AppendLine("`n## Most frequent other messages")
	foreach ($f in $frequent) {
		[void]$digest.AppendLine("- [$($f.Level)] x$($f.Count) $($f.Source): $($f.Sample)")
	}
	$digestFile = Join-Path $runFolder 'digest.md'
	Set-Content -Path $digestFile -Value $digest.ToString() -Encoding utf8
	Write-Information "Digest written: $digestFile ($(@($problems).Count) warning/error groups)." -InformationAction Continue
	if ($DigestOnly) { return }

	$prompt = @"
You review the daily log digest of NLBE-Bot, a Discord bot in production. The digest is in $digestFile; read it, and read the code in this repository where needed to understand a message.

Goal: spot bugs and misbehaviour (errors, exceptions, warnings that point to a bug, loops or retries, values that look wrong, counts that are unusually high). Expected and harmless: DSharpPlus RatelimitHit/RatelimitPreemptive during bulk commands, heartbeats, members not found in the nickname check, "is not in the WotB API; using BlitzKit".
Lines from source "Deploy" come from the server updater (tools/deploy): a refused release, a failed start or a rollback always deserves an issue (what failed, which version); a "could not be checked" warning now and then is a network hiccup.

1. List the open issues: gh issue list --repo $Repo --state open --limit 100
2. For each new problem that is not covered by an open issue, create one: gh issue create --repo $Repo --label from-logs --title "<conventional, English>" --body "<what was logged (count, first/last time), the likely cause with file references, and a suggested fix>". Group related lines into one issue. At most 5 issues per run. Don't create issues for expected messages or for one-off network hiccups.
3. Never copy tokens, application IDs, masked values or anything that looks like a secret into an issue. The repository is public: replace Discord usernames, server nicknames and WoTB player names with placeholders (member1, [NLBE] Player1, ...), also in quoted log lines and bot messages. IDs of channels, roles and the server may stay.
4. End with a short summary in English: what you looked at, the issues you created (with numbers), and anything to watch that did not warrant an issue.
"@

	Push-Location $RepoFolder
	try {
		$summaryFile = Join-Path $runFolder 'summary.md'
		$allowed = @('Read', 'Grep', 'Glob')
		foreach ($shell in 'Bash', 'PowerShell') {
			$allowed += "$shell(gh issue list:*)", "$shell(gh issue view:*)", "$shell(gh issue create:*)", "$shell(gh search issues:*)"
		}
		$prompt | & $Claude -p --allowedTools @allowed |
			Set-Content -Path $summaryFile -Encoding utf8
		if ($LASTEXITCODE -ne 0) { throw "Claude exited with code $LASTEXITCODE." }
	}
	finally {
		Pop-Location
	}

	Set-Content -Path $stateFile -Value $now.ToString('o')
	Write-Information "Review finished: $summaryFile" -InformationAction Continue
}
finally {
	Stop-Transcript | Out-Null
}
