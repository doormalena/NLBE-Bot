#Requires -Modules @{ ModuleName = 'Pester'; ModuleVersion = '5.0.0' }
# Tests of the orchestration in Deploy-NlbeBot.ps1. The machine is mocked: the service, the clock, GitHub (REST and
# downloads), gh and dotnet. The files are real, in TestDrive. Nothing here needs Windows or the network.

[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSReviewUnusedParameter', '', Justification = 'Stand-ins and mocks.')]
[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSUseDeclaredVarsMoreThanAssignments', '', Justification = 'The script under test reads these variables.')]
[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSUseShouldProcessForStateChangingFunctions', '', Justification = 'Stand-ins and helpers of the tests.')]
[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSAvoidUsingPlainTextForPassword', '', Justification = 'Stand-in for Register-ScheduledTask.')]
[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSAvoidUsingUsernameAndPasswordParams', '', Justification = 'Stand-in for Register-ScheduledTask.')]
[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSAvoidOverwritingBuiltInCmdlets', '', Justification = 'Stand-in for Get-Service, which does not exist on every platform.')]
param()

BeforeAll {
	Add-Type -AssemblyName System.IO.Compression
	$script:DeployScript = Join-Path $PSScriptRoot '../../tools/deploy/Deploy-NlbeBot.ps1'
	$script:DownloadBase = 'https://github.com/doormalena/NLBE-Bot/releases/download'
	$script:RequiredFiles = 'NLBE-Bot.exe', 'NLBE-Bot.deps.json', 'WorldOfTanksBlitzApi.dll', 'appsettings.json'
	$script:RuntimeConfig = '{"runtimeOptions":{"framework":{"name":"Microsoft.NETCore.App","version":"10.0.0"}}}'

	function Write-TestFile {
		param([string] $Path, [string] $Content = 'x')
		New-Item -ItemType Directory -Force (Split-Path $Path -Parent) | Out-Null
		[IO.File]::WriteAllText($Path, $Content)
	}

	function Initialize-Package {
		<# Writes a release package for a version and returns the path of the zip. #>
		param([string] $Folder, [string] $Version, [string[]] $Omit = @(), [hashtable] $Extra = @{}, [string] $PackageVersion = $Version)
		$entries = [ordered]@{ 'NLBE-Bot.dll' = $PackageVersion; 'NLBE-Bot.runtimeconfig.json' = $script:RuntimeConfig; 'new.dll' = 'new'; 'sub/new.txt' = 'new' }
		foreach ($name in $script:RequiredFiles) { $entries[$name] = "new $name" }
		foreach ($name in $Extra.Keys) { $entries[$name] = $Extra[$name] }
		New-Item -ItemType Directory -Force $Folder | Out-Null
		$zipPath = Join-Path $Folder "NLBE-Bot-$Version-win-x64.zip"
		Remove-Item -LiteralPath $zipPath -ErrorAction SilentlyContinue
		$zip = [IO.Compression.ZipFile]::Open($zipPath, 'Create')
		try {
			foreach ($name in $entries.Keys | Where-Object { $_ -notin $Omit }) {
				$writer = [IO.StreamWriter]::new($zip.CreateEntry($name).Open())
				$writer.Write($entries[$name])
				$writer.Dispose()
			}
		}
		finally {
			$zip.Dispose()
		}
		return $zipPath
	}

	function Initialize-Fixture {
		<# A program folder with v1.0.0 installed, and empty backup and state folders next to it. #>
		$root = Join-Path $TestDrive ([guid]::NewGuid().ToString('N'))
		$fixture = @{ Root = $root; Install = Join-Path $root 'install'; Backup = Join-Path $root 'backup'; State = Join-Path $root 'state' }
		Write-TestFile (Join-Path $fixture.Install 'NLBE-Bot.dll') '1.0.0'
		foreach ($name in 'NLBE-Bot.exe', 'NLBE-Bot.deps.json', 'NLBE-Bot.runtimeconfig.json', 'WorldOfTanksBlitzApi.dll', 'appsettings.json') {
			Write-TestFile (Join-Path $fixture.Install $name) "old $name"
		}
		Write-TestFile (Join-Path $fixture.Install 'old.dll') 'old'
		Write-TestFile (Join-Path $fixture.Install 'oldsub/gone.txt') 'old'
		Write-TestFile (Join-Path $fixture.Install 'botstate.json') 'bot state'
		Write-TestFile (Join-Path $fixture.Install 'logs/nlbe-bot-20260101.log') '2026-01-01 10:00:00.000 +01:00 [INF] Client (v1.0.0) is ready to process events'
		return $fixture
	}

	function Initialize-Release {
		<# Makes GitHub list a release (and its package) for the version, as the latest one unless -NotLatest. #>
		param([string] $Version, [switch] $NotLatest, [switch] $NoAsset, [string] $PackageVersion = $Version, [string[]] $Omit = @(), [hashtable] $Extra = @{})
		$zip = Initialize-Package -Folder (Join-Path $script:Fx.Root "release-$Version") -Version $Version -PackageVersion $PackageVersion -Omit $Omit -Extra $Extra
		$name = "NLBE-Bot-$Version-win-x64.zip"
		$asset = [pscustomobject]@{
			name = $name; browser_download_url = "$script:DownloadBase/v$Version/$name"; size = (Get-Item $zip).Length
			digest = 'sha256:' + (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant()
		}
		$release = [pscustomobject]@{ tag_name = "v$Version"; draft = $false; prerelease = $false; assets = @(if (-not $NoAsset) { $asset }) }
		$script:Releases["v$Version"] = $release
		$script:Zips["v$Version"] = $zip
		if (-not $NotLatest) { $script:LatestTag = "v$Version" }
	}

	function Get-DeployLogText {
		$folder = Join-Path $script:Fx.Install 'logs'
		if (-not (Test-Path $folder)) { return '' }
		return ((Get-ChildItem $folder -Filter 'nlbe-deploy-*.log' | ForEach-Object { Get-Content -LiteralPath $_.FullName -Raw }) -join "`n")
	}

	function Get-DeployStatusFile {
		$path = Join-Path $script:Fx.Install 'deploy-status.json'
		if (Test-Path $path) { return Get-Content -LiteralPath $path -Raw | ConvertFrom-Json }
	}

	function Get-SavedState {
		return Get-Content -LiteralPath (Join-Path $script:Fx.State 'state.json') -Raw | ConvertFrom-Json
	}

	function New-HttpFailure {
		<# What Invoke-RestMethod throws for an HTTP error. #>
		param([int] $Status, [hashtable] $Headers = @{})
		$response = [Net.Http.HttpResponseMessage]::new([Net.HttpStatusCode] $Status)
		foreach ($name in $Headers.Keys) { $response.Headers.Add($name, [string] $Headers[$name]) }
		return [Microsoft.PowerShell.Commands.HttpResponseException]::new("Response status code does not indicate success: $Status.", $response)
	}
}

Describe 'Invoke-DeployMain' {
	BeforeEach {
		$script:Fx = Initialize-Fixture
		$script:Clock = [DateTimeOffset]::Now
		$script:Releases = @{}
		$script:Zips = @{}
		$script:LatestTag = $null
		$script:LatestError = $null
		$script:AttestationError = $null
		$script:Attestations = [pscustomobject]@{ attestations = @([pscustomobject]@{ bundle = [pscustomobject]@{ mediaType = 'bundle' } }) }
		$script:BundleContent = $null
		$script:DownloadFails = $false
		$script:Broken = @()
		$script:StopHangs = $false
		$script:ProcessLingers = 0
		$script:ProcessHangs = $false
		$script:FilesChangedWhileRunning = $false
		$script:StartThrowsTimes = 0
		$script:GhExit = 0
		$script:GhArguments = $null
		$script:DotnetExit = 0
		$script:Runtimes = @('Microsoft.NETCore.App 10.0.2 [/usr/share/dotnet/shared/Microsoft.NETCore.App]')
		$script:Service = [pscustomobject]@{ Status = 'Running'; Calls = [Collections.Generic.List[string]]::new() }
		$script:Service | Add-Member -MemberType ScriptMethod -Name Stop -Value {
			$this.Calls.Add('stop')
			$this.Status = 'Stopped'
		}
		$script:Service | Add-Member -MemberType ScriptMethod -Name WaitForStatus -Value {
			param($Status, $Timeout)
			if ($script:StopHangs -and $Status -eq 'Stopped') { throw [TimeoutException]::new('The service did not stop.') }
		}
		$script:Service | Add-Member -MemberType ScriptMethod -Name Start -Value {
			$this.Calls.Add('start')
			if ($script:StartThrowsTimes -gt 0) { $script:StartThrowsTimes--; throw 'The service cannot be started.' }
			$this.Status = 'Running'
			# The bot that was installed logs its ready line, unless it is a broken version.
			$version = (Get-Content -LiteralPath (Join-Path $script:Fx.Install 'NLBE-Bot.dll') -Raw).Trim()
			if ($version -notin $script:Broken) {
				$file = Join-Path (Join-Path $script:Fx.Install 'logs') 'nlbe-bot-20261215.log'
				$line = Format-DeployLogLine -Level Information -Message "Client (v$version+Sha.abc123) is ready to process events" -Time $script:Clock.AddSeconds(1)
				[IO.File]::AppendAllText($file, $line + "`n")
				(Get-Item $file).LastWriteTime = $script:Clock.LocalDateTime
			}
		}

		$params = @{ InstallFolder = $script:Fx.Install; BackupFolder = $script:Fx.Backup; StateFolder = $script:Fx.State; ServiceName = 'TestService' }
		. $script:DeployScript @params

		Mock Write-Information {}
		Mock Get-ServiceObject { $script:Service }
		Mock Get-ServiceProcessId { 4242 }
		Mock Test-ProcessRunning {
			# The process of the stopped service runs on for a few checks (or for ever); no program file may change meanwhile.
			$running = $script:ProcessHangs -or $script:ProcessLingers -gt 0
			if ($script:ProcessLingers -gt 0) { $script:ProcessLingers-- }
			if ($running -and (Get-Content -LiteralPath (Join-Path $script:Fx.Install 'NLBE-Bot.dll') -Raw) -ne '1.0.0') { $script:FilesChangedWhileRunning = $true }
			$running
		}
		Mock Get-CurrentTime { $script:Clock }
		Mock Start-Sleep { $script:Clock = $script:Clock.AddSeconds($Seconds) }
		Mock Get-FileProductVersion { (Get-Content -LiteralPath $Path -Raw).Trim() }
		Mock Invoke-RestMethod {
			if ($Uri -like '*/attestations/*') {
				if ($script:AttestationError) { throw $script:AttestationError }
				return $script:Attestations
			}
			if ($Uri -like '*/releases/latest') {
				if ($script:LatestError) { throw $script:LatestError }
				return $script:Releases[$script:LatestTag]
			}
			if ($Uri -match '/releases/tags/(?<tag>v[\d.]+)$') { return $script:Releases[$Matches['tag']] }
			throw "Unexpected request: $Uri"
		}
		Mock Invoke-WebRequest {
			if (-not $OutFile) { return [pscustomobject]@{ Content = $script:BundleContent } }
			if ($script:DownloadFails) { throw 'The network is down.' }
			$null = "$Uri" -match '/download/(?<tag>v[\d.]+)/'
			Copy-Item -LiteralPath $script:Zips[$Matches['tag']] -Destination $OutFile
		}
		Mock Invoke-Gh {
			$script:GhArguments = $Arguments
			[pscustomobject]@{ Output = @('Loaded digest', 'Loaded 1 attestation'); ExitCode = $script:GhExit }
		}
		Mock Invoke-Dotnet { [pscustomobject]@{ Output = $script:Runtimes; ExitCode = $script:DotnetExit } }

		Initialize-Release '1.0.5'
	}

	AfterEach {
		foreach ($name in 'GH_TOKEN', 'GH_CONFIG_DIR', 'GH_PROMPT_DISABLED', 'GH_NO_UPDATE_NOTIFIER') { Remove-Item "Env:$name" -ErrorAction SilentlyContinue }
	}

	Context 'a successful update' {
		It 'installs the latest release, keeps the runtime files and reports the update' {
			# Act.
			$exit = Invoke-DeployMain

			# Assert.
			$exit | Should -Be 0
			(Get-Content -LiteralPath (Join-Path $script:Fx.Install 'NLBE-Bot.dll') -Raw) | Should -Be '1.0.5'
			Test-Path (Join-Path $script:Fx.Install 'new.dll') | Should -BeTrue
			Test-Path (Join-Path $script:Fx.Install 'sub/new.txt') | Should -BeTrue
			Test-Path (Join-Path $script:Fx.Install 'old.dll') | Should -BeFalse
			Test-Path (Join-Path $script:Fx.Install 'oldsub') | Should -BeFalse
			(Get-Content -LiteralPath (Join-Path $script:Fx.Install 'botstate.json') -Raw) | Should -Be 'bot state'
			Test-Path (Join-Path $script:Fx.Install 'logs/nlbe-bot-20260101.log') | Should -BeTrue
			$script:Service.Calls | Should -Be @('stop', 'start')
			$status = Get-DeployStatusFile
			$status.outcome | Should -Be 'updated'
			$status.previousVersion | Should -Be '1.0.0'
			$status.version | Should -Be '1.0.5'
			$status.reason | Should -BeNullOrEmpty
			(Get-SavedState).failedVersions | Should -BeNullOrEmpty
			Get-DeployLogText | Should -Match 'Deployment of v1.0.5 finished'
			Test-Path (Join-Path $script:Fx.State 'work') | Should -BeFalse
		}

		It 'waits until the process of the stopped service has exited before it replaces the files' {
			# Arrange.
			$script:ProcessLingers = 3

			# Act.
			$exit = Invoke-DeployMain

			# Assert.
			$exit | Should -Be 0
			Should -Invoke Test-ProcessRunning -Times 4 -Exactly -ParameterFilter { $Id -eq 4242 }
			$script:FilesChangedWhileRunning | Should -BeFalse
			(Get-Content -LiteralPath (Join-Path $script:Fx.Install 'NLBE-Bot.dll') -Raw) | Should -Be '1.0.5'
		}

		It 'verifies the attestation of the package with gh, without credentials' {
			# Arrange.
			$env:GH_TOKEN = 'secret-token'

			# Act.
			$exit = Invoke-DeployMain

			# Assert.
			$exit | Should -Be 0
			Should -Invoke Invoke-Gh -Times 1 -Exactly
			$script:GhArguments[0..1] | Should -Be @('attestation', 'verify')
			$script:GhArguments | Should -Contain '--deny-self-hosted-runners'
			$script:GhArguments | Should -Contain 'doormalena/NLBE-Bot/.github/workflows/release.yml'
			$env:GH_TOKEN | Should -BeNullOrEmpty
		}

		It 'backs up the program folder without the logs and keeps the newest backups' {
			# Arrange.
			$KeepBackups = 1
			New-Item -ItemType Directory -Force (Join-Path $script:Fx.Backup 'NLBE-Bot-v0.9.0-20200101-000000'), (Join-Path $script:Fx.Backup 'not-a-backup') | Out-Null

			# Act.
			$exit = Invoke-DeployMain

			# Assert.
			$exit | Should -Be 0
			$names = Get-ChildItem $script:Fx.Backup -Directory | ForEach-Object Name
			$names | Should -Contain 'not-a-backup'
			$names | Should -Not -Contain 'NLBE-Bot-v0.9.0-20200101-000000'
			$backup = Get-ChildItem $script:Fx.Backup -Directory | Where-Object Name -like 'NLBE-Bot-v1.0.0-*'
			(Get-Content -LiteralPath (Join-Path $backup.FullName 'NLBE-Bot.dll') -Raw) | Should -Be '1.0.0'
			Test-Path (Join-Path $backup.FullName 'oldsub/gone.txt') | Should -BeTrue
			Test-Path (Join-Path $backup.FullName 'botstate.json') | Should -BeTrue
			Test-Path (Join-Path $backup.FullName 'logs') | Should -BeFalse
		}

		It 'removes deploy logs older than 30 days and keeps the rest' {
			# Arrange.
			Write-TestFile (Join-Path $script:Fx.Install 'logs/nlbe-deploy-20200101.log') 'old'
			Write-TestFile (Join-Path $script:Fx.Install 'logs/nlbe-bot-20200101.log') 'bot log'

			# Act.
			Invoke-DeployMain | Should -Be 0

			# Assert.
			Test-Path (Join-Path $script:Fx.Install 'logs/nlbe-deploy-20200101.log') | Should -BeFalse
			Test-Path (Join-Path $script:Fx.Install 'logs/nlbe-bot-20200101.log') | Should -BeTrue
		}

		It 'does nothing when the latest release is already installed' {
			# Arrange.
			Initialize-Release '1.0.0'

			# Act.
			$exit = Invoke-DeployMain

			# Assert.
			$exit | Should -Be 0
			$script:Service.Calls | Should -BeNullOrEmpty
			Get-DeployStatusFile | Should -BeNullOrEmpty
			Get-DeployLogText | Should -Match 'already installed'
		}

		It 'does not update while the service is stopped' {
			# Arrange.
			$script:Service.Status = 'Stopped'

			# Act.
			$exit = Invoke-DeployMain

			# Assert.
			$exit | Should -Be 0
			$script:Service.Calls | Should -BeNullOrEmpty
			Get-DeployLogText | Should -Match 'it is not updated while it is stopped'
		}

		It 'only describes what it would do with -WhatIf' {
			# Arrange.
			$WhatIfPreference = $true
			$script:DryRun = $true

			# Act.
			$exit = Invoke-DeployMain

			# Assert.
			$exit | Should -Be 0
			$script:Service.Calls | Should -BeNullOrEmpty
			(Get-Content -LiteralPath (Join-Path $script:Fx.Install 'NLBE-Bot.dll') -Raw) | Should -Be '1.0.0'
			Test-Path (Join-Path $script:Fx.Install 'logs/nlbe-deploy-*.log') | Should -BeFalse
			Test-Path $script:Fx.State | Should -BeFalse
			Should -Invoke Write-Information -ParameterFilter { $MessageData -like '`[what if`]*Would deploy v1.0.5*' }
		}
	}

	Context 'a manual deployment with -Version' {
		It 'rolls back to an older release and holds the automatic updates until a newer one appears' {
			# Arrange.
			Initialize-Release '1.0.3' -NotLatest
			$Version = 'v1.0.3'

			# Act.
			$exit = Invoke-DeployMain

			# Assert.
			$exit | Should -Be 0
			(Get-Content -LiteralPath (Join-Path $script:Fx.Install 'NLBE-Bot.dll') -Raw) | Should -Be '1.0.3'
			(Get-SavedState).holdUpTo | Should -Be '1.0.5'
			(Get-DeployStatusFile).version | Should -Be '1.0.3'
		}

		It 'installs without attestation only with -AllowUnattested' {
			# Arrange.
			$Version = '1.0.5'
			$AllowUnattested = $true

			# Act.
			$exit = Invoke-DeployMain

			# Assert.
			$exit | Should -Be 0
			Should -Invoke Invoke-Gh -Times 0 -Exactly
			Get-DeployLogText | Should -Match 'The attestation is not verified: -AllowUnattested was given'
		}

		It 'still verifies the attestation when -AllowUnattested is given without -Version' {
			# Arrange.
			$AllowUnattested = $true
			$script:GhExit = 1

			# Act.
			$exit = Invoke-DeployMain

			# Assert.
			$exit | Should -Be 3
			Should -Invoke Invoke-Gh -Times 1 -Exactly
		}

		It 'refuses a text that is no version' {
			# Arrange.
			$Version = 'latest'

			# Act.
			$exit = Invoke-DeployMain

			# Assert.
			$exit | Should -Be 1
			Get-DeployLogText | Should -Match "'latest' is not a version"
		}

		It 'keeps the hold off when the latest release cannot be checked afterwards' {
			# Arrange.
			$Version = '1.0.5'
			$script:LatestError = [Net.Http.HttpRequestException]::new('offline')

			# Act.
			$exit = Invoke-DeployMain

			# Assert.
			$exit | Should -Be 0
			(Get-SavedState).holdUpTo | Should -BeNullOrEmpty
			Get-DeployLogText | Should -Match 'The latest release could not be checked'
		}
	}

	Context 'a refused release' {
		It 'refuses a release without a package' {
			# Arrange.
			Initialize-Release '1.0.5' -NoAsset

			# Act.
			$exit = Invoke-DeployMain

			# Assert.
			$exit | Should -Be 3
			(Get-DeployStatusFile).outcome | Should -Be 'refused'
			(Get-DeployStatusFile).reason | Should -Be 'package-invalid'
			(Get-SavedState).failedVersions | Should -Contain '1.0.5'
			$script:Service.Calls | Should -BeNullOrEmpty
		}

		It 'remembers a refused version and does not try it again' {
			# Arrange.
			$script:GhExit = 1
			Invoke-DeployMain | Should -Be 3

			# Act.
			$exit = Invoke-DeployMain

			# Assert.
			$exit | Should -Be 0
			Should -Invoke Invoke-Gh -Times 1 -Exactly
			Get-DeployLogText | Should -Match 'failed before'
		}

		It 'refuses a package whose attestation does not verify' {
			# Arrange.
			$script:GhExit = 1

			# Act.
			$exit = Invoke-DeployMain

			# Assert.
			$exit | Should -Be 3
			(Get-DeployStatusFile).reason | Should -Be 'attestation-failed'
			(Get-Content -LiteralPath (Join-Path $script:Fx.Install 'NLBE-Bot.dll') -Raw) | Should -Be '1.0.0'
			$script:Service.Calls | Should -BeNullOrEmpty
		}

		It 'refuses a package GitHub has no attestation for' {
			# Arrange.
			$script:AttestationError = New-HttpFailure 404

			# Act.
			$exit = Invoke-DeployMain

			# Assert.
			$exit | Should -Be 3
			(Get-DeployStatusFile).reason | Should -Be 'attestation-failed'
		}

		It 'refuses a package when GitHub lists no bundle' {
			# Arrange.
			$script:Attestations = [pscustomobject]@{ attestations = @() }

			# Act.
			$exit = Invoke-DeployMain

			# Assert.
			$exit | Should -Be 3
			(Get-DeployStatusFile).reason | Should -Be 'attestation-failed'
		}

		It 'reads a bundle that is only available as a download' {
			# Arrange.
			$text = '{"a":1}'
			$script:BundleContent = [byte[]](@($text.Length, (($text.Length - 1) -shl 2)) + [Text.Encoding]::UTF8.GetBytes($text))
			$script:Attestations = [pscustomobject]@{ attestations = @([pscustomobject]@{ bundle_url = 'https://example.test/bundle' }) }

			# Act.
			$exit = Invoke-DeployMain

			# Assert.
			$exit | Should -Be 0
			Should -Invoke Invoke-Gh -Times 1 -Exactly
		}

		It 'does not download a bundle from a URL that is not https' {
			# Arrange.
			$script:Attestations = [pscustomobject]@{ attestations = @([pscustomobject]@{ bundle_url = 'http://example.test/bundle' }) }

			# Act.
			$exit = Invoke-DeployMain

			# Assert.
			$exit | Should -Be 3
			Should -Invoke Invoke-Gh -Times 0 -Exactly
		}

		It 'retries later when the bundle cannot be downloaded' {
			# Arrange.
			$script:BundleContent = [byte[]](1, 2, 3)
			$script:Attestations = [pscustomobject]@{ attestations = @([pscustomobject]@{ bundle_url = 'https://example.test/bundle' }) }

			# Act.
			$exit = Invoke-DeployMain

			# Assert.
			$exit | Should -Be 2
			Get-DeployLogText | Should -Match 'The attestation bundle could not be fetched'
		}

		It 'retries later when the attestation cannot be fetched' {
			# Arrange.
			$script:AttestationError = New-HttpFailure 500

			# Act.
			$exit = Invoke-DeployMain

			# Assert.
			$exit | Should -Be 2
			Get-DeployStatusFile | Should -BeNullOrEmpty
			(Get-SavedState).downloadFailures.count | Should -Be 1
		}

		It 'refuses a package that misses a required file' {
			# Arrange.
			Initialize-Release '1.0.5' -Omit 'appsettings.json'

			# Act.
			$exit = Invoke-DeployMain

			# Assert.
			$exit | Should -Be 3
			(Get-DeployStatusFile).reason | Should -Be 'package-invalid'
			Get-DeployLogText | Should -Match 'Missing file: appsettings.json'
		}

		It 'refuses a package with an entry that leaves the program folder' {
			# Arrange.
			Initialize-Release '1.0.5' -Extra @{ '../evil.txt' = 'evil' }

			# Act.
			$exit = Invoke-DeployMain

			# Assert.
			$exit | Should -Be 3
			Get-DeployLogText | Should -Match 'Unsafe entry name'
			Test-Path (Join-Path $script:Fx.Root 'evil.txt') | Should -BeFalse
		}

		It 'refuses a package that holds another version than the release' {
			# Arrange.
			Initialize-Release '1.0.5' -PackageVersion '1.0.4'

			# Act.
			$exit = Invoke-DeployMain

			# Assert.
			$exit | Should -Be 3
			Get-DeployLogText | Should -Match 'The package contains v1.0.4, not v1.0.5'
		}

		It 'refuses a package that needs a runtime that is not installed' {
			# Arrange.
			$script:Runtimes = @('Microsoft.NETCore.App 8.0.1 [/usr/share/dotnet/shared/Microsoft.NETCore.App]')

			# Act.
			$exit = Invoke-DeployMain

			# Assert.
			$exit | Should -Be 3
			(Get-DeployStatusFile).reason | Should -Be 'requirements-not-met'
			Get-DeployLogText | Should -Match 'Missing: Microsoft.NETCore.App 10.0.0'
			$script:Service.Calls | Should -BeNullOrEmpty
		}

		It 'refuses a package when the installed runtimes cannot be listed' {
			# Arrange.
			$script:DotnetExit = 1

			# Act.
			$exit = Invoke-DeployMain

			# Assert.
			$exit | Should -Be 3
			(Get-DeployStatusFile).reason | Should -Be 'requirements-not-met'
			Get-DeployLogText | Should -Match 'could not be listed'
		}

		It 'does not touch the files when the service does not stop in time' {
			# Arrange.
			$script:StopHangs = $true

			# Act.
			$exit = Invoke-DeployMain

			# Assert.
			$exit | Should -Be 3
			(Get-DeployStatusFile).reason | Should -Be 'install-failed'
			(Get-Content -LiteralPath (Join-Path $script:Fx.Install 'NLBE-Bot.dll') -Raw) | Should -Be '1.0.0'
			Test-Path $script:Fx.Backup | Should -BeTrue
			@(Get-ChildItem $script:Fx.Backup).Count | Should -Be 0
			$script:Service.Calls | Should -Be @('stop', 'start')
		}

		It 'does not touch the files when the process of the stopped service does not exit' {
			# Arrange.
			$script:ProcessHangs = $true

			# Act.
			$exit = Invoke-DeployMain

			# Assert.
			$exit | Should -Be 3
			(Get-DeployStatusFile).reason | Should -Be 'install-failed'
			(Get-Content -LiteralPath (Join-Path $script:Fx.Install 'NLBE-Bot.dll') -Raw) | Should -Be '1.0.0'
			@(Get-ChildItem $script:Fx.Backup).Count | Should -Be 0
			Get-DeployLogText | Should -Match 'its process 4242 has not exited'
			$script:Service.Calls | Should -Be @('stop', 'start')
		}

		It 'keeps the refusal when the service cannot be started again after a failed stop' {
			# Arrange.
			$script:StopHangs = $true
			$script:StartThrowsTimes = 1

			# Act.
			$exit = Invoke-DeployMain

			# Assert.
			$exit | Should -Be 3
			(Get-DeployStatusFile).reason | Should -Be 'install-failed'
			Get-DeployLogText | Should -Match 'The service could not be started again: .*The service cannot be started\.'
		}
	}

	Context 'a failure the next run may not have' {
		It 'retries a download that failed and counts it' {
			# Arrange.
			$script:DownloadFails = $true

			# Act.
			$exit = Invoke-DeployMain

			# Assert.
			$exit | Should -Be 2
			Should -Invoke Invoke-WebRequest -Times 3 -Exactly
			(Get-SavedState).downloadFailures.count | Should -Be 1
			Get-DeployStatusFile | Should -BeNullOrEmpty
		}

		It 'refuses the release after three runs in a row' {
			# Arrange.
			$script:DownloadFails = $true

			# Act.
			$exits = 1..3 | ForEach-Object { Invoke-DeployMain }

			# Assert.
			$exits | Should -Be @(2, 2, 3)
			(Get-DeployStatusFile).outcome | Should -Be 'refused'
			(Get-DeployStatusFile).reason | Should -Be 'download-failed'
			(Get-SavedState).failedVersions | Should -Contain '1.0.5'
		}

		It 'starts counting again for another version' {
			# Arrange.
			$script:DownloadFails = $true
			Invoke-DeployMain | Should -Be 2
			Initialize-Release '1.0.6'

			# Act.
			$exit = Invoke-DeployMain

			# Assert.
			$exit | Should -Be 2
			(Get-SavedState).downloadFailures.version | Should -Be '1.0.6'
			(Get-SavedState).downloadFailures.count | Should -Be 1
		}

		It 'counts a download that does not match the digest of GitHub' {
			# Arrange.
			$script:Releases['v1.0.5'].assets[0].digest = 'sha256:0000'

			# Act.
			$exit = Invoke-DeployMain

			# Assert.
			$exit | Should -Be 2
			Get-DeployLogText | Should -Match 'does not match the digest'
		}

		It 'resets the count after a successful update' {
			# Arrange.
			$script:DownloadFails = $true
			Invoke-DeployMain | Should -Be 2
			$script:DownloadFails = $false

			# Act.
			$exit = Invoke-DeployMain

			# Assert.
			$exit | Should -Be 0
			(Get-SavedState).downloadFailures.count | Should -Be 0
		}

		It 'retries when GitHub cannot be reached for the release' {
			# Arrange.
			$script:LatestError = [Net.Http.HttpRequestException]::new('No such host is known.')

			# Act.
			$exit = Invoke-DeployMain

			# Assert.
			$exit | Should -Be 2
			Get-DeployLogText | Should -Match 'The release could not be checked'
		}

		It 'tells when the rate limit of GitHub is reached' {
			# Arrange.
			$reset = [DateTimeOffset]::UtcNow.AddMinutes(20).ToUnixTimeSeconds()
			$script:LatestError = New-HttpFailure 403 @{ 'X-RateLimit-Remaining' = '0'; 'X-RateLimit-Reset' = $reset }

			# Act.
			$exit = Invoke-DeployMain

			# Assert.
			$exit | Should -Be 2
			Get-DeployLogText | Should -Match 'rate limit is reached\. It resets at'
		}

		It 'tells when the rate limit is reached without a reset time' {
			# Arrange.
			$script:LatestError = New-HttpFailure 429 @{ 'X-RateLimit-Remaining' = '0' }

			# Act.
			$exit = Invoke-DeployMain

			# Assert.
			$exit | Should -Be 2
			Get-DeployLogText | Should -Match 'rate limit is reached\.'
			Get-DeployLogText | Should -Not -Match 'resets at'
		}

		It 'reports another HTTP error with its status' {
			# Arrange.
			$script:LatestError = New-HttpFailure 500

			# Act.
			$exit = Invoke-DeployMain

			# Assert.
			$exit | Should -Be 2
			Get-DeployLogText | Should -Match 'failed \(HTTP 500\)'
		}
	}

	Context 'a new version that does not start' {
		It 'restores the previous version when the new one does not become ready' {
			# Arrange.
			$script:Broken = @('1.0.5')

			# Act.
			$exit = Invoke-DeployMain

			# Assert.
			$exit | Should -Be 4
			(Get-Content -LiteralPath (Join-Path $script:Fx.Install 'NLBE-Bot.dll') -Raw) | Should -Be '1.0.0'
			Test-Path (Join-Path $script:Fx.Install 'new.dll') | Should -BeFalse
			Test-Path (Join-Path $script:Fx.Install 'oldsub/gone.txt') | Should -BeTrue
			(Get-Content -LiteralPath (Join-Path $script:Fx.Install 'botstate.json') -Raw) | Should -Be 'bot state'
			$script:Service.Calls | Should -Be @('stop', 'start', 'stop', 'start')
			$status = Get-DeployStatusFile
			$status.outcome | Should -Be 'rolled-back'
			$status.reason | Should -Be 'not-ready'
			$status.previousVersion | Should -Be '1.0.0'
			$status.version | Should -Be '1.0.5'
			(Get-SavedState).failedVersions | Should -Contain '1.0.5'
			Get-DeployLogText | Should -Match 'Rolled back: v1.0.0 is running again'
		}

		It 'does not retry the failed version by itself, and does when it is requested' {
			# Arrange.
			$script:Broken = @('1.0.5')
			Invoke-DeployMain | Should -Be 4
			$script:Service.Calls.Clear()
			Invoke-DeployMain | Should -Be 0
			$script:Service.Calls | Should -BeNullOrEmpty
			$script:Broken = @()
			$Version = '1.0.5'

			# Act.
			$exit = Invoke-DeployMain

			# Assert.
			$exit | Should -Be 0
			(Get-SavedState).failedVersions | Should -BeNullOrEmpty
		}

		It 'restores the previous version when the new one cannot be started' {
			# Arrange.
			$script:StartThrowsTimes = 1


			# Act.
			$exit = Invoke-DeployMain

			# Assert.
			$exit | Should -Be 4
			Get-DeployLogText | Should -Match 'Starting v1.0.5 failed'
		}

		It 'restores the previous version when the files cannot be replaced' {
			# Arrange.
			Mock Copy-ProgramFile { throw 'The disk is full.' } -ParameterFilter { $Source -like '*package' }

			# Act.
			$exit = Invoke-DeployMain

			# Assert.
			$exit | Should -Be 4
			$script:Service.Calls | Should -Be @('stop', 'start')
			(Get-DeployStatusFile).reason | Should -Be 'install-failed'
			Get-DeployLogText | Should -Match 'Installing v1.0.5 failed: The disk is full'
		}

		It 'asks for manual intervention when the previous version does not become ready either' {
			# Arrange.
			$script:Broken = @('1.0.5', '1.0.0')

			# Act.
			$exit = Invoke-DeployMain

			# Assert.
			$exit | Should -Be 5
			Get-DeployLogText | Should -Match 'The rollback to v1.0.0 failed'
			Get-DeployLogText | Should -Match 'Manual intervention is needed; the backup is NLBE-Bot-v1.0.0-'
			Get-DeployStatusFile | Should -BeNullOrEmpty
		}

		It 'asks for manual intervention when the service does not stop for the rollback' {
			# Arrange.
			$script:Broken = @('1.0.5')
			$script:Service | Add-Member -MemberType ScriptMethod -Name WaitForStatus -Force -Value {
				param($Status, $Timeout)
				if ($Status -eq 'Stopped' -and $this.Calls.Count -ge 3) { throw [TimeoutException]::new('The service did not stop.') }
			}

			# Act.
			$exit = Invoke-DeployMain

			# Assert.
			$exit | Should -Be 5
			Get-DeployLogText | Should -Match 'The service did not stop in time'
		}
	}

	Context 'the deployment scripts' {
		BeforeEach {
			$script:Fingerprint = Get-ScriptsFingerprint (Split-Path $script:DeployScript -Parent)
			Initialize-Release '1.0.5' -Extra @{ 'tools/deploy/Deploy-NlbeBot.ps1' = 'new' }
		}

		It 'installs the scripts of the package in the program folder and records the fingerprint of its own scripts' {
			# Act.
			$exit = Invoke-DeployMain

			# Assert.
			$exit | Should -Be 0
			Get-Content -LiteralPath (Join-Path $script:Fx.Install 'tools/deploy/Deploy-NlbeBot.ps1') -Raw | Should -Be 'new'
			$script:Fingerprint | Should -MatchExactly '^[0-9a-f]{64}$'
			(Get-DeployStatusFile).scriptsFingerprint | Should -BeExactly $script:Fingerprint
		}

		It 'records the fingerprint after a refusal' {
			# Arrange.
			$script:GhExit = 1

			# Act.
			$exit = Invoke-DeployMain

			# Assert.
			$exit | Should -Be 3
			(Get-DeployStatusFile).scriptsFingerprint | Should -BeExactly $script:Fingerprint
		}

		It 'records the fingerprint after a rollback, which removes the scripts of the new package' {
			# Arrange.
			$script:Broken = @('1.0.5')

			# Act.
			$exit = Invoke-DeployMain

			# Assert.
			$exit | Should -Be 4
			(Get-DeployStatusFile).scriptsFingerprint | Should -BeExactly $script:Fingerprint
			Test-Path (Join-Path $script:Fx.Install 'tools') | Should -BeFalse
		}

		It 'finishes the update without a fingerprint when it cannot be calculated' {
			# Arrange.
			Mock Get-ScriptsFingerprint { throw 'The file is locked.' }

			# Act.
			$exit = Invoke-DeployMain

			# Assert.
			$exit | Should -Be 0
			$status = Get-DeployStatusFile
			$status.outcome | Should -Be 'updated'
			$status.PSObject.Properties.Name | Should -Contain 'scriptsFingerprint'
			$status.scriptsFingerprint | Should -BeNullOrEmpty
			Get-DeployLogText | Should -Match '\[WRN\] Deploy: The fingerprint of the deployment scripts could not be calculated: The file is locked\.'
		}
	}

	Context 'the run itself' {
		It 'stops with exit code 9 while another run holds the lock' {
			# Arrange.
			New-Item -ItemType Directory -Force $script:Fx.State | Out-Null
			$lock = [IO.File]::Open((Join-Path $script:Fx.State 'deploy.lock'), [IO.FileMode]::OpenOrCreate, [IO.FileAccess]::ReadWrite, [IO.FileShare]::None)

			try {
				# Act.
				$exit = Invoke-DeployMain
			}
			finally {
				$lock.Dispose()
			}

			# Assert.
			$exit | Should -Be 9
			$script:Service.Calls | Should -BeNullOrEmpty
			Should -Invoke Invoke-RestMethod -Times 0 -Exactly
		}

		It 'can run again after a run, because the lock is released' {
			# Act.
			$exits = 1..2 | ForEach-Object { Invoke-DeployMain }

			# Assert.
			$exits | Should -Be @(0, 0)
		}

		It 'stops with exit code 1 when a folder is not an absolute path' {
			# Arrange.
			$BackupFolder = 'relative/backup'

			# Act.
			$exit = Invoke-DeployMain

			# Assert.
			$exit | Should -Be 1
			Get-DeployLogText | Should -Match 'BackupFolder must be an absolute path'
		}

		It 'stops with exit code 1 when the install folder does not exist' {
			# Arrange.
			$InstallFolder = Join-Path $script:Fx.Root 'missing'

			# Act.
			$exit = Invoke-DeployMain

			# Assert.
			$exit | Should -Be 1
			Should -Invoke Write-Information -ParameterFilter { $MessageData -like '*The install folder does not exist*' }
		}

		It 'stops with exit code 1 when the backup folder is inside the install folder' {
			# Arrange.
			$BackupFolder = Join-Path $script:Fx.Install 'backup'

			# Act.
			$exit = Invoke-DeployMain

			# Assert.
			$exit | Should -Be 1
			Should -Invoke Write-Information -ParameterFilter { $MessageData -like '*BackupFolder must not be inside the install folder*' }
		}

		It 'stops with exit code 1 when the bot is not installed' {
			# Arrange.
			Remove-Item -LiteralPath (Join-Path $script:Fx.Install 'NLBE-Bot.dll')

			# Act.
			$exit = Invoke-DeployMain

			# Assert.
			$exit | Should -Be 1
			Get-DeployLogText | Should -Match 'NLBE-Bot.dll was not found'
		}

		It 'stops with exit code 1 when the service does not exist' {
			# Arrange.
			Mock Get-ServiceObject { throw [InvalidOperationException]::new("Cannot find any service with service name 'TestService'.") }

			# Act.
			$exit = Invoke-DeployMain

			# Assert.
			$exit | Should -Be 1
			Get-DeployLogText | Should -Match 'The updater failed: InvalidOperationException'
		}
	}
}

Describe 'the service and the log' {
	BeforeEach {
		$script:Fx = Initialize-Fixture
		$params = @{ InstallFolder = $script:Fx.Install; BackupFolder = $script:Fx.Backup; StateFolder = $script:Fx.State; ServiceName = 'TestService' }
		. $script:DeployScript @params
		Mock Write-Information {}
		$script:Service = [pscustomobject]@{ Status = 'Running'; Calls = [Collections.Generic.List[string]]::new() }
		$script:Service | Add-Member -MemberType ScriptMethod -Name Stop -Value { $this.Calls.Add('stop') }
		$script:Service | Add-Member -MemberType ScriptMethod -Name Start -Value { $this.Calls.Add('start') }
		$script:Service | Add-Member -MemberType ScriptMethod -Name WaitForStatus -Value { param($Status, $Timeout) }
		Mock Get-ServiceObject { $script:Service }
		Mock Get-ServiceProcessId { 0 }
		Mock Test-ProcessRunning { $true }
	}

	It 'does not stop a service that is already stopped' {
		# Arrange.
		$script:Service.Status = 'Stopped'

		# Act and assert.
		Invoke-ServiceStop | Should -BeTrue
		$script:Service.Calls | Should -BeNullOrEmpty
	}

	It 'waits for a service that is already stopping' {
		# Arrange.
		$script:Service.Status = 'StopPending'

		# Act and assert.
		Invoke-ServiceStop | Should -BeTrue
		$script:Service.Calls | Should -BeNullOrEmpty
	}

	It 'does not wait for a process when the service has none' {
		# Arrange.
		$script:Service.Status = 'StopPending'

		# Act and assert.
		Invoke-ServiceStop | Should -BeTrue
		Should -Invoke Test-ProcessRunning -Times 0 -Exactly
	}

	It 'does not start a service that is running or starting' {
		# Act.
		Invoke-ServiceStart
		$script:Service.Status = 'StartPending'
		Invoke-ServiceStart

		# Assert.
		$script:Service.Calls | Should -BeNullOrEmpty
	}

	It 'starts a stopped service' {
		# Arrange.
		$script:Service.Status = 'Stopped'

		# Act.
		Invoke-ServiceStart

		# Assert.
		$script:Service.Calls | Should -Be @('start')
	}

	It 'passes on an error that is not a timeout while waiting for the service' {
		# Arrange.
		$script:Service | Add-Member -MemberType ScriptMethod -Name WaitForStatus -Force -Value { param($Status, $Timeout) throw [InvalidOperationException]::new('Access denied.') }

		# Act and assert.
		{ Wait-ServiceStatus -Status 'Stopped' -Seconds 1 } | Should -Throw '*Access denied*'
	}

	It 'does not fail when the log file cannot be written' {
		# Arrange.
		$script:LogFolder = Join-Path $script:Fx.Root 'no-such-folder'

		# Act.
		Write-DeployLog Warning 'A message.'

		# Assert.
		Should -Invoke Write-Information -ParameterFilter { $MessageData -like 'Could not write the log file*' }
	}

}

Describe 'the wrappers around the machine' {
	BeforeEach {
		$script:Fx = Initialize-Fixture
		$params = @{ InstallFolder = $script:Fx.Install; BackupFolder = $script:Fx.Backup; StateFolder = $script:Fx.State; ServiceName = 'NoSuchTestService' }
		. $script:DeployScript @params
		$script:PwshPath = (Get-Process -Id $PID).Path
	}

	It 'reads the version of a file' {
		# Act and assert.
		Get-FileProductVersion ([object].Assembly.Location) | Should -Match '^\d+\.\d+'
	}

	It 'reports the exit code and the output of gh' {
		# Arrange.
		$Gh = $script:PwshPath

		# Act.
		$result = Invoke-Gh @('-NoProfile', '-Command', '"some output"; exit 3')

		# Assert.
		$result.ExitCode | Should -Be 3
		$result.Output | Should -Contain 'some output'
	}

	It 'reports the exit code and the output of dotnet' {
		# Arrange.
		$Dotnet = $script:PwshPath

		# Act.
		$result = Invoke-Dotnet @('-NoProfile', '-Command', '"a runtime"')

		# Assert.
		$result.ExitCode | Should -Be 0
		$result.Output | Should -Contain 'a runtime'
	}

	It 'tells the time' {
		# Act and assert.
		(Get-CurrentTime) | Should -BeOfType [DateTimeOffset]
	}

	It 'cannot find a service that does not exist' {
		# Act and assert.
		{ Get-ServiceObject } | Should -Throw
	}

	It 'reads the process of the service with sc.exe, which the limited account of the scheduled task may run' {
		# Arrange.
		Mock Invoke-ServiceControl {
			[pscustomobject]@{ Output = @('', 'SERVICE_NAME: NoSuchTestService', '        STATE              : 4  RUNNING', '        PID                : 4242', '        FLAGS              :'); ExitCode = 0 }
		}

		# Act and assert.
		Get-ServiceProcessId | Should -Be 4242
		Should -Invoke Invoke-ServiceControl -Times 1 -Exactly -ParameterFilter { ($Arguments -join ' ') -eq 'queryex NoSuchTestService' }
	}

	It 'fails when the process of the service cannot be read: <Name>' -ForEach @(
		@{ Name = 'access denied'; Lines = @('[SC] OpenService FAILED 5:', '', 'Access is denied.'); Code = 5 }
		@{ Name = 'no process ID in the output'; Lines = @('SERVICE_NAME: NoSuchTestService'); Code = 0 }
	) {
		# Arrange.
		Mock Invoke-ServiceControl { [pscustomobject]@{ Output = $Lines; ExitCode = $Code } }

		# Act and assert.
		{ Get-ServiceProcessId } | Should -Throw "*process of the service NoSuchTestService*exit code $Code*"
	}

	It 'reports the exit code and the output of sc.exe' {
		# Arrange: a stand-in, because sc.exe does not exist on every platform.
		function sc.exe { "arguments: $args"; $global:LASTEXITCODE = 1060 }

		# Act.
		$result = Invoke-ServiceControl @('queryex', 'NoSuchTestService')

		# Assert.
		$result.ExitCode | Should -Be 1060
		$result.Output | Should -Be 'arguments: queryex NoSuchTestService'
	}

	It 'tells whether a process runs' {
		# Arrange.
		$exited = Start-Process -FilePath $script:PwshPath -ArgumentList '-NoProfile', '-Command', 'exit' -PassThru
		$exited.WaitForExit()

		# Act and assert.
		Test-ProcessRunning $PID | Should -BeTrue
		Test-ProcessRunning $exited.Id | Should -BeFalse
	}

	It 'turns the paths of a replacement plan into paths of this platform' {
		# Act and assert.
		ConvertTo-NativePath 'a\b/c.txt' | Should -Be ('a{0}b{0}c.txt' -f [IO.Path]::DirectorySeparatorChar)
	}
}
