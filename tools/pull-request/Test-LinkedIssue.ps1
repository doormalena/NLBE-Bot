<#
.SYNOPSIS
	Checks that a pull request is linked to an issue. Exit code 0 when it is or does not have to be, otherwise 1.

.DESCRIPTION
	The description must have at least one link to an existing issue of this repository: a closing keyword of GitHub, such
	as "Fixes #12", or "Related to #12". HTML comments and code don't count, because GitHub makes no link there either.

	A pull request that Dependabot opened and one with the label no-issue always pass.

	Used by .github/workflows/linked-issue.yml. The description, the labels and the author are read from the GitHub API and
	not from the event, so a run that is repeated or that starts late still judges the pull request as it is now.

.PARAMETER Repository
	The repository of the pull request, as owner/name.

.PARAMETER Number
	The number of the pull request.

.EXAMPLE
	./tools/pull-request/Test-LinkedIssue.ps1 -Repository doormalena/NLBE-Bot -Number 201

	Works without a token; set GH_TOKEN to use one.
#>
#Requires -Version 7.0
[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSReviewUnusedParameter', '', Justification = 'Used by the functions of this script.')]
[CmdletBinding()]
param(
	[Parameter(Mandatory)] [string] $Repository,
	[Parameter(Mandatory)] [int] $Number
)

$ErrorActionPreference = 'Stop'

$script:ExemptAuthor = 'dependabot[bot]'
$script:ExemptLabel = 'no-issue'

function Write-Step {
	param([string] $Message)
	Write-Information $Message -InformationAction Continue
}

function Get-GitHubResource {
	<# Reads from the GitHub API, below the repository. Returns nothing when it does not exist (404) or was deleted (410). #>
	param([string] $Path)
	$headers = @{ Accept = 'application/vnd.github+json'; 'X-GitHub-Api-Version' = '2022-11-28'; 'User-Agent' = 'NLBE-Bot-LinkedIssue' }
	if ($env:GH_TOKEN) { $headers.Authorization = "Bearer $env:GH_TOKEN" }
	try {
		return Invoke-RestMethod -Uri "https://api.github.com/repos/$Repository/$Path" -TimeoutSec 30 -Headers $headers
	}
	catch [Microsoft.PowerShell.Commands.HttpResponseException] {
		$status = [int] $_.Exception.Response.StatusCode
		if ($status -in 404, 410) { return }
		throw "HTTP $status"
	}
}

function Get-LinkedNumber {
	<# The numbers after "Fixes", "Related to" and so on in a description, each once. #>
	param([string] $Description)
	# What starts first counts: a comment mark in code is code, and code in a comment is a comment. A line break takes the
	# place of the text, so the words around it don't become a link.
	$text = $Description -replace '(?s)<!--.*?(?:-->|\z)|```.*?(?:```|\z)|`[^`\r\n]+`', "`n"
	$pattern = '(?i)(?<![\w-])(?:close[sd]?|fix(?:es|ed)?|resolve[sd]?|related[ \t]+to):?[ \t]+#(?<number>[0-9]+)\b'
	return [regex]::Matches($text, $pattern) | ForEach-Object { $_.Groups['number'].Value } | Select-Object -Unique
}

function Get-LinkProblem {
	<# Why a number is not an issue of this repository. Returns nothing when it is one. #>
	param([string] $IssueNumber)
	$issue = Get-GitHubResource "issues/$IssueNumber"
	# GitHub answers with the new issue when it was moved to another repository.
	if (-not $issue -or $issue.repository_url -notlike "*/repos/$Repository") { return "#$IssueNumber does not exist in this repository." }
	# The API for issues also returns pull requests.
	if ($issue.PSObject.Properties['pull_request']) { return "#$IssueNumber is a pull request, not an issue." }
}

function Write-Failure {
	<# Shows an error on the pull request. GitHub reads one line, with %0A for a line break. #>
	param([string[]] $Lines)
	$text = ($Lines -join "`n").Replace('%', '%25').Replace("`r", '%0D').Replace("`n", '%0A')
	Write-Step "::error title=Linked issue::$text"
}

function Invoke-LinkedIssueCheck {
	<# Checks the pull request, says why it passes or fails and returns the exit code. #>
	try {
		$pullRequest = Get-GitHubResource "pulls/$Number"
		if (-not $pullRequest) { throw 'HTTP 404' }
	}
	catch {
		Write-Failure "GitHub did not return pull request #$Number ($($_.Exception.Message)). Run the check again."
		return 1
	}

	if ($pullRequest.user.login -eq $script:ExemptAuthor) {
		Write-Step 'Passed: a pull request of Dependabot needs no issue.'
		return 0
	}
	if ($pullRequest.labels.name -contains $script:ExemptLabel) {
		Write-Step "Passed: the pull request has the label $script:ExemptLabel."
		return 0
	}

	$problems = @()
	$failures = @()
	foreach ($issueNumber in Get-LinkedNumber $pullRequest.body) {
		try {
			$problem = Get-LinkProblem $issueNumber
			if (-not $problem) {
				Write-Step "Passed: the pull request is linked to issue #$issueNumber."
				return 0
			}
			$problems += $problem
		}
		catch {
			$failures += "GitHub did not return #$issueNumber ($($_.Exception.Message))."
		}
	}

	# Without an answer it is not known whether the link is right, so don't blame the description.
	if ($failures) {
		Write-Failure ($failures + 'Run the check again.')
		return 1
	}
	if (-not $problems) { $problems = @('The description has no link to an issue.') }
	Write-Failure ($problems + @(
			'Add one of these to the description of the pull request, with the number of an issue in this repository:'
			'- "Fixes #12" (or "Closes", "Resolves") when the pull request solves the issue;'
			'- "Related to #12" when it solves only a part of it.'
			"Is there deliberately no issue? Then a maintainer can add the label $script:ExemptLabel."
		))
	return 1
}

# Dot-sourcing the script (the tests) only defines the functions.
if ($MyInvocation.InvocationName -ne '.') { exit (Invoke-LinkedIssueCheck) }
