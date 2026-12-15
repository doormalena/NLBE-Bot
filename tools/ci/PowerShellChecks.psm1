<#
.SYNOPSIS
	Checks every PowerShell file in the repository: PSScriptAnalyzer, Pester tests and the reports for GitHub and SonarCloud.

.DESCRIPTION
	Used by CI (.github/workflows/dotnet.yml and powershell.yml) and locally, so both do the same:

		Import-Module ./tools/ci/PowerShellChecks.psm1 -Force
		Invoke-PowerShellCheck

	Needs the modules Pester 5 and PSScriptAnalyzer (see README.md for the install commands).
#>

Set-StrictMode -Version Latest

# Folders that never hold the repository's own scripts.
$script:ExcludedFolders = @('.git', '.claude', '.vs', 'bin', 'obj', 'node_modules', 'TestResults')

function Get-PowerShellFile {
	<#
	.SYNOPSIS
		Finds the PowerShell files below a folder: scripts, modules and test files.
	#>
	[CmdletBinding()]
	[OutputType([System.IO.FileInfo])]
	param(
		[Parameter(Mandatory)] [string] $Root,
		# Only the *.Tests.ps1 files.
		[switch] $TestsOnly,
		# Everything except the *.Tests.ps1 files.
		[switch] $ExcludeTests
	)

	$rootPath = (Resolve-Path -LiteralPath $Root).ProviderPath
	$files = Get-ChildItem -LiteralPath $rootPath -Recurse -File -Include '*.ps1', '*.psm1' | Where-Object {
		$relative = [System.IO.Path]::GetRelativePath($rootPath, $_.DirectoryName)
		-not ($relative -split '[\\/]' | Where-Object { $script:ExcludedFolders -contains $_ })
	}

	if ($TestsOnly) {
		$files = $files | Where-Object Name -Like '*.Tests.ps1'
	}
	if ($ExcludeTests) {
		$files = $files | Where-Object Name -NotLike '*.Tests.ps1'
	}
	$files | Sort-Object FullName
}

function Get-RelativePath {
	[CmdletBinding()]
	[OutputType([string])]
	param(
		[Parameter(Mandatory)] [string] $Root,
		[Parameter(Mandatory)] [string] $Path
	)

	[System.IO.Path]::GetRelativePath($Root, $Path).Replace('\', '/')
}

function Get-DiagnosticRange {
	# PSScriptAnalyzer records have Line and Column, and the rest of the range in Extent.
	[CmdletBinding()]
	[OutputType([pscustomobject])]
	param([Parameter(Mandatory)] [object] $Diagnostic)

	function Get-Number([object] $Source, [string] $Name) {
		$property = if ($null -ne $Source) { $Source.PSObject.Properties[$Name] }
		if ($property -and $null -ne $property.Value) { [int]$property.Value } else { 0 }
	}

	$extent = $Diagnostic.PSObject.Properties['Extent']
	$extent = if ($extent) { $extent.Value }
	$line = Get-Number $Diagnostic 'Line'
	$column = Get-Number $Diagnostic 'Column'
	$endLine = Get-Number $Diagnostic 'EndLine'
	$endColumn = Get-Number $Diagnostic 'EndColumn'
	if ($endLine -eq 0) { $endLine = Get-Number $extent 'EndLineNumber' }
	if ($endColumn -eq 0) { $endColumn = Get-Number $extent 'EndColumnNumber' }
	if ($line -eq 0) { $line = Get-Number $extent 'StartLineNumber' }
	if ($column -eq 0) { $column = Get-Number $extent 'StartColumnNumber' }

	[pscustomobject]@{ Line = $line; Column = $column; EndLine = $endLine; EndColumn = $endColumn }
}

function ConvertTo-SarifReport {
	<#
	.SYNOPSIS
		Turns PSScriptAnalyzer records into a SARIF 2.1.0 document (GitHub code scanning).
	#>
	[CmdletBinding()]
	[OutputType([string])]
	param(
		[AllowEmptyCollection()] [object[]] $Diagnostic = @(),
		[Parameter(Mandatory)] [string] $Root,
		[string] $ToolVersion = ''
	)

	$rules = @{}
	$results = foreach ($item in $Diagnostic) {
		$level = if ($item.Severity -eq 'Warning') { 'warning' } else { 'error' }
		$rules[$item.RuleName] = $level

		$range = Get-DiagnosticRange $item
		$region = [ordered]@{ startLine = [math]::Max(1, $range.Line) }
		if ($range.Column -gt 0) { $region.startColumn = $range.Column }
		if ($range.EndLine -gt 0) { $region.endLine = $range.EndLine }
		if ($range.EndColumn -gt 0) { $region.endColumn = $range.EndColumn }

		[ordered]@{
			ruleId    = $item.RuleName
			level     = $level
			message   = @{ text = $item.Message }
			locations = @(@{
					physicalLocation = [ordered]@{
						artifactLocation = @{ uri = Get-RelativePath -Root $Root -Path $item.ScriptPath }
						region           = $region
					}
				})
		}
	}

	$ruleList = foreach ($name in ($rules.Keys | Sort-Object)) {
		[ordered]@{ id = $name; name = $name; defaultConfiguration = @{ level = $rules[$name] } }
	}

	$driver = [ordered]@{
		name           = 'PSScriptAnalyzer'
		informationUri = 'https://github.com/PowerShell/PSScriptAnalyzer'
		rules          = @($ruleList)
	}
	if ($ToolVersion) { $driver.version = $ToolVersion }

	[ordered]@{
		'$schema' = 'https://json.schemastore.org/sarif-2.1.0.json'
		version   = '2.1.0'
		runs      = @([ordered]@{ tool = @{ driver = $driver }; results = @($results) })
	} | ConvertTo-Json -Depth 20
}

function ConvertTo-SonarIssueReport {
	<#
	.SYNOPSIS
		Turns PSScriptAnalyzer records into SonarQube's generic external issues format (sonar.externalIssuesReportPaths).
	#>
	[CmdletBinding()]
	[OutputType([string])]
	param(
		[AllowEmptyCollection()] [object[]] $Diagnostic = @(),
		[Parameter(Mandatory)] [string] $Root
	)

	$issues = foreach ($item in $Diagnostic) {
		$position = Get-DiagnosticRange $item
		$line = [math]::Max(1, $position.Line)
		$range = [ordered]@{ startLine = $line }
		if ($position.EndLine -gt 0) { $range.endLine = $position.EndLine }
		if ($position.Column -gt 0 -and $position.EndColumn -gt 0 -and ($position.EndLine -le 0 -or $position.EndLine -eq $line)) {
			# Sonar wants the start column to be smaller than the end column, and 0-based.
			$range.startColumn = $position.Column - 1
			$range.endColumn = [math]::Max($position.EndColumn - 1, $position.Column)
		}

		[ordered]@{
			engineId        = 'PSScriptAnalyzer'
			ruleId          = $item.RuleName
			severity        = if ($item.Severity -eq 'Warning') { 'MINOR' } else { 'MAJOR' }
			type            = 'CODE_SMELL'
			primaryLocation = [ordered]@{
				message   = $item.Message
				filePath  = Get-RelativePath -Root $Root -Path $item.ScriptPath
				textRange = $range
			}
		}
	}

	[ordered]@{ issues = @($issues) } | ConvertTo-Json -Depth 20
}

function ConvertTo-SonarCoverageReport {
	<#
	.SYNOPSIS
		Turns Pester's executed and missed commands into SonarQube's generic test coverage format (sonar.coverageReportPaths).
	#>
	[CmdletBinding()]
	[OutputType([string])]
	param(
		[AllowEmptyCollection()] [object[]] $Executed = @(),
		[AllowEmptyCollection()] [object[]] $Missed = @(),
		[Parameter(Mandatory)] [string] $Root,
		# Files without any command (an empty script) still appear in the report.
		[AllowEmptyCollection()] [string[]] $File = @()
	)

	# A line is covered when at least one of its commands ran.
	$lines = @{}
	foreach ($command in $Missed) {
		$key = $command.File
		if (-not $lines.ContainsKey($key)) { $lines[$key] = @{} }
		if (-not $lines[$key].ContainsKey([int]$command.Line)) { $lines[$key][[int]$command.Line] = $false }
	}
	foreach ($command in $Executed) {
		$key = $command.File
		if (-not $lines.ContainsKey($key)) { $lines[$key] = @{} }
		$lines[$key][[int]$command.Line] = $true
	}
	foreach ($path in $File) {
		if (-not $lines.ContainsKey($path)) { $lines[$path] = @{} }
	}

	$settings = [System.Xml.XmlWriterSettings]::new()
	$settings.Indent = $true
	$settings.OmitXmlDeclaration = $true
	$builder = [System.Text.StringBuilder]::new()
	$writer = [System.Xml.XmlWriter]::Create($builder, $settings)
	$writer.WriteStartElement('coverage')
	$writer.WriteAttributeString('version', '1')
	foreach ($path in ($lines.Keys | Sort-Object)) {
		$writer.WriteStartElement('file')
		$writer.WriteAttributeString('path', (Get-RelativePath -Root $Root -Path $path))
		foreach ($number in ($lines[$path].Keys | Sort-Object)) {
			$writer.WriteStartElement('lineToCover')
			$writer.WriteAttributeString('lineNumber', [string]$number)
			$writer.WriteAttributeString('covered', ([string]$lines[$path][$number]).ToLowerInvariant())
			$writer.WriteEndElement()
		}
		$writer.WriteEndElement()
	}
	$writer.WriteEndElement()
	$writer.Flush()
	$writer.Close()
	$builder.ToString()
}

function Invoke-PowerShellAnalysis {
	<#
	.SYNOPSIS
		Runs PSScriptAnalyzer on all PowerShell files and writes powershell-analysis.sarif and powershell-sonar-issues.json.

	.OUTPUTS
		The number of errors and warnings found.
	#>
	[CmdletBinding()]
	[OutputType([pscustomobject])]
	param(
		[Parameter(Mandatory)] [string] $Root,
		[Parameter(Mandatory)] [string] $OutputFolder,
		[string] $SettingsPath
	)

	Import-Module PSScriptAnalyzer -ErrorAction Stop
	$rootPath = (Resolve-Path -LiteralPath $Root).ProviderPath
	if (-not $SettingsPath) { $SettingsPath = Join-Path $rootPath 'PSScriptAnalyzerSettings.psd1' }
	New-Item -ItemType Directory -Force $OutputFolder | Out-Null

	$diagnostics = @()
	foreach ($file in Get-PowerShellFile -Root $rootPath) {
		$arguments = @{ Path = $file.FullName; Severity = @('ParseError', 'Error', 'Warning') }
		if (Test-Path -LiteralPath $SettingsPath) { $arguments.Settings = $SettingsPath }
		$diagnostics += @(Invoke-ScriptAnalyzer @arguments)
	}

	$version = (Get-Module PSScriptAnalyzer).Version.ToString()
	ConvertTo-SarifReport -Diagnostic $diagnostics -Root $rootPath -ToolVersion $version |
		Set-Content -LiteralPath (Join-Path $OutputFolder 'powershell-analysis.sarif') -Encoding utf8
	ConvertTo-SonarIssueReport -Diagnostic $diagnostics -Root $rootPath |
		Set-Content -LiteralPath (Join-Path $OutputFolder 'powershell-sonar-issues.json') -Encoding utf8

	foreach ($item in $diagnostics) {
		Write-Information ('{0}: {1}:{2} {3} {4}' -f $item.Severity, (Get-RelativePath -Root $rootPath -Path $item.ScriptPath), $item.Line, $item.RuleName, $item.Message) -InformationAction Continue
	}

	[pscustomobject]@{
		Errors   = @($diagnostics | Where-Object Severity -NE 'Warning').Count
		Warnings = @($diagnostics | Where-Object Severity -EQ 'Warning').Count
	}
}

function Invoke-PowerShellTest {
	<#
	.SYNOPSIS
		Runs every *.Tests.ps1 with Pester and writes the test results (JUnit), the coverage (JaCoCo) and the Sonar coverage report.

	.OUTPUTS
		The number of tests run and failed. Without any test file nothing runs and the Sonar coverage report is empty.
	#>
	[CmdletBinding()]
	[OutputType([pscustomobject])]
	param(
		[Parameter(Mandatory)] [string] $Root,
		[Parameter(Mandatory)] [string] $OutputFolder,
		[ValidateSet('None', 'Normal', 'Detailed', 'Diagnostic')] [string] $Verbosity = 'Normal'
	)

	if (-not (Get-Module Pester)) {
		# Pester 6 has a different configuration; use the newest Pester 5.
		$pester = Get-Module -ListAvailable Pester | Where-Object { $_.Version.Major -eq 5 } | Sort-Object Version -Descending | Select-Object -First 1
		if (-not $pester) { throw 'Pester 5 is not installed. See README.md.' }
		Import-Module $pester.Path -Global -ErrorAction Stop
	}
	$rootPath = (Resolve-Path -LiteralPath $Root).ProviderPath
	New-Item -ItemType Directory -Force $OutputFolder | Out-Null
	$sonarPath = Join-Path $OutputFolder 'powershell-sonar-coverage.xml'

	$tests = @(Get-PowerShellFile -Root $rootPath -TestsOnly)
	if ($tests.Count -eq 0) {
		Write-Information 'No *.Tests.ps1 files found, no tests to run.' -InformationAction Continue
		ConvertTo-SonarCoverageReport -Root $rootPath | Set-Content -LiteralPath $sonarPath -Encoding utf8
		return [pscustomobject]@{ Total = 0; Failed = 0 }
	}

	$sources = @(Get-PowerShellFile -Root $rootPath -ExcludeTests | ForEach-Object FullName)
	$configuration = New-PesterConfiguration
	$configuration.Run.Path = @($tests | ForEach-Object FullName)
	$configuration.Run.PassThru = $true
	$configuration.Output.Verbosity = $Verbosity
	$configuration.TestResult.Enabled = $true
	$configuration.TestResult.OutputFormat = 'JUnitXml'
	$configuration.TestResult.OutputPath = Join-Path $OutputFolder 'powershell-test-results.xml'
	$configuration.CodeCoverage.Enabled = $true
	$configuration.CodeCoverage.Path = $sources
	$configuration.CodeCoverage.OutputFormat = 'JaCoCo'
	$configuration.CodeCoverage.OutputPath = Join-Path $OutputFolder 'powershell-coverage-jacoco.xml'

	$result = Invoke-Pester -Configuration $configuration
	$coverage = $result.CodeCoverage
	ConvertTo-SonarCoverageReport -Executed @($coverage.CommandsExecuted) -Missed @($coverage.CommandsMissed) -Root $rootPath -File $sources |
		Set-Content -LiteralPath $sonarPath -Encoding utf8

	[pscustomobject]@{ Total = $result.TotalCount; Failed = $result.FailedCount + $result.FailedBlocksCount + $result.FailedContainersCount }
}

function Test-CheckFailed {
	<#
	.SYNOPSIS
		Whether the analysis and test results should fail the build: an analyzer error or a failed test, and a warning with FailOnWarning.
	#>
	[CmdletBinding()]
	[OutputType([bool])]
	param(
		[Parameter(Mandatory)] [pscustomobject] $Analysis,
		[Parameter(Mandatory)] [pscustomobject] $Test,
		[switch] $FailOnWarning
	)

	$Analysis.Errors -gt 0 -or $Test.Failed -gt 0 -or ($FailOnWarning -and $Analysis.Warnings -gt 0)
}

function Invoke-PowerShellCheck {
	<#
	.SYNOPSIS
		Runs PSScriptAnalyzer and the Pester tests, writes all reports to the output folder and fails on an error or a failed test.

	.PARAMETER Root
		The repository folder; all *.ps1 and *.psm1 files below it are checked.

	.PARAMETER OutputFolder
		Where the reports go (SARIF, Sonar issues and coverage, JUnit, JaCoCo).

	.PARAMETER FailOnWarning
		Also fail when PSScriptAnalyzer reports a warning (by default only errors fail the run).
	#>
	[CmdletBinding()]
	param(
		[string] $Root = (Get-Location).ProviderPath,
		[string] $OutputFolder = (Join-Path $Root 'powershell-reports'),
		[switch] $FailOnWarning,
		[ValidateSet('None', 'Normal', 'Detailed', 'Diagnostic')] [string] $Verbosity = 'Normal'
	)

	$analysis = Invoke-PowerShellAnalysis -Root $Root -OutputFolder $OutputFolder
	$tests = Invoke-PowerShellTest -Root $Root -OutputFolder $OutputFolder -Verbosity $Verbosity

	Write-Information ('PSScriptAnalyzer: {0} errors, {1} warnings. Pester: {2} tests, {3} failed.' -f $analysis.Errors, $analysis.Warnings, $tests.Total, $tests.Failed) -InformationAction Continue

	if (Test-CheckFailed -Analysis $analysis -Test $tests -FailOnWarning:$FailOnWarning) {
		throw 'The PowerShell checks failed.'
	}
}

Export-ModuleMember -Function Get-PowerShellFile, ConvertTo-SarifReport, ConvertTo-SonarIssueReport, ConvertTo-SonarCoverageReport, Invoke-PowerShellAnalysis, Invoke-PowerShellTest, Invoke-PowerShellCheck, Test-CheckFailed
