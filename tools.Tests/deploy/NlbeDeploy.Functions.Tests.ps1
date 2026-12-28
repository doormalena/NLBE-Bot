#Requires -Modules @{ ModuleName = 'Pester'; ModuleVersion = '5.0.0' }
# Tests of the logic in NlbeDeploy.Functions.ps1. Nothing here needs Windows, a service or the network.

BeforeAll {
	. (Join-Path $PSScriptRoot '../../tools/deploy/NlbeDeploy.Functions.ps1')
}

Describe 'ConvertTo-DeployVersion' {
	It 'reads <text> as <expected>' -ForEach @(
		@{ text = 'v3.8.32'; expected = '3.8.32' }
		@{ text = '3.8.32'; expected = '3.8.32' }
		@{ text = '3.8.32+Sha.ed3470a'; expected = '3.8.32' }
		@{ text = '3.9.0-beta.1'; expected = '3.9.0' }
		@{ text = 'latest'; expected = $null }
		@{ text = 'v3.8'; expected = $null }
		@{ text = ''; expected = $null }
	) {
		ConvertTo-DeployVersion $text | Should -Be $expected
	}
}

Describe 'Compare-DeployVersion' {
	It 'compares numerically, not as text' {
		Compare-DeployVersion '3.10.0' '3.9.9' | Should -Be 1
		Compare-DeployVersion '3.8.1' '3.8.1' | Should -Be 0
		Compare-DeployVersion '3.8.1' '3.8.2' | Should -Be -1
	}
}

Describe 'Select-Release' {
	BeforeAll {
		function Get-TestRelease($Tag, [bool] $Draft = $false, [bool] $Prerelease = $false) {
			[pscustomobject]@{ tag_name = $Tag; draft = $Draft; prerelease = $Prerelease }
		}
		function Get-TestState($Failed = @(), $Hold = $null) {
			[pscustomobject]@{ failedVersions = $Failed; holdUpTo = $Hold }
		}
	}

	It 'installs a newer release' {
		$choice = Select-Release -Release (Get-TestRelease 'v3.8.33') -InstalledVersion '3.8.32' -State (Get-TestState)
		$choice.Action | Should -Be 'Install'
		$choice.Version | Should -Be '3.8.33'
	}

	It 'skips the installed version' {
		(Select-Release -Release (Get-TestRelease 'v3.8.32') -InstalledVersion '3.8.32' -State (Get-TestState)).Action | Should -Be 'Skip'
	}

	It 'skips a version that failed before' {
		$choice = Select-Release -Release (Get-TestRelease 'v3.8.33') -InstalledVersion '3.8.32' -State (Get-TestState -Failed @('3.8.33'))
		$choice.Action | Should -Be 'Skip'
		$choice.Reason | Should -Match 'failed before'
	}

	It 'installs a version that failed before when it is requested' {
		$choice = Select-Release -Release (Get-TestRelease 'v3.8.33') -InstalledVersion '3.8.32' -State (Get-TestState -Failed @('3.8.33')) -Requested '3.8.33'
		$choice.Action | Should -Be 'Install'
	}

	It 'does not downgrade by itself, but does when a version is requested' {
		(Select-Release -Release (Get-TestRelease 'v3.8.30') -InstalledVersion '3.8.32' -State (Get-TestState)).Action | Should -Be 'Skip'
		(Select-Release -Release (Get-TestRelease 'v3.8.30') -InstalledVersion '3.8.32' -State (Get-TestState) -Requested '3.8.30').Action | Should -Be 'Install'
	}

	It 'skips a release up to the held version' {
		(Select-Release -Release (Get-TestRelease 'v3.8.33') -InstalledVersion '3.8.31' -State (Get-TestState -Hold '3.8.33')).Action | Should -Be 'Skip'
		(Select-Release -Release (Get-TestRelease 'v3.8.34') -InstalledVersion '3.8.31' -State (Get-TestState -Hold '3.8.33')).Action | Should -Be 'Install'
	}

	It 'skips drafts, pre-releases and tags that are no version' {
		(Select-Release -Release (Get-TestRelease 'v3.8.33' -Draft $true) -InstalledVersion '3.8.32').Action | Should -Be 'Skip'
		(Select-Release -Release (Get-TestRelease 'v3.8.33' -Prerelease $true) -InstalledVersion '3.8.32').Action | Should -Be 'Skip'
		(Select-Release -Release (Get-TestRelease 'nightly') -InstalledVersion '3.8.32').Action | Should -Be 'Skip'
	}
}

Describe 'Find-PackageAsset' {
	It 'finds the asset of the version on this repository' {
		$release = [pscustomobject]@{ assets = @(
				[pscustomobject]@{ name = 'other.zip'; browser_download_url = 'https://github.com/doormalena/NLBE-Bot/releases/download/v1.2.3/other.zip' }
				[pscustomobject]@{ name = 'NLBE-Bot-1.2.3-win-x64.zip'; browser_download_url = 'https://github.com/doormalena/NLBE-Bot/releases/download/v1.2.3/NLBE-Bot-1.2.3-win-x64.zip' }
			)
		}
		(Find-PackageAsset -Release $release -Version '1.2.3').name | Should -Be 'NLBE-Bot-1.2.3-win-x64.zip'
	}

	It 'refuses a download URL outside this repository' {
		$release = [pscustomobject]@{ assets = @([pscustomobject]@{ name = 'NLBE-Bot-1.2.3-win-x64.zip'; browser_download_url = 'https://example.com/NLBE-Bot-1.2.3-win-x64.zip' }) }
		Find-PackageAsset -Release $release -Version '1.2.3' | Should -BeNullOrEmpty
	}

	It 'returns nothing when the asset is missing' {
		Find-PackageAsset -Release ([pscustomobject]@{ assets = @() }) -Version '1.2.3' | Should -BeNullOrEmpty
	}
}

Describe 'Failed-version memory' {
	It 'starts empty when the file is missing or damaged' {
		$state = Get-DeployState -Path (Join-Path $TestDrive 'missing.json')
		$state.failedVersions | Should -BeNullOrEmpty
		Set-Content (Join-Path $TestDrive 'bad.json') '{ not json'
		(Get-DeployState -Path (Join-Path $TestDrive 'bad.json')).failedVersions | Should -BeNullOrEmpty
	}

	It 'remembers a failed version once, and forgets it' {
		$state = Get-DeployState -Path (Join-Path $TestDrive 'missing.json')
		Add-FailedVersion $state '3.8.33' | Out-Null
		Add-FailedVersion $state '3.8.33' | Out-Null
		@($state.failedVersions).Count | Should -Be 1
		Clear-FailedVersion $state '3.8.33' | Out-Null
		@($state.failedVersions).Count | Should -Be 0
	}

	It 'keeps the state in the file it is saved to' {
		$path = Join-Path $TestDrive 'state.json'
		$state = Get-DeployState -Path $path
		Add-FailedVersion $state '3.8.33' | Out-Null
		$state.holdUpTo = '3.8.40'
		Save-DeployState -State $state -Path $path
		$loaded = Get-DeployState -Path $path
		$loaded.failedVersions | Should -Contain '3.8.33'
		$loaded.holdUpTo | Should -Be '3.8.40'
		Test-Path "$path.tmp" | Should -BeFalse
	}

	It 'counts consecutive download failures per version' {
		$state = Get-DeployState -Path (Join-Path $TestDrive 'missing.json')
		Register-DownloadFailure $state '3.8.33' | Should -Be 1
		Register-DownloadFailure $state '3.8.33' | Should -Be 2
		Register-DownloadFailure $state '3.8.34' | Should -Be 1
	}
}

Describe 'Get-DeployStatus' {
	It 'has the shape of the contract for an update' {
		$time = [datetime]::new(2026, 12, 15, 19, 21, 0, [DateTimeKind]::Utc)
		$id = [guid]'6f1c2c9e-0b7a-4c55-9a43-2f0c3e1d8b11'
		$json = ConvertTo-DeployStatusJson (Get-DeployStatus -Outcome 'updated' -PreviousVersion '3.8.31' -Version '3.8.32' -TimeUtc $time -Id $id)
		$status = $json | ConvertFrom-Json
		$status.PSObject.Properties.Name | Should -Be @('id', 'outcome', 'previousVersion', 'version', 'timeUtc', 'reason', 'releaseUrl', 'scriptsFingerprint')
		$status.id | Should -Be '6f1c2c9e-0b7a-4c55-9a43-2f0c3e1d8b11'
		$status.outcome | Should -Be 'updated'
		$status.previousVersion | Should -Be '3.8.31'
		$status.version | Should -Be '3.8.32'
		$status.reason | Should -BeNullOrEmpty
		$json | Should -Match '"timeUtc": "2026-12-15T19:21:00Z"'
		$json | Should -Match '"reason": null'
		$json | Should -Match '"scriptsFingerprint": null'
		$status.releaseUrl | Should -Be 'https://github.com/doormalena/NLBE-Bot/releases/tag/v3.8.32'
	}

	It 'has the fingerprint of the scripts when it is known' {
		(Get-DeployStatus -Outcome 'updated' -PreviousVersion '3.8.31' -Version '3.8.32' -ScriptsFingerprint 'abc').scriptsFingerprint | Should -Be 'abc'
	}

	It 'gives a new id each time' {
		$a = Get-DeployStatus -Outcome 'refused' -PreviousVersion '3.8.31' -Version '3.8.32' -Reason 'attestation-failed'
		$b = Get-DeployStatus -Outcome 'refused' -PreviousVersion '3.8.31' -Version '3.8.32' -Reason 'attestation-failed'
		$a.id | Should -Not -Be $b.id
	}

	It 'accepts every reason code for a failure' -ForEach @(
		@{ reason = 'not-ready' }, @{ reason = 'attestation-failed' }, @{ reason = 'requirements-not-met' },
		@{ reason = 'download-failed' }, @{ reason = 'package-invalid' }, @{ reason = 'install-failed' }
	) {
		(Get-DeployStatus -Outcome 'rolled-back' -PreviousVersion '3.8.31' -Version '3.8.32' -Reason $reason).reason | Should -Be $reason
	}

	It 'rejects an unknown outcome or reason, and a reason for an update' {
		{ Get-DeployStatus -Outcome 'done' -PreviousVersion '1.0.0' -Version '1.0.1' } | Should -Throw
		{ Get-DeployStatus -Outcome 'refused' -PreviousVersion '1.0.0' -Version '1.0.1' -Reason 'because' } | Should -Throw
		{ Get-DeployStatus -Outcome 'refused' -PreviousVersion '1.0.0' -Version '1.0.1' } | Should -Throw
		{ Get-DeployStatus -Outcome 'updated' -PreviousVersion '1.0.0' -Version '1.0.1' -Reason 'not-ready' } | Should -Throw
	}

	It 'is written atomically, without leaving the temp file' {
		$path = Join-Path $TestDrive 'deploy-status.json'
		Write-FileAtomic -Path $path -Content 'one'
		Write-FileAtomic -Path $path -Content 'two'
		Get-Content $path -Raw | Should -Be 'two'
		Test-Path "$path.tmp" | Should -BeFalse
		[IO.File]::ReadAllBytes($path)[0] | Should -Not -Be 0xEF # No byte order mark.
	}
}

Describe 'Get-ScriptsFingerprint' {
	BeforeEach {
		# The same example as in DeployScriptsCheckTests.cs: the bot must calculate the same value.
		$script:expected = 'be34b42e7865667c36070dadddb2a885098333d72555744c89b6bd25636069c8'
		$script:scripts = Join-Path $TestDrive ([guid]::NewGuid().ToString('N'))
		New-Item -ItemType Directory $script:scripts | Out-Null
		[IO.File]::WriteAllText((Join-Path $script:scripts 'Deploy-NlbeBot.ps1'), "first`n")
		[IO.File]::WriteAllText((Join-Path $script:scripts 'NlbeDeploy.Functions.ps1'), "second`r`n")
	}

	It 'calculates the value the bot calculates for the same files' {
		Get-ScriptsFingerprint $script:scripts | Should -BeExactly $script:expected
	}

	It 'only looks at the scripts the updater runs' {
		[IO.File]::WriteAllText((Join-Path $script:scripts 'Install-NlbeDeployTask.ps1'), 'other')
		Get-ScriptsFingerprint $script:scripts | Should -BeExactly $script:expected
	}

	It 'changes when only a line ending changes' {
		[IO.File]::WriteAllText((Join-Path $script:scripts 'NlbeDeploy.Functions.ps1'), "second`n")
		$fingerprint = Get-ScriptsFingerprint $script:scripts
		$fingerprint | Should -MatchExactly '^[0-9a-f]{64}$'
		$fingerprint | Should -Not -Be $script:expected
	}

	It 'fails when a script is missing' {
		Remove-Item (Join-Path $script:scripts 'NlbeDeploy.Functions.ps1')
		{ Get-ScriptsFingerprint $script:scripts } | Should -Throw '*NlbeDeploy.Functions.ps1*'
	}
}

Describe 'Log lines' {
	It 'uses the format of the bot''s Serilog files' {
		$time = [DateTimeOffset]::new(2026, 12, 15, 20, 21, 7, 22, [TimeSpan]::FromHours(1))
		Format-DeployLogLine -Level Information -Message 'Release v3.8.32 found.' -Time $time |
			Should -Be '2026-12-15 20:21:07.022 +01:00 [INF] Deploy: Release v3.8.32 found.'
	}

	It 'maps the levels' -ForEach @(
		@{ level = 'Debug'; code = 'DBG' }, @{ level = 'Information'; code = 'INF' }, @{ level = 'Warning'; code = 'WRN' }, @{ level = 'Error'; code = 'ERR' }
	) {
		Format-DeployLogLine -Level $level -Message 'x' | Should -Match "^\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}\.\d{3} [+-]\d{2}:\d{2} \[$code\] Deploy: x$"
	}

	It 'keeps an entry on one line' {
		Format-DeployLogLine -Level Error -Message "first`r`nsecond" | Should -Match 'Deploy: first second$'
	}

	It 'is matched by the pattern of the log review' {
		$pattern = '^(?<time>\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}\.\d{3} [+-]\d{2}:\d{2}) \[(?<level>\w{3})\] (?<source>[\w.]+): (?<message>.*?)(?: \{".*\})?$'
		(Format-DeployLogLine -Level Warning -Message 'A problem.') | Should -Match $pattern
	}

	It 'names the file after the day' {
		Get-DeployLogFileName -Time ([DateTimeOffset]::new(2026, 12, 5, 1, 0, 0, [TimeSpan]::Zero)) | Should -Be 'nlbe-deploy-20261205.log'
	}

	It 'finds the logs older than 30 days, and only deploy logs' {
		$now = [DateTimeOffset]::new(2026, 12, 15, 12, 0, 0, [TimeSpan]::Zero)
		$names = 'nlbe-deploy-20261115.log', 'nlbe-deploy-20261114.log', 'nlbe-deploy-20260101.log', 'nlbe-bot-20260101.log', 'notes.txt'
		Get-ExpiredDeployLog -FileNames $names -Now $now | Should -Be @('nlbe-deploy-20261114.log', 'nlbe-deploy-20260101.log')
	}
}

Describe 'Test-ReadyLine' {
	It 'matches the ready line of the version, with or without the commit suffix' {
		Test-ReadyLine -Line '2026-12-15 20:21:07.022 +01:00 [INF] NLBE_Bot.EventHandlers.BotEventHandler: Client (v3.8.32+Sha.ed3470a) is ready to process events.' -Version '3.8.32' | Should -BeTrue
		Test-ReadyLine -Line '2026-12-15 20:21:07.022 +01:00 [INF] X: Client (v3.8.32) is ready to process events.' -Version '3.8.32' | Should -BeTrue
	}

	It 'does not match another version, even one that starts the same' {
		Test-ReadyLine -Line '2026-12-15 20:21:07.022 +01:00 [INF] X: Client (v3.8.32+Sha.abc) is ready to process events.' -Version '3.8.3' | Should -BeFalse
		Test-ReadyLine -Line '2026-12-15 20:21:07.022 +01:00 [INF] X: Client (v3.8.31+Sha.abc) is ready to process events.' -Version '3.8.32' | Should -BeFalse
	}

	It 'does not match other lines' {
		Test-ReadyLine -Line '2026-12-15 20:21:07.022 +01:00 [INF] X: Client (v3.8.32+Sha.abc) is connecting.' -Version '3.8.32' | Should -BeFalse
	}

	It 'only counts lines written after the start' {
		$line = '2026-12-15 20:21:07.022 +01:00 [INF] X: Client (v3.8.32+Sha.abc) is ready to process events.'
		Test-ReadyLine -Line $line -Version '3.8.32' -Since ([DateTimeOffset]::Parse('2026-12-15T20:21:08+01:00')) | Should -BeFalse
		Test-ReadyLine -Line $line -Version '3.8.32' -Since ([DateTimeOffset]::Parse('2026-12-15T19:21:07+01:00')) | Should -BeTrue
		# The same moment in another time zone.
		Test-ReadyLine -Line $line -Version '3.8.32' -Since ([DateTimeOffset]::Parse('2026-12-15T19:21:08+00:00')) | Should -BeFalse
	}

	It 'ignores a line without a time stamp' {
		Test-ReadyLine -Line 'Client (v3.8.32) is ready to process events.' -Version '3.8.32' | Should -BeFalse
	}
}

Describe 'Test-PackageEntry' {
	BeforeAll {
		$script:complete = @(
			'NLBE-Bot.exe', 'NLBE-Bot.dll', 'NLBE-Bot.deps.json', 'NLBE-Bot.runtimeconfig.json',
			'WorldOfTanksBlitzApi.dll', 'appsettings.json', 'appsettings.Production.json', 'runtimes/win/native/x.dll'
		)
	}

	It 'accepts a complete package' {
		Test-PackageEntry $script:complete | Should -BeNullOrEmpty
	}

	It 'accepts a package with the deployment scripts and the entries of their folders' {
		$scripts = @(Get-ChildItem (Join-Path $PSScriptRoot '../../tools/deploy') -Filter *.ps1 | ForEach-Object { "tools/deploy/$($_.Name)" })
		$scripts.Count | Should -BeGreaterOrEqual 4
		Test-PackageEntry ($script:complete + 'tools/' + 'tools/deploy/' + $scripts) | Should -BeNullOrEmpty
	}

	It 'reports each missing required file' {
		$problems = Test-PackageEntry ($script:complete | Where-Object { $_ -notin 'NLBE-Bot.dll', 'appsettings.json' })
		$problems | Should -Contain 'Missing file: NLBE-Bot.dll'
		$problems | Should -Contain 'Missing file: appsettings.json'
	}

	It 'rejects entries that escape the folder: <name>' -ForEach @(
		@{ name = '../evil.dll' }, @{ name = 'sub/../../evil.dll' }, @{ name = '/etc/evil' }, @{ name = 'C:\evil.dll' }, @{ name = '\\server\share\evil.dll' }
	) {
		Test-PackageEntry ($script:complete + $name) | Should -Match 'Unsafe entry name'
	}
}

Describe 'Get-ReplacementPlan' {
	It 'copies the package and removes stale files' {
		$plan = Get-ReplacementPlan -PackageFiles 'NLBE-Bot.dll', 'new.dll', 'sub/a.dll' -InstalledFiles 'NLBE-Bot.dll', 'stale.dll', 'sub\a.dll', 'sub\old.dll'
		$plan.Copy | Should -Be @('NLBE-Bot.dll', 'new.dll', 'sub\a.dll')
		$plan.Remove | Should -Be @('stale.dll', 'sub\old.dll')
	}

	It 'copies the deployment scripts of the package, and removes them for a version without them' {
		$scripts = 'tools\deploy\Deploy-NlbeBot.ps1', 'tools\deploy\NlbeDeploy.Functions.ps1'
		(Get-ReplacementPlan -PackageFiles (@('NLBE-Bot.dll') + $scripts) -InstalledFiles 'NLBE-Bot.dll').Copy | Should -Be (@('NLBE-Bot.dll') + $scripts)
		(Get-ReplacementPlan -PackageFiles 'NLBE-Bot.dll' -InstalledFiles (@('NLBE-Bot.dll') + $scripts)).Remove | Should -Be $scripts
	}

	It 'never touches botstate.json, deploy-status.json, blitzkit-tanks.pb, the Hall of Fame backups or the logs folder' {
		$installed = 'NLBE-Bot.dll', 'botstate.json', 'botstate.json.bak', 'botstate.json.tmp', 'deploy-status.json', 'blitzkit-tanks.pb', 'blitzkit-tanks.pb.tmp', 'hof-backups\hof-20261227-153000-000.json', 'logs\nlbe-bot-20261215.log', 'logs\sub\x.log', 'BotState.JSON'
		$plan = Get-ReplacementPlan -PackageFiles 'NLBE-Bot.dll' -InstalledFiles $installed
		$plan.Remove | Should -BeNullOrEmpty
		$plan.Copy | Should -Be @('NLBE-Bot.dll')
	}

	It 'does not copy a protected file that is in the package' {
		$plan = Get-ReplacementPlan -PackageFiles 'NLBE-Bot.dll', 'botstate.json', 'deploy-status.json', 'logs\x.log' -InstalledFiles @()
		$plan.Copy | Should -Be @('NLBE-Bot.dll')
	}

	It 'compares file names without case' {
		(Get-ReplacementPlan -PackageFiles 'Newtonsoft.Json.dll' -InstalledFiles 'newtonsoft.json.dll').Remove | Should -BeNullOrEmpty
	}

	It 'applies to a restore the same way' {
		# Restoring a backup: the backup is the "package" and the files of the failed version are removed.
		$plan = Get-ReplacementPlan -PackageFiles 'NLBE-Bot.dll', 'botstate.json', 'old.dll' -InstalledFiles 'NLBE-Bot.dll', 'botstate.json', 'new.dll', 'logs\a.log'
		$plan.Copy | Should -Be @('NLBE-Bot.dll', 'old.dll')
		$plan.Remove | Should -Be @('new.dll')
	}

	It 'recognises protected paths' -ForEach @(
		@{ path = 'botstate.json'; expected = $true }, @{ path = 'botstate.json.bak'; expected = $true }, @{ path = 'botstate.json.tmp'; expected = $true },
		@{ path = 'logs\a.log'; expected = $true }, @{ path = 'logs/a.log'; expected = $true },
		@{ path = 'deploy-status.json'; expected = $true }, @{ path = 'appsettings.json'; expected = $false }, @{ path = 'sub\logs\a.log'; expected = $false }
	) {
		Test-ProtectedPath $path | Should -Be $expected
	}
}

Describe 'Backups' {
	It 'names a backup after the version and the time' {
		Get-BackupName -Version '3.8.31' -Time ([datetime]::new(2026, 12, 15, 20, 21, 7)) | Should -Be 'NLBE-Bot-v3.8.31-20261215-202107'
	}

	It 'keeps the newest backups and never removes other folders' {
		$names = 'NLBE-Bot-v3.8.29-20261210-100000', 'NLBE-Bot-v3.8.30-20261211-100000', 'NLBE-Bot-v3.8.31-20261212-100000', 'something-else', 'NLBE-Bot-v3.8.9-20261201-100000'
		Get-ExpiredBackup -Names $names -Keep 2 | Should -Be @('NLBE-Bot-v3.8.29-20261210-100000', 'NLBE-Bot-v3.8.9-20261201-100000')
		Get-ExpiredBackup -Names $names -Keep 10 | Should -BeNullOrEmpty
	}
}

Describe 'Requirements' {
	BeforeAll {
		$script:runtimeConfig = '{ "runtimeOptions": { "tfm": "net11.0", "framework": { "name": "Microsoft.NETCore.App", "version": "11.0.0" } } }'
		$script:runtimes = @(
			'Microsoft.AspNetCore.App 8.0.5 [C:\Program Files\dotnet\shared\Microsoft.AspNetCore.App]',
			'Microsoft.NETCore.App 8.0.5 [C:\Program Files\dotnet\shared\Microsoft.NETCore.App]'
		)
	}

	It 'reads the required framework from the runtime configuration' {
		$required = @(Get-RequiredFramework $script:runtimeConfig)
		$required.Count | Should -Be 1
		$required[0].Name | Should -Be 'Microsoft.NETCore.App'
		$required[0].Version | Should -Be '11.0.0'
	}

	It 'reads the frameworks list too' {
		$config = '{ "runtimeOptions": { "frameworks": [ { "name": "A", "version": "1.0.0" }, { "name": "B", "version": "2.0.0" } ] } }'
		@(Get-RequiredFramework $config).Name | Should -Be @('A', 'B')
	}

	It 'is not met when only an older major version is installed' {
		Test-FrameworkAvailable -Required (Get-RequiredFramework $script:runtimeConfig) -RuntimeLines $script:runtimes | Should -BeFalse
	}

	It 'is met by the same major version at or above the required one' {
		$required = Get-RequiredFramework $script:runtimeConfig
		Test-FrameworkAvailable -Required $required -RuntimeLines ($script:runtimes + 'Microsoft.NETCore.App 11.0.0 [C:\dotnet]') | Should -BeTrue
		Test-FrameworkAvailable -Required $required -RuntimeLines ($script:runtimes + 'Microsoft.NETCore.App 11.0.3 [C:\dotnet]') | Should -BeTrue
		Test-FrameworkAvailable -Required $required -RuntimeLines ($script:runtimes + 'Microsoft.NETCore.App 11.0.0-preview.2.1 [C:\dotnet]') | Should -BeTrue
	}

	It 'is not met by a newer major version or another framework' {
		$required = Get-RequiredFramework $script:runtimeConfig
		Test-FrameworkAvailable -Required $required -RuntimeLines @('Microsoft.NETCore.App 12.0.0 [C:\dotnet]') | Should -BeFalse
		Test-FrameworkAvailable -Required $required -RuntimeLines @('Microsoft.WindowsDesktop.App 11.0.0 [C:\dotnet]') | Should -BeFalse
	}
}

Describe 'ConvertFrom-SnappyBlock' {
	It 'decompresses literals and copies' {
		# Built by hand: a literal of 10 bytes, then a copy with a 1-byte offset (length 4, offset 10) and a copy with a
		# 2-byte offset (length 12, offset 14): 26 bytes in all.
		$literal = [Text.Encoding]::ASCII.GetBytes('abcdefghij')
		$data = [byte[]] (@(26, ((10 - 1) -shl 2)) + $literal + @((((4 - 4) -shl 2) -bor 1), 10) + @((((12 - 1) -shl 2) -bor 2), 14, 0))
		[Text.Encoding]::ASCII.GetString((ConvertFrom-SnappyBlock $data)) | Should -Be 'abcdefghijabcdabcdefghijab'
	}

	It 'decompresses a long literal' {
		$text = 'x' * 100
		$data = [byte[]] (@(100, (60 -shl 2), 99) + [Text.Encoding]::ASCII.GetBytes($text))
		[Text.Encoding]::ASCII.GetString((ConvertFrom-SnappyBlock $data)) | Should -Be $text
	}

	It 'rejects data that points before the start or has the wrong length' {
		{ ConvertFrom-SnappyBlock ([byte[]] @(4, ((1 -shl 2) -bor 1), 5)) } | Should -Throw
		{ ConvertFrom-SnappyBlock ([byte[]] @(5, (2 -shl 2), 97, 98, 99)) } | Should -Throw
	}

	It 'refuses an unreasonable length' {
		{ ConvertFrom-SnappyBlock ([byte[]] @(0x80, 0x80, 0x80, 0x80, 0x01)) } | Should -Throw
	}
}

Describe 'Get-ServiceDescriptorWithAce' {
	BeforeAll {
		$script:sid = 'S-1-5-21-1111111111-2222222222-3333333333-1001'
		$script:original = 'D:(A;;CCLCSWRPWPDTLOCRSDRCWDWO;;;SY)(A;;CCDCLCSWRPWPDTLOCRSDRCWDWO;;;BA)(A;;CCLCSWLOCRRC;;;IU)S:(AU;FA;CCDCLCSWRPWPDTLOCRSDRCWDWO;;;WD)'
	}

	It 'adds the entry to the DACL, before the SACL, and keeps the rest' {
		$result = Get-ServiceDescriptorWithAce -Descriptor $script:original -Sid $script:sid
		$result | Should -Be "D:(A;;CCLCSWRPWPDTLOCRSDRCWDWO;;;SY)(A;;CCDCLCSWRPWPDTLOCRSDRCWDWO;;;BA)(A;;CCLCSWLOCRRC;;;IU)(A;;CCLCSWRPWPLOCRRC;;;$script:sid)S:(AU;FA;CCDCLCSWRPWPDTLOCRSDRCWDWO;;;WD)"
	}

	It 'appends the entry when there is no SACL' {
		Get-ServiceDescriptorWithAce -Descriptor 'D:(A;;CC;;;SY)' -Sid $script:sid | Should -Be "D:(A;;CC;;;SY)(A;;CCLCSWRPWPLOCRRC;;;$script:sid)"
	}

	It 'gives the same result when it runs again' {
		$once = Get-ServiceDescriptorWithAce -Descriptor $script:original -Sid $script:sid
		Get-ServiceDescriptorWithAce -Descriptor $once -Sid $script:sid | Should -Be $once
	}

	It 'replaces an earlier entry of the same account with other rights' {
		$wide = Get-ServiceDescriptorWithAce -Descriptor $script:original -Sid $script:sid -Rights 'CCDCLCSWRPWPDTLOCRSDRCWDWO'
		$result = Get-ServiceDescriptorWithAce -Descriptor $wide -Sid $script:sid
		([regex]::Matches($result, [regex]::Escape($script:sid))).Count | Should -Be 1
		$result | Should -Match "\(A;;CCLCSWRPWPLOCRRC;;;$([regex]::Escape($script:sid))\)"
	}

	It 'gives no right to delete the service, change its configuration or its security' {
		$result = Get-ServiceDescriptorWithAce -Descriptor 'D:' -Sid $script:sid
		$result | Should -Not -Match 'DC|SD|WD|WO'
	}
}
