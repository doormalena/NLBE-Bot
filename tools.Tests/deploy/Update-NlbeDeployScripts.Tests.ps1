#Requires -Modules @{ ModuleName = 'Pester'; ModuleVersion = '5.0.0' }
# Tests of Update-NlbeDeployScripts.ps1. GitHub (REST and downloads), gh and the administrator check are mocked; the
# files are real, in TestDrive. Nothing here needs Windows, administrator rights or the network.

[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSReviewUnusedParameter', '', Justification = 'Mocks.')]
[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSUseDeclaredVarsMoreThanAssignments', '', Justification = 'The script under test reads these variables.')]
[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSUseShouldProcessForStateChangingFunctions', '', Justification = 'Helpers of the tests.')]
param()

BeforeAll {
	$script:UpdateScript = Join-Path $PSScriptRoot '../../tools/deploy/Update-NlbeDeployScripts.ps1'
	$script:Commit = 'c' * 40
	$script:TagObject = 'd' * 40

	function Write-TestFile {
		param([string] $Path, [string] $Content)
		New-Item -ItemType Directory -Force (Split-Path $Path -Parent) | Out-Null
		[IO.File]::WriteAllText($Path, $Content)
	}

	function Get-Text {
		param([string] $Root, [string] $Name)
		return [IO.File]::ReadAllText((Join-Path $Root $Name))
	}

	function Get-FolderContent {
		<# Every file below a folder with its content, to show that nothing changed. #>
		param([string] $Root)
		return (Get-ChildItem -LiteralPath $Root -Recurse -File | Sort-Object FullName | ForEach-Object { "$($_.FullName)=$([IO.File]::ReadAllText($_.FullName))" }) -join '|'
	}

	function New-HttpFailure {
		<# What Invoke-RestMethod throws for an HTTP error. #>
		param([int] $Status)
		$response = [Net.Http.HttpResponseMessage]::new([Net.HttpStatusCode] $Status)
		return [Microsoft.PowerShell.Commands.HttpResponseException]::new("Response status code does not indicate success: $Status.", $response)
	}

	function Get-ReleaseResponse {
		param([string] $Tag)
		$name = "NLBE-Bot-$($Tag.TrimStart('v'))-win-x64.zip"
		return [pscustomobject]@{
			tag_name = $Tag; draft = $false; prerelease = $script:Prerelease
			assets = @([pscustomobject]@{ name = $name; browser_download_url = "https://github.com/doormalena/NLBE-Bot/releases/download/$Tag/$name"; digest = $script:PackageDigest })
		}
	}

	function Get-BlobResponse {
		param([string] $Name)
		$text = if ($Name -eq $script:CorruptBlob) { 'something else' } else { $script:ReleaseFiles[$Name] }
		return [pscustomobject]@{ encoding = 'base64'; content = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($text)) + "`n" }
	}
}

Describe 'Update-DeployScript' {
	BeforeEach {
		$root = Join-Path $TestDrive ([guid]::NewGuid().ToString('N'))
		$script:Tools = Join-Path $root 'tools'
		$script:State = Join-Path $root 'state'
		$script:Bin = Join-Path $script:State 'bin'
		$script:ReleaseFiles = [ordered]@{
			'Deploy-NlbeBot.ps1' = "'new deploy'`n"
			'Install-NlbeDeployTask.ps1' = "'new install'`n"
			'NlbeDeploy.Functions.ps1' = "'new functions'`n"
		}
		foreach ($name in $script:ReleaseFiles.Keys) { Write-TestFile (Join-Path $script:Tools $name) "'old $name'" }
		Write-TestFile (Join-Path $script:Tools 'Update-NlbeDeployScripts.ps1') "'this script'"
		foreach ($name in 'Deploy-NlbeBot.ps1', 'NlbeDeploy.Functions.ps1') { Write-TestFile (Join-Path $script:Bin $name) "'old $name'" }

		$package = [Text.Encoding]::UTF8.GetBytes('package')
		$script:PackageDigest = 'sha256:' + [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($package)).ToLowerInvariant()
		$script:Prerelease = $false
		$script:AnnotatedTag = $false
		$script:CorruptBlob = $null
		$script:ExtraEntries = @()
		$script:ApiError = $null
		$script:Attestations = [pscustomobject]@{ attestations = @([pscustomobject]@{ bundle = [pscustomobject]@{ mediaType = 'bundle' } }) }
		$script:GhExit = 0
		$script:GhArguments = $null
		$script:GhToken = $null
		$script:WorkFolder = $null
		$script:Messages = [Collections.Generic.List[string]]::new()
		$script:Requests = [Collections.Generic.List[string]]::new()

		. $script:UpdateScript -Folder $script:Tools -StateFolder $script:State

		Mock Write-Step { $script:Messages.Add($Message) }
		Mock Test-Administrator { $true }
		Mock Invoke-Gh {
			$script:GhArguments = $Arguments
			$script:GhToken = $env:GH_TOKEN
			$script:WorkFolder = Split-Path $Arguments[2] -Parent
			[pscustomobject]@{ Output = @('gh says no'); ExitCode = $script:GhExit }
		}
		Mock Invoke-WebRequest {
			if ($OutFile) { [IO.File]::WriteAllText($OutFile, 'package'); return }
			# A Snappy block: the length, a literal tag and the text.
			[pscustomobject]@{ Content = [byte[]] (@(2, 4) + [Text.Encoding]::UTF8.GetBytes('{}')) }
		}
		Mock Invoke-RestMethod {
			$script:Requests.Add("$Uri")
			if ($script:ApiError) { throw $script:ApiError }
			switch -Regex ("$Uri") {
				'/releases/latest$' { return Get-ReleaseResponse 'v2.0.0' }
				'/releases/tags/v9\.9\.9$' { throw (New-HttpFailure 404) }
				'/releases/tags/(?<tag>v[\d.]+)$' { return Get-ReleaseResponse $Matches['tag'] }
				'/git/ref/tags/' {
					$object = if ($script:AnnotatedTag) { @{ type = 'tag'; sha = $script:TagObject } } else { @{ type = 'commit'; sha = $script:Commit } }
					return [pscustomobject]@{ object = [pscustomobject] $object }
				}
				"/git/tags/$($script:TagObject)$" { return [pscustomobject]@{ object = [pscustomobject]@{ type = 'commit'; sha = $script:Commit } } }
				'/attestations/sha256:' {
					if (-not $script:Attestations) { throw (New-HttpFailure 404) }
					return $script:Attestations
				}
				"/contents/tools/deploy\?ref=$($script:Commit)$" {
					$listed = foreach ($name in $script:ReleaseFiles.Keys) {
						[pscustomobject]@{ type = 'file'; name = $name; sha = Get-GitBlobHash ([Text.Encoding]::UTF8.GetBytes($script:ReleaseFiles[$name])) }
					}
					return @($listed) + $script:ExtraEntries
				}
				'/git/blobs/(?<sha>[0-9a-f]{40})$' {
					$sha = $Matches['sha']
					$name = $script:ReleaseFiles.Keys | Where-Object { (Get-GitBlobHash ([Text.Encoding]::UTF8.GetBytes($script:ReleaseFiles[$_]))) -eq $sha }
					return Get-BlobResponse $name
				}
				default { throw "Unexpected request: $Uri" }
			}
		}
	}

	Context 'outdated scripts' {
		It 'replaces the scripts in both folders with those of the latest release' {
			# Act.
			Update-DeployScript

			# Assert.
			foreach ($name in $script:ReleaseFiles.Keys) { Get-Text $script:Tools $name | Should -Be $script:ReleaseFiles[$name] }
			foreach ($name in 'Deploy-NlbeBot.ps1', 'NlbeDeploy.Functions.ps1') { Get-Text $script:Bin $name | Should -Be $script:ReleaseFiles[$name] }
			Test-Path (Join-Path $script:Bin 'Install-NlbeDeployTask.ps1') | Should -BeFalse
			$script:Messages -join "`n" | Should -Match 'v2\.0\.0'
			$script:Messages | Should -Contain "$($script:Bin): updated Deploy-NlbeBot.ps1, NlbeDeploy.Functions.ps1."
			Get-ChildItem $script:Tools, $script:Bin -Filter '*.new' | Should -BeNullOrEmpty
		}

		It 'keeps a file that the release does not have, such as this script' {
			# Act.
			Update-DeployScript

			# Assert.
			Get-Text $script:Tools 'Update-NlbeDeployScripts.ps1' | Should -Be "'this script'"
		}

		It 'adds a script that is new in the release to the folder, not to bin' {
			# Arrange.
			$script:ReleaseFiles['Extra.ps1'] = "'extra'"

			# Act.
			Update-DeployScript

			# Assert.
			Get-Text $script:Tools 'Extra.ps1' | Should -Be "'extra'"
			Test-Path (Join-Path $script:Bin 'Extra.ps1') | Should -BeFalse
		}

		It 'keeps the previous scripts in the folder of the administrator and says where' {
			# Act.
			Update-DeployScript

			# Assert.
			$backup = Get-ChildItem (Join-Path $script:Tools 'previous-scripts') -Directory
			@($backup).Count | Should -Be 1
			Get-Text $backup.FullName 'folder/Install-NlbeDeployTask.ps1' | Should -Be "'old Install-NlbeDeployTask.ps1'"
			Get-Text $backup.FullName 'bin/Deploy-NlbeBot.ps1' | Should -Be "'old Deploy-NlbeBot.ps1'"
			$script:Messages -join "`n" | Should -Match ([regex]::Escape($backup.FullName))
		}

		It 'says that the installer must run again when it changed' {
			# Act.
			Update-DeployScript

			# Assert.
			$script:Messages -join "`n" | Should -Match 'Install-NlbeDeployTask\.ps1 changed.*run it again'
		}

		It 'does not ask for the installer when only another script changed' {
			# Arrange.
			Write-TestFile (Join-Path $script:Tools 'Install-NlbeDeployTask.ps1') $script:ReleaseFiles['Install-NlbeDeployTask.ps1']

			# Act.
			Update-DeployScript

			# Assert.
			$script:Messages -join "`n" | Should -Not -Match 'run it again'
			$script:Messages | Should -Contain "$($script:Tools): updated Deploy-NlbeBot.ps1, NlbeDeploy.Functions.ps1; already current: Install-NlbeDeployTask.ps1."
		}
	}

	Context 'nothing to update' {
		It 'changes nothing and makes no backup when everything is current' {
			# Arrange.
			foreach ($name in $script:ReleaseFiles.Keys) { Write-TestFile (Join-Path $script:Tools $name) $script:ReleaseFiles[$name] }
			foreach ($name in 'Deploy-NlbeBot.ps1', 'NlbeDeploy.Functions.ps1') { Write-TestFile (Join-Path $script:Bin $name) $script:ReleaseFiles[$name] }
			$before = Get-FolderContent $script:Tools

			# Act.
			Update-DeployScript

			# Assert.
			Get-FolderContent $script:Tools | Should -Be $before
			$script:Messages | Should -Contain "$($script:Bin): already current: Deploy-NlbeBot.ps1, NlbeDeploy.Functions.ps1."
		}

		It 'updates only the folder when there is no bin folder' {
			# Arrange.
			Remove-Item -LiteralPath $script:Bin -Recurse

			# Act.
			Update-DeployScript

			# Assert.
			Get-Text $script:Tools 'Deploy-NlbeBot.ps1' | Should -Be "'new deploy'`n"
			Test-Path $script:Bin | Should -BeFalse
			$script:Messages -join "`n" | Should -Match 'no bin folder'
			$script:Messages -join "`n" | Should -Not -Match 'run it again'
		}

		It 'updates only the folder without -StateFolder and says that bin was not checked' {
			# Arrange.
			$StateFolder = ''

			# Act.
			Update-DeployScript

			# Assert.
			Get-Text $script:Tools 'Deploy-NlbeBot.ps1' | Should -Be "'new deploy'`n"
			Get-Text $script:Bin 'Deploy-NlbeBot.ps1' | Should -Be "'old Deploy-NlbeBot.ps1'"
			$script:Messages -join "`n" | Should -Match '-StateFolder was not given'
		}
	}

	Context '-WhatIf' {
		It 'verifies the release but changes nothing, also without administrator rights' {
			# Arrange.
			Mock Test-Administrator { $false }
			$before = (Get-FolderContent $script:Tools) + (Get-FolderContent $script:State)

			# Act.
			Update-DeployScript -WhatIf

			# Assert.
			(Get-FolderContent $script:Tools) + (Get-FolderContent $script:State) | Should -Be $before
			Should -Invoke Invoke-Gh -Times 1 -Exactly
			$script:Messages | Should -Contain "$($script:Bin): would update Deploy-NlbeBot.ps1, NlbeDeploy.Functions.ps1."
			Test-Path $script:WorkFolder | Should -BeFalse
		}
	}

	Context 'the origin of the scripts' {
		It 'verifies the attestation for the commit of the release, without credentials' {
			# Arrange.
			$env:GH_TOKEN = 'test-token'

			# Act.
			try { Update-DeployScript; $after = $env:GH_TOKEN }
			finally { Remove-Item Env:GH_TOKEN -ErrorAction SilentlyContinue }

			# Assert.
			$arguments = $script:GhArguments -join ' '
			$arguments | Should -BeLike 'attestation verify *NLBE-Bot-2.0.0-win-x64.zip --repo doormalena/NLBE-Bot *'
			$arguments | Should -BeLike '*--signer-workflow doormalena/NLBE-Bot/.github/workflows/release.yml*'
			$arguments | Should -BeLike '*--source-ref refs/heads/main*'
			$arguments | Should -BeLike "*--source-digest $($script:Commit)*"
			$arguments | Should -BeLike '*--deny-self-hosted-runners*'
			$script:GhToken | Should -BeNullOrEmpty
			$after | Should -Be 'test-token'
			Test-Path $script:WorkFolder | Should -BeFalse
		}

		It 'follows an annotated tag to its commit' {
			# Arrange.
			$script:AnnotatedTag = $true

			# Act.
			Update-DeployScript

			# Assert.
			$script:GhArguments | Should -Contain $script:Commit
		}

		It 'reads a compressed attestation bundle' {
			# Arrange.
			$script:Attestations = [pscustomobject]@{ attestations = @([pscustomobject]@{ bundle = $null; bundle_url = 'https://example.test/bundle' }) }

			# Act.
			Update-DeployScript

			# Assert.
			Should -Invoke Invoke-WebRequest -Times 1 -Exactly -ParameterFilter { "$Uri" -eq 'https://example.test/bundle' }
			Get-Text $script:Tools 'Deploy-NlbeBot.ps1' | Should -Be "'new deploy'`n"
		}

		It 'installs the release named by -Version' {
			# Arrange.
			$Version = '1.5.0'

			# Act.
			Update-DeployScript

			# Assert.
			$script:Requests | Should -Contain 'https://api.github.com/repos/doormalena/NLBE-Bot/releases/tags/v1.5.0'
			$script:GhArguments[2] | Should -BeLike '*NLBE-Bot-1.5.0-win-x64.zip'
			$script:Messages -join "`n" | Should -Match 'v1\.5\.0'
		}
	}

	Context 'refusals' {
		It 'changes nothing when <Situation>' -TestCases @(
			@{ Situation = 'the attestation does not verify, for example for another commit'; Arrange = { $script:GhExit = 1 }; Expected = '*attestation*gh says no*' }
			@{ Situation = 'GitHub has no attestation'; Arrange = { $script:Attestations = $null }; Expected = '*no attestation*' }
			@{ Situation = 'the list of attestations is empty'; Arrange = { $script:Attestations = [pscustomobject]@{ attestations = @() } }; Expected = '*no attestation*' }
			@{ Situation = 'the package does not match its digest'; Arrange = { $script:PackageDigest = 'sha256:0' }; Expected = '*digest*' }
			@{ Situation = 'a downloaded script does not match the commit'; Arrange = { $script:CorruptBlob = 'NlbeDeploy.Functions.ps1' }; Expected = '*NlbeDeploy.Functions.ps1*does not match*' }
			@{ Situation = 'a script has a syntax error'; Arrange = { $script:ReleaseFiles['Deploy-NlbeBot.ps1'] = 'function {' }; Expected = '*Deploy-NlbeBot.ps1*syntax error*' }
			@{ Situation = 'a required script is missing'; Arrange = { $script:ReleaseFiles.Remove('Install-NlbeDeployTask.ps1') }; Expected = '*no Install-NlbeDeployTask.ps1*' }
			@{ Situation = 'the release is a pre-release'; Arrange = { $script:Prerelease = $true }; Expected = '*pre-release*' }
			@{ Situation = 'the release does not exist'; Arrange = { $script:RequestedVersion = '9.9.9' }; Expected = '*no release v9.9.9*' }
			@{ Situation = 'the version is not a version'; Arrange = { $script:RequestedVersion = 'newest' }; Expected = "*'newest' is not a version*" }
			@{ Situation = 'GitHub refuses the request'; Arrange = { $script:ApiError = New-HttpFailure 403 }; Expected = '*GitHub*HTTP 403*' }
			@{ Situation = 'GitHub cannot be reached'; Arrange = { $script:ApiError = [Net.Http.HttpRequestException]::new('No such host.') }; Expected = '*GitHub*No such host*' }
			@{ Situation = 'the session has no administrator rights'; Arrange = { Mock Test-Administrator { $false } }; Expected = '*elevated*' }
			@{ Situation = 'the folder is inside the state folder'; Arrange = { $script:RequestedFolder = $script:Bin }; Expected = '*must not be inside the state folder*' }
			@{ Situation = 'the folder does not exist'; Arrange = { $script:RequestedFolder = Join-Path $script:State 'missing' }; Expected = '*does not exist*' }
			@{ Situation = 'the folder is a relative path'; Arrange = { $script:RequestedFolder = 'tools' }; Expected = '*absolute path*' }
		) {
			# Arrange.
			$script:RequestedVersion = ''
			$script:RequestedFolder = $script:Tools
			. $Arrange
			$Version = $script:RequestedVersion
			$Folder = $script:RequestedFolder
			$before = (Get-FolderContent $script:Tools) + (Get-FolderContent $script:State)

			# Act and assert.
			{ Update-DeployScript } | Should -Throw $Expected
			(Get-FolderContent $script:Tools) + (Get-FolderContent $script:State) | Should -Be $before
		}

		It 'ignores everything in the release folder that is not a plain script file' {
			# Arrange.
			$script:ExtraEntries = @(
				[pscustomobject]@{ type = 'dir'; name = 'folder.ps1'; sha = '1' * 40 }
				[pscustomobject]@{ type = 'symlink'; name = 'link.ps1'; sha = '2' * 40 }
				[pscustomobject]@{ type = 'file'; name = '../escape.ps1'; sha = '3' * 40 }
				[pscustomobject]@{ type = 'file'; name = 'notes.md'; sha = '4' * 40 }
			)

			# Act.
			Update-DeployScript

			# Assert.
			(Get-ChildItem $script:Tools -File).Name | Sort-Object | Should -Be @('Deploy-NlbeBot.ps1', 'Install-NlbeDeployTask.ps1', 'NlbeDeploy.Functions.ps1', 'Update-NlbeDeployScripts.ps1')
			Test-Path (Join-Path (Split-Path $script:Tools -Parent) 'escape.ps1') | Should -BeFalse
		}

		It 'changes nothing while a deployment is running' {
			# Arrange.
			$before = Get-FolderContent $script:Tools
			$lock = [IO.File]::Open((Join-Path $script:State 'deploy.lock'), 'OpenOrCreate', 'ReadWrite', 'None')

			# Act and assert.
			try { { Update-DeployScript } | Should -Throw '*deployment is running*' }
			finally { $lock.Dispose() }
			Get-FolderContent $script:Tools | Should -Be $before
			Get-Text $script:Bin 'Deploy-NlbeBot.ps1' | Should -Be "'old Deploy-NlbeBot.ps1'"
		}
	}

	Context 'a failed replacement' {
		BeforeEach {
			$script:WriteScriptFile = Get-Command Write-ScriptFile -CommandType Function | ForEach-Object ScriptBlock
			$script:Writes = 0
		}

		It 'puts back every file that was already replaced, and removes the added ones' {
			# Arrange.
			$script:ReleaseFiles['Added.ps1'] = "'added'"
			Mock Write-ScriptFile {
				if ($Path -eq (Join-Path $script:Bin 'NlbeDeploy.Functions.ps1')) { throw 'The disk is full.' }
				& $script:WriteScriptFile -Path $Path -Content $Content
			}

			# Act and assert.
			{ Update-DeployScript } | Should -Throw '*The disk is full.*put back*'
			foreach ($name in 'Deploy-NlbeBot.ps1', 'Install-NlbeDeployTask.ps1', 'NlbeDeploy.Functions.ps1') { Get-Text $script:Tools $name | Should -Be "'old $name'" }
			foreach ($name in 'Deploy-NlbeBot.ps1', 'NlbeDeploy.Functions.ps1') { Get-Text $script:Bin $name | Should -Be "'old $name'" }
			Test-Path (Join-Path $script:Tools 'Added.ps1') | Should -BeFalse
			# The lock is free again.
			{ [IO.File]::Open((Join-Path $script:State 'deploy.lock'), 'Open', 'ReadWrite', 'None').Dispose() } | Should -Not -Throw
		}

		It 'names the files it could not put back and the backup' {
			# Arrange.
			Mock Write-ScriptFile {
				$script:Writes++
				if ($script:Writes -gt 1) { throw 'The disk is gone.' }
				& $script:WriteScriptFile -Path $Path -Content $Content
			}

			# Act and assert.
			{ Update-DeployScript } | Should -Throw '*could not be put back*Deploy-NlbeBot.ps1*previous-scripts*'
		}
	}
}

Describe 'Get-GitBlobHash' {
	It 'gives the hash that git gives' {
		# Arrange.
		. $script:UpdateScript -Folder $TestDrive

		# Act and assert (the output of: echo hello | git hash-object --stdin).
		Get-GitBlobHash ([Text.Encoding]::UTF8.GetBytes("hello`n")) | Should -Be 'ce013625030ba8dba906f756967f9e9ca394464a'
	}
}

Describe 'Update-NlbeDeployScripts.ps1' {
	It 'depends only on functions that every release since v3.25.1 has, because it can replace the functions file by an older one' {
		# Arrange.
		$available = 'ConvertTo-DeployVersion', 'Find-PackageAsset', 'ConvertFrom-SnappyBlock'
		$functionsFile = Join-Path (Split-Path $script:UpdateScript -Parent) 'NlbeDeploy.Functions.ps1'
		$findAll = { param($Path, $Type) [Management.Automation.Language.Parser]::ParseFile((Resolve-Path $Path), [ref] $null, [ref] $null).FindAll({ $args[0].GetType().Name -eq $Type }.GetNewClosure(), $true) }

		# Act.
		$shared = (& $findAll $functionsFile 'FunctionDefinitionAst').Name
		$used = & $findAll $script:UpdateScript 'CommandAst' | ForEach-Object { $_.GetCommandName() } | Where-Object { $_ -in $shared } | Sort-Object -Unique

		# Assert.
		$used | Should -Be ($available | Sort-Object)
	}
}
