<#
.SYNOPSIS
	Cancels the older runs of the Release workflow that still wait for approval, after a newer version is published.

.DESCRIPTION
	Run by the cancel-older job of release.yml. A run is only cancelled when it waits for approval on main, its commit has
	its version tag, and that version is lower than the published one. Newer runs, runs that are still building or tagging,
	and runs of other workflows are left alone, so publishing an older version on purpose cancels nothing newer.

	The release is already published when this runs, so a problem never fails the job: it is reported as a warning, with the
	runs that are left. Needs the GitHub CLI (gh) with a token in GH_TOKEN that has actions: write and contents: read.

.PARAMETER Repository
	The repository, as owner/name.

.PARAMETER PublishedVersion
	The version that was published, for example 3.10.0.

.PARAMETER SummaryFile
	The file the result is added to as Markdown (GITHUB_STEP_SUMMARY). Optional.
#>
[CmdletBinding()]
param(
	[Parameter(Mandatory)] [string] $Repository,
	[Parameter(Mandatory)] [string] $PublishedVersion,
	[string] $SummaryFile = ''
)

$ErrorActionPreference = 'Stop'

function Invoke-Gh {
	<# Runs gh and returns its output lines, its error text and its exit code. #>
	param([string[]] $Arguments)
	$lines = @(& gh @Arguments 2>&1)
	return [pscustomobject]@{
		ExitCode = $LASTEXITCODE
		Output   = @($lines | Where-Object { $_ -isnot [Management.Automation.ErrorRecord] })
		Error    = ($lines | Where-Object { $_ -is [Management.Automation.ErrorRecord] }) -join ' '
	}
}

function Wait-BeforeNextRun {
	<# GitHub asks for a second between requests that change something. #>
	Start-Sleep -Seconds 1
}

function Get-GitHubItem {
	<# Reads every page of a GitHub API list; the jq filter writes one JSON object per line. #>
	param([string] $Path, [string] $Filter)
	$result = Invoke-Gh @('api', '--paginate', $Path, '--jq', $Filter)
	if ($result.ExitCode -ne 0) { throw "Reading $Path failed: $($result.Error)" }
	return @($result.Output | Where-Object { $_ } | ConvertFrom-Json)
}

function Select-OlderRun {
	<#
		Returns the id and version of each run that may be cancelled, the oldest version first.
		Run: id, status, event, head_branch, head_sha and path, like the GitHub API. Tag: ref and sha (the tagged commit).
	#>
	param([object[]] $Run, [object[]] $Tag, [string] $PublishedVersion)
	if ($PublishedVersion -notmatch '^\d+\.\d+\.\d+$') { throw "The published version '$PublishedVersion' is not a version." }
	$published = [version] $PublishedVersion

	$versions = @{}
	foreach ($item in $Tag) {
		if ($item.ref -notmatch '^refs/tags/v(?<version>\d+\.\d+\.\d+)$') { continue }
		$version = [version] $Matches['version']
		if (-not $versions.ContainsKey($item.sha) -or $versions[$item.sha] -lt $version) { $versions[$item.sha] = $version }
	}

	return $Run |
		Where-Object { $_.status -eq 'waiting' -and $_.event -ne 'pull_request' -and $_.head_branch -eq 'main' -and $_.path -eq '.github/workflows/release.yml' } |
		Where-Object { $versions.ContainsKey($_.head_sha) -and $versions[$_.head_sha] -lt $published } |
		ForEach-Object { [pscustomobject]@{ Id = $_.id; Version = $versions[$_.head_sha] } } |
		Sort-Object Version
}

function Stop-WaitingRun {
	<# Cancels one run if it still waits. Returns Result (Cancelled, Skipped or Left) and Detail (the status or the error). #>
	[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSUseShouldProcessForStateChangingFunctions', '', Justification = 'Runs unattended in the release workflow.')]
	param([string] $Repository, [long] $Id)
	$path = "repos/$Repository/actions/runs/$Id"
	# The run may have been approved since the list was read; its release must not be interrupted.
	$status = Invoke-Gh @('api', $path, '--jq', '.status')
	if ($status.ExitCode -ne 0) { return [pscustomobject]@{ Result = 'Left'; Detail = $status.Error } }
	if ("$($status.Output)" -ne 'waiting') { return [pscustomobject]@{ Result = 'Skipped'; Detail = "$($status.Output)" } }

	$cancel = Invoke-Gh @('api', '--method', 'POST', "$path/cancel")
	if ($cancel.ExitCode -ne 0) { return [pscustomobject]@{ Result = 'Left'; Detail = $cancel.Error } }
	return [pscustomobject]@{ Result = 'Cancelled'; Detail = '' }
}

function Write-Summary {
	<# Writes a line to the log, and to the summary of the run when there is one. #>
	param([string] $Text, [string] $File)
	Write-Output $Text
	if ($File) { Add-Content -LiteralPath $File -Value $Text -Encoding utf8 }
}

function Write-WarningAnnotation {
	<# A warning on the page of the run; an annotation is one line. #>
	param([string] $Text)
	Write-Output "::warning title=Older releases::$($Text -replace '\s+', ' ')"
}

function Invoke-Main {
	param([string] $Repository, [string] $PublishedVersion, [string] $SummaryFile)
	try {
		$runs = Get-GitHubItem "repos/$Repository/actions/workflows/release.yml/runs?branch=main&status=waiting&per_page=100" '.workflow_runs[] | {id, status, event, head_branch, head_sha, path}'
		$tags = Get-GitHubItem "repos/$Repository/git/matching-refs/tags/v" '.[] | {ref, sha: .object.sha}'
		$older = @(Select-OlderRun -Run $runs -Tag $tags -PublishedVersion $PublishedVersion)
		if ($older.Count -eq 0) {
			Write-Summary "No older release than v$PublishedVersion waits for approval." $SummaryFile
			return
		}

		$cancelled = 0
		$left = @()
		foreach ($run in $older) {
			$outcome = Stop-WaitingRun -Repository $Repository -Id $run.Id
			$url = "https://github.com/$Repository/actions/runs/$($run.Id)"
			switch ($outcome.Result) {
				'Cancelled' { $cancelled++; Write-Output "Cancelled v$($run.Version): $url" }
				'Skipped' { Write-Output "v$($run.Version) no longer waits for approval ($($outcome.Detail)): $url" }
				'Left' {
					$left += "- [v$($run.Version)]($url)"
					Write-WarningAnnotation "v$($run.Version) could not be cancelled: $url ($($outcome.Detail))"
				}
			}
			Wait-BeforeNextRun
		}
		Write-Summary "Cancelled $cancelled of $($older.Count) older releases that waited for approval, after v$PublishedVersion was published." $SummaryFile
		if ($left) { Write-Summary "Not cancelled, still waiting for approval:`n`n$($left -join "`n")" $SummaryFile }
	}
	catch {
		# The release itself is published: report the problem without failing the job.
		Write-WarningAnnotation "The older releases that wait for approval were not all cancelled: $($_.Exception.Message)"
	}
}

# The tests dot-source this file to reach the functions; only a real run cancels anything.
if ($MyInvocation.InvocationName -ne '.') {
	Invoke-Main -Repository $Repository -PublishedVersion $PublishedVersion -SummaryFile $SummaryFile
	# GitHub Actions ends a pwsh step with the exit code of the last program, which can be a gh call that failed.
	exit 0
}
