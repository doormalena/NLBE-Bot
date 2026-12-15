<#
.SYNOPSIS
	Runs the Pester tests of the scripts in tools/ (Pester 5 or later, PowerShell 7, Windows or Linux).

.DESCRIPTION
	Plain run: the same as `Invoke-Pester tools -Output Detailed`. With -CoverageFile the code coverage
	of the testable logic (the *.Functions.ps1 files, which hold no Windows-only calls) is also written there as JaCoCo XML.

.PARAMETER CoverageFile
	Where to write the JaCoCo coverage report. Without it no coverage is measured.

.PARAMETER Output
	The Pester output verbosity. Default Detailed.
#>
[CmdletBinding()]
param(
	[string] $CoverageFile,
	[ValidateSet('None', 'Normal', 'Detailed', 'Diagnostic', 'Minimal')] [string] $Output = 'Detailed'
)

$ErrorActionPreference = 'Stop'
Import-Module Pester -MinimumVersion 5.0.0

$configuration = New-PesterConfiguration
$configuration.Run.Path = $PSScriptRoot
$configuration.Run.Exit = $true
$configuration.Output.Verbosity = $Output
if ($CoverageFile) {
	$configuration.CodeCoverage.Enabled = $true
	$configuration.CodeCoverage.Path = @(Get-ChildItem -Path $PSScriptRoot -Recurse -Filter '*.ps1' |
			Where-Object { $_.Name -like '*.Functions.ps1' } |
			ForEach-Object FullName)
	$configuration.CodeCoverage.OutputFormat = 'JaCoCo'
	$configuration.CodeCoverage.OutputPath = $CoverageFile
}
Invoke-Pester -Configuration $configuration
