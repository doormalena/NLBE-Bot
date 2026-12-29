#Requires -Modules @{ ModuleName = 'Pester'; ModuleVersion = '5.0.0' }
# Tests of Review-NlbeLogs.ps1. The script runs for real against log files in TestDrive; Claude and gh are stand-in
# scripts, so nothing here needs the network, gh or Claude.

[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSUseDeclaredVarsMoreThanAssignments', '', Justification = 'Read by the tests and the script under test.')]
[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSUseShouldProcessForStateChangingFunctions', '', Justification = 'Helpers of the tests.')]
param()

BeforeAll {
	$script:ReviewScript = Join-Path $PSScriptRoot '../../tools/log-review/Review-NlbeLogs.ps1'

	function Format-LogLine {
		param([string] $Level, [string] $Source, [string] $Message, [double] $MinutesAgo = 10)
		$time = [DateTimeOffset]::Now.AddMinutes(-$MinutesAgo).ToString('yyyy-MM-dd HH:mm:ss.fff zzz')
		return "$time [$Level] ${Source}: $Message"
	}

	function New-TestFolderSet {
		$root = Join-Path $TestDrive ([guid]::NewGuid().ToString('N'))
		$folders = [pscustomobject]@{ Log = Join-Path $root 'logs'; Repo = Join-Path $root 'repo'; Work = Join-Path $root 'work' }
		foreach ($folder in $folders.Log, $folders.Repo, $folders.Work) { New-Item -ItemType Directory -Force $folder | Out-Null }
		return $folders
	}

	function Write-LogFile {
		param([string] $Folder, [string] $Name, [string[]] $Lines)
		Set-Content -Path (Join-Path $Folder $Name) -Value $Lines -Encoding utf8
	}

	function Get-Digest {
		param($Folders)
		$file = Get-ChildItem (Join-Path $Folders.Work 'runs') -Recurse -Filter 'digest.md' | Select-Object -First 1
		return Get-Content $file.FullName -Raw
	}

	function New-FakeClaude {
		<# A stand-in for claude: stores its arguments and the prompt, writes a summary and exits with the given code. #>
		param($Folders, [int] $ExitCode = 0, [string] $Issues = "=== ISSUES ===`n[]")
		$path = Join-Path $Folders.Work 'fake-claude.ps1'
		Set-Content -Path (Join-Path $Folders.Work 'fake-issues.txt') -Value $Issues
		$content = @"
`$text = @(`$input) -join "`n"
Set-Content -Path '$($Folders.Work)/claude-prompt.txt' -Value `$text
Set-Content -Path '$($Folders.Work)/claude-args.txt' -Value (`$args -join '|')
'Summary of the review.'
Get-Content '$($Folders.Work)/fake-issues.txt'
exit $ExitCode
"@
		Set-Content -Path $path -Value $content
		return $path
	}

	function New-FakeGh {
		<# A stand-in for gh: stores the arguments of each call and the body of each created issue. #>
		param($Folders, [string] $FailOn = 'nothing')
		$path = Join-Path $Folders.Work 'fake-gh.ps1'
		$content = @"
Add-Content -Path '$($Folders.Work)/gh-calls.txt' -Value (`$args -join '|')
if (`$args[1] -eq '$FailOn') { exit 1 }
if (`$args[1] -eq 'create') { Get-Content `$args[-1] | Add-Content -Path '$($Folders.Work)/gh-bodies.txt' }
'[]'
exit 0
"@
		Set-Content -Path $path -Value $content
		return $path
	}

	function Invoke-Review {
		param($Folders, [hashtable] $Parameters = @{})
		$all = @{ LogFolder = $Folders.Log; RepoFolder = $Folders.Repo; WorkFolder = $Folders.Work; DigestOnly = $true }
		foreach ($key in $Parameters.Keys) { $all[$key] = $Parameters[$key] }
		& $script:ReviewScript @all 6>$null
	}
}

Describe 'Review-NlbeLogs digest' {
	It 'Writes a digest that says there are no problems for a quiet log' {
		# Arrange.
		$folders = New-TestFolderSet
		Write-LogFile $folders.Log 'nlbe-bot-20260101.log' @(Format-LogLine 'INF' 'NLBE_Bot.Bot' 'Connected')

		# Act.
		Invoke-Review $folders
		$digest = Get-Digest $folders

		# Assert.
		$digest | Should -Match '## Warnings and errors'
		$digest | Should -Match 'None\.'
		$digest | Should -Match 'Lines in the period: 1\.'
		$digest | Should -Match 'nlbe-bot-20260101\.log'
	}

	It 'Groups messages that differ only in numbers and quoted text' {
		# Arrange.
		$folders = New-TestFolderSet
		Write-LogFile $folders.Log 'nlbe-bot-20260101.log' @(
			(Format-LogLine 'ERR' 'NLBE_Bot.Services.Test' 'Failed for "member1" after 12 tries' 30)
			(Format-LogLine 'ERR' 'NLBE_Bot.Services.Test' 'Failed for "member2" after 7 tries' 20)
			(Format-LogLine 'ERR' 'NLBE_Bot.Services.Test' 'Failed for "member3" after 3.5 tries' 10))

		# Act.
		Invoke-Review $folders
		$digest = Get-Digest $folders

		# Assert.
		$digest | Should -Match '\[ERR\] x3,'
		([regex]::Matches($digest, '\[ERR\]')).Count | Should -Be 1
	}

	It 'Says how many different messages a group has and shows the others when they differ' {
		# Arrange.
		$folders = New-TestFolderSet
		Write-LogFile $folders.Log 'nlbe-deploy-20260101.log' @(
			(Format-LogLine 'DBG' 'Deploy' 'Installed version is v3.20.0; the service is Running.' 30)
			(Format-LogLine 'DBG' 'Deploy' 'Installed version is v3.25.1; the service is Running.' 20)
			(Format-LogLine 'DBG' 'Deploy' 'Installed version is v3.26.0; the service is Running.' 10))

		# Act.
		Invoke-Review $folders
		$digest = Get-Digest $folders

		# Assert.
		$digest | Should -Match '\[DBG\] x3, 3 different messages, .* Deploy: Installed version is v3\.20\.0;'
		$digest | Should -Match '(?m)^    also: Installed version is v3\.25\.1;'
		$digest | Should -Match '(?m)^    also: Installed version is v3\.26\.0;'
	}

	It 'Shows at most two other messages of a group, but counts them all' {
		# Arrange.
		$folders = New-TestFolderSet
		$lines = 1..5 | ForEach-Object { Format-LogLine 'ERR' 'NLBE_Bot.Test' "Edit of message $_ failed" }
		Write-LogFile $folders.Log 'nlbe-bot-20260101.log' ($lines + $lines[0])

		# Act.
		Invoke-Review $folders
		$digest = Get-Digest $folders

		# Assert.
		$digest | Should -Match '\[ERR\] x6, 5 different messages, '
		([regex]::Matches($digest, '(?m)^    also: ')).Count | Should -Be 2
	}

	It 'Does not mention different messages when a group repeats the same message' {
		# Arrange.
		$folders = New-TestFolderSet
		$line = Format-LogLine 'ERR' 'NLBE_Bot.Test' 'Edit of message 1 failed'
		Write-LogFile $folders.Log 'nlbe-bot-20260101.log' @($line, $line)

		# Act.
		Invoke-Review $folders
		$digest = Get-Digest $folders

		# Assert.
		$digest | Should -Match '\[ERR\] x2, \d\d-\d\d '
		$digest | Should -Not -Match 'different messages, |also: '
	}

	It 'Lists fatal errors first, then errors, then warnings, each with the most frequent first' {
		# Arrange.
		$folders = New-TestFolderSet
		Write-LogFile $folders.Log 'nlbe-bot-20260101.log' @(
			(Format-LogLine 'WRN' 'NLBE_Bot.A' 'Frequent warning')
			(Format-LogLine 'WRN' 'NLBE_Bot.A' 'Frequent warning')
			(Format-LogLine 'WRN' 'NLBE_Bot.A' 'Frequent warning')
			(Format-LogLine 'ERR' 'NLBE_Bot.B' 'Rare error')
			(Format-LogLine 'ERR' 'NLBE_Bot.C' 'Common error')
			(Format-LogLine 'ERR' 'NLBE_Bot.C' 'Common error')
			(Format-LogLine 'FTL' 'NLBE_Bot.D' 'Fatal'))

		# Act.
		Invoke-Review $folders
		$digest = Get-Digest $folders

		# Assert.
		$order = 'Fatal', 'Common error', 'Rare error', 'Frequent warning' | ForEach-Object { $digest.IndexOf($_) }
		$order | Should -Not -Contain -1
		$order | Should -Be ($order | Sort-Object)
	}

	It 'Lists warnings and errors above the other messages' {
		# Arrange.
		$folders = New-TestFolderSet
		Write-LogFile $folders.Log 'nlbe-bot-20260101.log' @(
			(Format-LogLine 'WRN' 'NLBE_Bot.A' 'A warning')
			(Format-LogLine 'ERR' 'NLBE_Bot.B' 'An error')
			(Format-LogLine 'INF' 'NLBE_Bot.C' 'Something normal')
			(Format-LogLine 'INF' 'NLBE_Bot.C' 'Something normal'))

		# Act.
		Invoke-Review $folders
		$digest = Get-Digest $folders

		# Assert.
		$digest.IndexOf('[ERR]') | Should -BeLessThan $digest.IndexOf('## Most frequent other messages')
		$digest.IndexOf('[WRN]') | Should -BeLessThan $digest.IndexOf('## Most frequent other messages')
		$digest | Should -Match '\[INF\] x2, \d\d-\d\d \d\d:\d\d\.\.\d\d-\d\d \d\d:\d\d NLBE_Bot\.C: Something normal'
	}

	It 'Leaves heartbeat messages out of the frequent messages' {
		# Arrange.
		$folders = New-TestFolderSet
		Write-LogFile $folders.Log 'nlbe-bot-20260101.log' @(
			(Format-LogLine 'DBG' 'NLBE_Bot.Bot' 'Heartbeat received')
			(Format-LogLine 'INF' 'NLBE_Bot.Bot' 'Ready'))

		# Act.
		Invoke-Review $folders
		$digest = Get-Digest $folders

		# Assert.
		$digest | Should -Not -Match 'Heartbeat'
		$digest | Should -Match 'Ready'
	}

	It 'Reads both the bot and the updater logs and ignores other files' {
		# Arrange.
		$folders = New-TestFolderSet
		Write-LogFile $folders.Log 'nlbe-bot-20260101.log' @(Format-LogLine 'INF' 'NLBE_Bot.Bot' 'Bot line')
		Write-LogFile $folders.Log 'nlbe-deploy-20260101.log' @(Format-LogLine 'ERR' 'Deploy' 'Rolled back')
		Write-LogFile $folders.Log 'other.log' @(Format-LogLine 'ERR' 'Other' 'Not mine')

		# Act.
		Invoke-Review $folders
		$digest = Get-Digest $folders

		# Assert.
		$digest | Should -Match 'Deploy: Rolled back'
		$digest | Should -Match 'Bot line'
		$digest | Should -Not -Match 'Not mine'
	}

	It 'Skips lines before the last review and lines in the future' {
		# Arrange.
		$folders = New-TestFolderSet
		Set-Content (Join-Path $folders.Work 'last-review.txt') ([DateTimeOffset]::Now.AddMinutes(-60).ToString('o'))
		Write-LogFile $folders.Log 'nlbe-bot-20260101.log' @(
			(Format-LogLine 'ERR' 'NLBE_Bot.Old' 'Old error' 120)
			(Format-LogLine 'ERR' 'NLBE_Bot.New' 'New error' 30)
			(Format-LogLine 'ERR' 'NLBE_Bot.Future' 'Future error' -120))

		# Act.
		Invoke-Review $folders
		$digest = Get-Digest $folders

		# Assert.
		$digest | Should -Match 'New error'
		$digest | Should -Not -Match 'Old error'
		$digest | Should -Not -Match 'Future error'
		$digest | Should -Match 'Lines in the period: 1\.'
	}

	It 'Looks back at most MaxDays after a long break' {
		# Arrange.
		$folders = New-TestFolderSet
		Set-Content (Join-Path $folders.Work 'last-review.txt') ([DateTimeOffset]::Now.AddDays(-30).ToString('o'))
		Write-LogFile $folders.Log 'nlbe-bot-20260101.log' @(
			(Format-LogLine 'ERR' 'NLBE_Bot.Old' 'Too old' (60 * 24 * 3))
			(Format-LogLine 'ERR' 'NLBE_Bot.Recent' 'Recent' 60))

		# Act.
		Invoke-Review $folders @{ MaxDays = 2 }
		$digest = Get-Digest $folders

		# Assert.
		$digest | Should -Match 'Recent'
		$digest | Should -Not -Match 'Too old'
	}

	It 'Skips files that were last written before the last review' {
		# Arrange.
		$folders = New-TestFolderSet
		Write-LogFile $folders.Log 'nlbe-bot-20260101.log' @(Format-LogLine 'ERR' 'NLBE_Bot.Old' 'Stale file')
		(Get-Item (Join-Path $folders.Log 'nlbe-bot-20260101.log')).LastWriteTime = (Get-Date).AddDays(-3)

		# Act.
		Invoke-Review $folders
		$digest = Get-Digest $folders

		# Assert.
		$digest | Should -Not -Match 'Stale file'
	}

	It 'Adds the continuation lines of a warning as detail, at most six, with secrets masked' {
		# Arrange.
		$folders = New-TestFolderSet
		$lines = @(Format-LogLine 'ERR' 'NLBE_Bot.Test' 'Request failed')
		$lines += '   at Some.Method() application_id=abcdef123456 &x'
		$lines += ''
		$lines += 1..8 | ForEach-Object { "   frame $_" }
		Write-LogFile $folders.Log 'nlbe-bot-20260101.log' $lines

		# Act.
		Invoke-Review $folders
		$digest = Get-Digest $folders

		# Assert.
		$digest | Should -Match '    at Some\.Method\(\) application_id=\*\*\* &x'
		$digest | Should -Not -Match 'abcdef123456'
		([regex]::Matches($digest, '(?m)^    \S')).Count | Should -Be 6
	}

	It 'Ignores continuation lines that follow an informational message' {
		# Arrange.
		$folders = New-TestFolderSet
		Write-LogFile $folders.Log 'nlbe-bot-20260101.log' @(
			(Format-LogLine 'INF' 'NLBE_Bot.Test' 'Fine')
			'   stray continuation')

		# Act.
		Invoke-Review $folders
		$digest = Get-Digest $folders

		# Assert.
		$digest | Should -Not -Match 'stray continuation'
	}

	It 'Ignores the structured properties at the end of a line' {
		# Arrange.
		$folders = New-TestFolderSet
		Write-LogFile $folders.Log 'nlbe-bot-20260101.log' @("$(Format-LogLine 'WRN' 'NLBE_Bot.Test' 'Slow call') {""Scope.MessageId"":1}")

		# Act.
		Invoke-Review $folders
		$digest = Get-Digest $folders

		# Assert.
		$digest | Should -Match 'NLBE_Bot\.Test: Slow call'
		$digest | Should -Not -Match 'Scope\.MessageId'
	}

	It 'Masks secrets in messages' -TestCases @(
		@{ Secret = 'aaaaaaaaaaaaaaaaaaaaaa.bbbbbbb.cccccccccccccccccccccc'; Expected = '\*\*\*token\*\*\*' }
		@{ Secret = 'Bot abcdefghijklmnopqrstuvwxyz'; Expected = 'Bot \*\*\*' }
		@{ Secret = 'Bearer abcdefghijklmnopqrstuvwxyz'; Expected = 'Bearer \*\*\*' }
		@{ Secret = 'application_id=abc123&x=1'; Expected = 'application_id=\*\*\*&x=1' }
		@{ Secret = '0123456789abcdef0123456789abcdef'; Expected = '\*\*\*hex\*\*\*' }
	) {
		# Arrange.
		$folders = New-TestFolderSet
		Write-LogFile $folders.Log 'nlbe-bot-20260101.log' @(Format-LogLine 'ERR' 'NLBE_Bot.Test' "Failed with $Secret")

		# Act.
		Invoke-Review $folders
		$digest = Get-Digest $folders

		# Assert.
		$digest | Should -Match $Expected
		$digest | Should -Not -Match ([regex]::Escape($Secret))
	}

	It 'Can read a log file the bot still has open for writing' {
		# Arrange.
		$folders = New-TestFolderSet
		$path = Join-Path $folders.Log 'nlbe-bot-20260101.log'
		$stream = [IO.FileStream]::new($path, [IO.FileMode]::Create, [IO.FileAccess]::Write, [IO.FileShare]::ReadWrite)
		$bytes = [Text.Encoding]::UTF8.GetBytes((Format-LogLine 'ERR' 'NLBE_Bot.Test' 'Open file') + "`n")
		$stream.Write($bytes, 0, $bytes.Length)
		$stream.Flush()

		# Act.
		try { Invoke-Review $folders } finally { $stream.Dispose() }
		$digest = Get-Digest $folders

		# Assert.
		$digest | Should -Match 'Open file'
	}

	It 'Does not run Claude or update the last review time with DigestOnly' {
		# Arrange.
		$folders = New-TestFolderSet
		Write-LogFile $folders.Log 'nlbe-bot-20260101.log' @(Format-LogLine 'INF' 'NLBE_Bot.Bot' 'Connected')
		$claude = New-FakeClaude $folders

		# Act.
		Invoke-Review $folders @{ Claude = $claude }

		# Assert.
		Test-Path (Join-Path $folders.Work 'claude-prompt.txt') | Should -BeFalse
		Test-Path (Join-Path $folders.Work 'last-review.txt') | Should -BeFalse
	}
}

Describe 'Review-NlbeLogs Claude run' {
	BeforeEach {
		$folders = New-TestFolderSet
		Write-LogFile $folders.Log 'nlbe-bot-20260101.log' @(Format-LogLine 'ERR' 'NLBE_Bot.Test' 'Broken')
		$stateFile = Join-Path $folders.Work 'last-review.txt'
		$callsFile = Join-Path $folders.Work 'gh-calls.txt'
	}

	It 'Gives Claude the prompt and only tools that read files, then saves the summary and the time' {
		# Arrange.
		$claude = New-FakeClaude $folders
		$gh = New-FakeGh $folders

		# Act.
		Invoke-Review $folders @{ Claude = $claude; Gh = $gh; DigestOnly = $false; Repo = 'owner/repo' }

		# Assert.
		$prompt = Get-Content (Join-Path $folders.Work 'claude-prompt.txt') -Raw
		$prompt | Should -Match 'digest\.md'
		$prompt | Should -Match 'open-issues\.json'
		$run = (Get-ChildItem (Join-Path $folders.Work 'runs') -Directory).Name
		$arguments = (Get-Content (Join-Path $folders.Work 'claude-args.txt') -Raw).Trim()
		$arguments | Should -BeLike "-p|--restricted|--strict-mcp-config|--tools|Read,Grep,Glob|--add-dir|*$run"
		Get-ChildItem (Join-Path $folders.Work 'runs') -Recurse -Filter 'summary.md' | Get-Content -Raw | Should -Match 'Summary of the review'
		@(Get-Content $callsFile) | Should -Be @('issue|list|--repo|owner/repo|--state|open|--limit|100|--json|number,title,body')
		$state = (Get-Content $stateFile -Raw).Trim()
		[DateTimeOffset]::Parse($state, [Globalization.CultureInfo]::InvariantCulture) | Should -BeGreaterThan ([DateTimeOffset]::Now.AddMinutes(-5))
	}

	It 'Creates the proposed issues with secrets masked, at most five' {
		# Arrange.
		$proposed = 1..7 | ForEach-Object { @{ title = "fix: problem $_"; body = "Logged application_id=abc12$_" } }
		$claude = New-FakeClaude $folders -Issues ("=== ISSUES ===`n" + ($proposed | ConvertTo-Json))
		$gh = New-FakeGh $folders

		# Act.
		Invoke-Review $folders @{ Claude = $claude; Gh = $gh; DigestOnly = $false; Repo = 'owner/repo' }

		# Assert.
		$created = @(Get-Content $callsFile | Where-Object { $_ -like 'issue|create|*' })
		$created.Count | Should -Be 5
		$created[0] | Should -BeLike 'issue|create|--repo|owner/repo|--label|from-logs|--title=fix: problem 1|--body-file|*'
		$bodies = Get-Content (Join-Path $folders.Work 'gh-bodies.txt') -Raw
		$bodies | Should -Match 'application_id=\*\*\*'
		$bodies | Should -Not -Match 'abc12'
	}

	It 'Keeps special characters in the open issues, the summary and the created issues, whatever the console encoding' {
		# Arrange: only the output of a real program is decoded with the console encoding, so the stand-ins start one.
		$special = '10× café …'
		$pwsh = (Get-Process -Id $PID).Path
		$emitter = Join-Path $folders.Work 'write-utf8.ps1'
		Set-Content -Path $emitter -Value @'
param([string] $Path)
$bytes = [IO.File]::ReadAllBytes($Path)
$output = [Console]::OpenStandardOutput()
$output.Write($bytes, 0, $bytes.Length)
$output.Flush()
'@
		$answerFile = Join-Path $folders.Work 'answer.txt'
		Set-Content -Path $answerFile -Encoding utf8 -Value "Seen $special`n=== ISSUES ===`n[{""title"":""fix: $special"",""body"":""Logged $special""}]"
		$claude = Join-Path $folders.Work 'utf8-claude.ps1'
		Set-Content -Path $claude -Value "& '$pwsh' -NoProfile -File '$emitter' '$answerFile'"
		$listFile = Join-Path $folders.Work 'list.txt'
		Set-Content -Path $listFile -Encoding utf8 -Value "[{""title"":""$special""}]"
		$gh = Join-Path $folders.Work 'utf8-gh.ps1'
		Set-Content -Path $gh -Value @"
Add-Content -Path '$callsFile' -Value (`$args -join '|')
if (`$args[1] -eq 'list') { & '$pwsh' -NoProfile -File '$emitter' '$listFile' }
"@
		$original = [Console]::OutputEncoding

		# Act.
		try {
			[Console]::OutputEncoding = [Text.Encoding]::Latin1
			Invoke-Review $folders @{ Claude = $claude; Gh = $gh; DigestOnly = $false }
			$encodingAfter = [Console]::OutputEncoding.WebName
		}
		finally {
			[Console]::OutputEncoding = $original
		}

		# Assert.
		$run = (Get-ChildItem (Join-Path $folders.Work 'runs') -Directory).FullName
		foreach ($file in 'open-issues.json', 'summary.md', 'issue-body.md') {
			(Get-Content (Join-Path $run $file) -Raw).Contains($special) | Should -BeTrue -Because "$file must keep the characters"
		}
		(Get-Content $callsFile -Raw).Contains("--title=fix: $special") | Should -BeTrue
		$encodingAfter | Should -Be 'iso-8859-1'
	}

	It 'Fails and keeps the last review time when <Case>' -TestCases @(
		@{ Case = 'Claude fails'; ExitCode = 3; Issues = "=== ISSUES ===`n[]"; FailOn = 'nothing'; Message = '*Claude exited with code 3*' }
		@{ Case = 'the answer has no list of issues'; ExitCode = 0; Issues = 'Nothing.'; FailOn = 'nothing'; Message = '*no list of issues*' }
		@{ Case = 'the open issues cannot be listed'; ExitCode = 0; Issues = "=== ISSUES ===`n[]"; FailOn = 'list'; Message = '*Listing the open issues failed*' }
	) {
		# Arrange.
		$claude = New-FakeClaude $folders -ExitCode $ExitCode -Issues $Issues
		$gh = New-FakeGh $folders -FailOn $FailOn

		# Act.
		$act = { Invoke-Review $folders @{ Claude = $claude; Gh = $gh; DigestOnly = $false } }

		# Assert.
		$act | Should -Throw $Message
		Test-Path $stateFile | Should -BeFalse
	}

	It 'Fails but keeps the review as done when an issue cannot be created' {
		# Arrange.
		$claude = New-FakeClaude $folders -Issues "=== ISSUES ===`n[{""title"":""fix: a"",""body"":""b""}]"
		$gh = New-FakeGh $folders -FailOn 'create'

		# Act.
		$act = { Invoke-Review $folders @{ Claude = $claude; Gh = $gh; DigestOnly = $false } }

		# Assert.
		$act | Should -Throw '*Creating the issue*'
		Test-Path $stateFile | Should -BeTrue
	}
}
