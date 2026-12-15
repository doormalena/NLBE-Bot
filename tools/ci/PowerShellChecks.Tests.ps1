BeforeAll {
	Import-Module (Join-Path $PSScriptRoot 'PowerShellChecks.psm1') -Force -Global
	$script:root = Join-Path ([System.IO.Path]::GetTempPath()) ('pschecks-' + [guid]::NewGuid().ToString('N'))
}

AfterAll {
	Remove-Item -LiteralPath $script:root -Recurse -Force -ErrorAction SilentlyContinue
}

Describe 'Get-PowerShellFile' {
	BeforeAll {
		$tree = Join-Path $script:root 'find'
		foreach ($path in 'a.ps1', 'sub/b.psm1', 'sub/b.Tests.ps1', 'bin/c.ps1', '.claude/worktrees/d.ps1', 'sub/readme.md') {
			$full = Join-Path $tree $path
			New-Item -ItemType Directory -Force (Split-Path $full) | Out-Null
			Set-Content -LiteralPath $full -Value '# test'
		}
		$script:tree = $tree
	}

	It 'finds scripts, modules and tests but skips build and tool folders' {
		# Act.
		$names = Get-PowerShellFile -Root $script:tree | ForEach-Object Name

		# Assert.
		$names | Should -Be @('a.ps1', 'b.psm1', 'b.Tests.ps1')
	}

	It 'returns only the test files with TestsOnly' {
		# Act.
		$names = Get-PowerShellFile -Root $script:tree -TestsOnly | ForEach-Object Name

		# Assert.
		$names | Should -Be @('b.Tests.ps1')
	}

	It 'leaves out the test files with ExcludeTests' {
		# Act.
		$names = Get-PowerShellFile -Root $script:tree -ExcludeTests | ForEach-Object Name

		# Assert.
		$names | Should -Be @('a.ps1', 'b.psm1')
	}
}

Describe 'ConvertTo-SarifReport' {
	It 'maps a diagnostic to a SARIF result with a relative path' {
		# Arrange.
		$root = Join-Path $script:root 'sarif'
		$diagnostic = [pscustomobject]@{
			RuleName = 'PSAvoidUsingWriteHost'; Severity = 'Warning'; Message = 'Avoid it.'
			Line = 7; Column = 3; EndLine = 7; EndColumn = 20; ScriptPath = Join-Path $root 'tools/a.ps1'
		}

		# Act.
		$sarif = ConvertTo-SarifReport -Diagnostic @($diagnostic) -Root $root -ToolVersion '1.2.3' | ConvertFrom-Json

		# Assert.
		$sarif.version | Should -Be '2.1.0'
		$run = $sarif.runs[0]
		$run.tool.driver.name | Should -Be 'PSScriptAnalyzer'
		$run.tool.driver.version | Should -Be '1.2.3'
		$run.tool.driver.rules[0].id | Should -Be 'PSAvoidUsingWriteHost'
		$run.results[0].level | Should -Be 'warning'
		$run.results[0].locations[0].physicalLocation.artifactLocation.uri | Should -Be 'tools/a.ps1'
		$run.results[0].locations[0].physicalLocation.region.startLine | Should -Be 7
		$run.results[0].locations[0].physicalLocation.region.endColumn | Should -Be 20
	}

	It 'maps an error and defaults the line when the analyzer gives none' {
		# Arrange.
		$root = Join-Path $script:root 'sarif'
		$diagnostic = [pscustomobject]@{
			RuleName = 'PSUseBOM'; Severity = 'Error'; Message = 'm'; Line = 0; Column = 0; EndLine = 0; EndColumn = 0
			ScriptPath = Join-Path $root 'a.ps1'
		}

		# Act.
		$sarif = ConvertTo-SarifReport -Diagnostic @($diagnostic) -Root $root | ConvertFrom-Json

		# Assert.
		$sarif.runs[0].results[0].level | Should -Be 'error'
		$sarif.runs[0].results[0].locations[0].physicalLocation.region.startLine | Should -Be 1
		$sarif.runs[0].tool.driver.PSObject.Properties.Name | Should -Not -Contain 'version'
	}

	It 'writes a valid empty report without diagnostics' {
		# Act.
		$sarif = ConvertTo-SarifReport -Root $script:root | ConvertFrom-Json

		# Assert.
		@($sarif.runs[0].results).Count | Should -Be 0
	}
}

Describe 'ConvertTo-SonarIssueReport' {
	It 'maps a diagnostic to an external issue with a zero based start column' {
		# Arrange.
		$root = Join-Path $script:root 'sonar'
		$diagnostic = [pscustomobject]@{
			RuleName = 'PSUseSingularNouns'; Severity = 'Warning'; Message = 'Noun.'
			Line = 4; Column = 2; EndLine = 4; EndColumn = 9; ScriptPath = Join-Path $root 'x/a.ps1'
		}

		# Act.
		$report = ConvertTo-SonarIssueReport -Diagnostic @($diagnostic) -Root $root | ConvertFrom-Json

		# Assert.
		$issue = $report.issues[0]
		$issue.engineId | Should -Be 'PSScriptAnalyzer'
		$issue.ruleId | Should -Be 'PSUseSingularNouns'
		$issue.severity | Should -Be 'MINOR'
		$issue.type | Should -Be 'CODE_SMELL'
		$issue.primaryLocation.filePath | Should -Be 'x/a.ps1'
		$issue.primaryLocation.textRange.startLine | Should -Be 4
		$issue.primaryLocation.textRange.startColumn | Should -Be 1
		$issue.primaryLocation.textRange.endColumn | Should -Be 8
	}

	It 'leaves the columns out for a line-only finding and maps errors to major' {
		# Arrange.
		$root = Join-Path $script:root 'sonar'
		$diagnostic = [pscustomobject]@{
			RuleName = 'R'; Severity = 'Error'; Message = 'm'; Line = 3; Column = 0; EndLine = 0; EndColumn = 0
			ScriptPath = Join-Path $root 'a.ps1'
		}

		# Act.
		$report = ConvertTo-SonarIssueReport -Diagnostic @($diagnostic) -Root $root | ConvertFrom-Json

		# Assert.
		$report.issues[0].severity | Should -Be 'MAJOR'
		$report.issues[0].primaryLocation.textRange.PSObject.Properties.Name | Should -Not -Contain 'startColumn'
	}

	It 'writes an empty issue list without diagnostics' {
		# Act.
		$report = ConvertTo-SonarIssueReport -Root $script:root | ConvertFrom-Json

		# Assert.
		@($report.issues).Count | Should -Be 0
	}
}

Describe 'ConvertTo-SonarCoverageReport' {
	It 'marks a line covered when one of its commands ran and lists missed and empty files' {
		# Arrange.
		$root = Join-Path $script:root 'cov'
		$a = Join-Path $root 'a.ps1'
		$executed = @([pscustomobject]@{ File = $a; Line = 1 }, [pscustomobject]@{ File = $a; Line = 2 })
		$missed = @([pscustomobject]@{ File = $a; Line = 2 }, [pscustomobject]@{ File = $a; Line = 3 }, [pscustomobject]@{ File = $a; Line = 3 })

		# Act.
		$xml = [xml](ConvertTo-SonarCoverageReport -Executed $executed -Missed $missed -Root $root -File @($a, (Join-Path $root 'empty.ps1')))

		# Assert.
		$xml.coverage.version | Should -Be '1'
		$files = @($xml.coverage.file)
		$files.Count | Should -Be 2
		$files[0].path | Should -Be 'a.ps1'
		$lines = @($files[0].lineToCover)
		($lines | ForEach-Object { '{0}={1}' -f $_.lineNumber, $_.covered }) | Should -Be @('1=true', '2=true', '3=false')
		$files[1].path | Should -Be 'empty.ps1'
		$files[1].SelectNodes('lineToCover').Count | Should -Be 0
	}

	It 'writes an empty report without any command' {
		# Act.
		$xml = [xml](ConvertTo-SonarCoverageReport -Root $script:root)

		# Assert.
		$xml.coverage.SelectNodes('file').Count | Should -Be 0
	}
}

Describe 'Invoke-PowerShellAnalysis' {
	BeforeAll {
		$script:analysisRoot = Join-Path $script:root 'analysis'
		New-Item -ItemType Directory -Force $script:analysisRoot | Out-Null
		Set-Content -LiteralPath (Join-Path $script:analysisRoot 'bad.ps1') -Value 'Write-Host "hi"'
		Set-Content -LiteralPath (Join-Path $script:analysisRoot 'good.ps1') -Value 'Write-Output "hi"'
	}

	It 'reports the findings and writes the SARIF and Sonar reports' {
		# Arrange.
		$output = Join-Path $script:analysisRoot 'out'

		# Act.
		$result = Invoke-PowerShellAnalysis -Root $script:analysisRoot -OutputFolder $output -InformationAction SilentlyContinue

		# Assert.
		$result.Errors | Should -Be 0
		$result.Warnings | Should -BeGreaterOrEqual 1
		$sarif = Get-Content -LiteralPath (Join-Path $output 'powershell-analysis.sarif') -Raw | ConvertFrom-Json
		$sarif.runs[0].results[0].ruleId | Should -Be 'PSAvoidUsingWriteHost'
		$issues = Get-Content -LiteralPath (Join-Path $output 'powershell-sonar-issues.json') -Raw | ConvertFrom-Json
		$issues.issues[0].primaryLocation.filePath | Should -Be 'bad.ps1'
	}

	It 'applies a settings file that excludes a rule' {
		# Arrange.
		$settings = Join-Path $script:analysisRoot 'PSScriptAnalyzerSettings.psd1'
		Set-Content -LiteralPath $settings -Value "@{ ExcludeRules = @('PSAvoidUsingWriteHost') }"
		$output = Join-Path $script:analysisRoot 'out2'

		# Act.
		$result = Invoke-PowerShellAnalysis -Root $script:analysisRoot -OutputFolder $output -SettingsPath $settings -InformationAction SilentlyContinue

		# Assert.
		$result.Warnings | Should -Be 0
	}
}

Describe 'Invoke-PowerShellTest' {
	It 'runs nothing and writes an empty coverage report without test files' {
		# Arrange.
		$empty = Join-Path $script:root 'notests'
		New-Item -ItemType Directory -Force $empty | Out-Null
		Set-Content -LiteralPath (Join-Path $empty 'a.ps1') -Value 'Write-Output 1'

		# Act.
		$result = Invoke-PowerShellTest -Root $empty -OutputFolder (Join-Path $empty 'out') -InformationAction SilentlyContinue

		# Assert.
		$result.Total | Should -Be 0
		$result.Failed | Should -Be 0
		([xml](Get-Content -LiteralPath (Join-Path $empty 'out/powershell-sonar-coverage.xml') -Raw)).coverage.SelectNodes('file').Count | Should -Be 0
	}
}

Describe 'Invoke-PowerShellTest with test files' {
	BeforeAll {
		$script:suite = Join-Path $script:root 'suite'
		New-Item -ItemType Directory -Force $script:suite | Out-Null
		Set-Content -LiteralPath (Join-Path $script:suite 'Get-Value.ps1') -Value 'function Get-Value { 42 }'
		$test = @'
BeforeAll { . (Join-Path $PSScriptRoot 'Get-Value.ps1') }
Describe 'Get-Value' {
	It 'returns 42' { Get-Value | Should -Be 42 }
	It 'is not 1' { Get-Value | Should -Not -Be 1 }
}
'@
		Set-Content -LiteralPath (Join-Path $script:suite 'Get-Value.Tests.ps1') -Value $test
	}

	It 'runs the tests and writes the results and the Sonar coverage of the scripts' {
		# Arrange.
		$output = Join-Path $script:suite 'out'

		# Act.
		$result = Invoke-PowerShellTest -Root $script:suite -OutputFolder $output -Verbosity None

		# Assert.
		$result.Total | Should -Be 2
		$result.Failed | Should -Be 0
		Test-Path (Join-Path $output 'powershell-test-results.xml') | Should -BeTrue
		Test-Path (Join-Path $output 'powershell-coverage-jacoco.xml') | Should -BeTrue
		$xml = [xml](Get-Content -LiteralPath (Join-Path $output 'powershell-sonar-coverage.xml') -Raw)
		$xml.coverage.file.path | Should -Be 'Get-Value.ps1'
		$xml.coverage.file.lineToCover.covered | Should -Be 'true'
	}

	It 'passes the check for a clean folder' {
		# Act and assert.
		{ Invoke-PowerShellCheck -Root $script:suite -OutputFolder (Join-Path $script:suite 'out2') -Verbosity None -InformationAction SilentlyContinue } | Should -Not -Throw
	}

	It 'fails the check for a script that does not parse' {
		# Arrange.
		$broken = Join-Path $script:root 'broken'
		New-Item -ItemType Directory -Force $broken | Out-Null
		Set-Content -LiteralPath (Join-Path $broken 'broken.ps1') -Value 'function {'

		# Act and assert.
		{ Invoke-PowerShellCheck -Root $broken -Verbosity None -InformationAction SilentlyContinue } | Should -Throw 'The PowerShell checks failed.'
	}
}

Describe 'Test-CheckFailed' {
	It 'is <Failed> for <Name>' -ForEach @(
		@{ Name = 'a clean run'; Errors = 0; Warnings = 0; TestsFailed = 0; FailOnWarning = $false; Failed = $false }
		@{ Name = 'warnings only'; Errors = 0; Warnings = 2; TestsFailed = 0; FailOnWarning = $false; Failed = $false }
		@{ Name = 'warnings with FailOnWarning'; Errors = 0; Warnings = 1; TestsFailed = 0; FailOnWarning = $true; Failed = $true }
		@{ Name = 'an analyzer error'; Errors = 1; Warnings = 0; TestsFailed = 0; FailOnWarning = $false; Failed = $true }
		@{ Name = 'a failed test'; Errors = 0; Warnings = 0; TestsFailed = 1; FailOnWarning = $false; Failed = $true }
	) {
		# Arrange.
		$analysis = [pscustomobject]@{ Errors = $Errors; Warnings = $Warnings }
		$test = [pscustomobject]@{ Total = 3; Failed = $TestsFailed }

		# Act.
		$result = Test-CheckFailed -Analysis $analysis -Test $test -FailOnWarning:$FailOnWarning

		# Assert.
		$result | Should -Be $Failed
	}
}
