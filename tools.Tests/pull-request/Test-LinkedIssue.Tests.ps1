#Requires -Modules @{ ModuleName = 'Pester'; ModuleVersion = '5.0.0' }
# Tests of Test-LinkedIssue.ps1, the check in linked-issue.yml that a pull request is linked to an issue. The GitHub API
# is mocked: issue 12 and 13 exist, 20 is a pull request, 30 moved to another repository, 40 was deleted, 50 gives a
# server error, 60 can't be reached and every other number does not exist.

[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSReviewUnusedParameter', '', Justification = 'Mocks.')]
[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSUseShouldProcessForStateChangingFunctions', '', Justification = 'Helpers of the tests.')]
param()

BeforeAll {
	. (Join-Path $PSScriptRoot '../../tools/pull-request/Test-LinkedIssue.ps1') -Repository 'owner/repo' -Number 99

	function New-HttpFailure {
		<# What Invoke-RestMethod throws for an HTTP error. #>
		param([int] $Status)
		$response = [Net.Http.HttpResponseMessage]::new([Net.HttpStatusCode] $Status)
		return [Microsoft.PowerShell.Commands.HttpResponseException]::new("Response status code does not indicate success: $Status.", $response)
	}

	function New-IssueResponse {
		param([int] $Number, [string] $Repository = 'owner/repo')
		return [pscustomobject]@{ number = $Number; repository_url = "https://api.github.com/repos/$Repository" }
	}
}

Describe 'Test-LinkedIssue' {
	BeforeEach {
		$script:PullRequest = [pscustomobject]@{ body = ''; user = [pscustomobject]@{ login = 'member' }; labels = @() }
		$script:PullRequestStatus = 200
		$script:Messages = [Collections.Generic.List[string]]::new()
		$script:Requests = [Collections.Generic.List[string]]::new()

		Mock Write-Step { $script:Messages.Add($Message) }
		Mock Invoke-RestMethod {
			$script:Requests.Add("$Uri")
			switch -Regex ("$Uri") {
				'/pulls/99$' {
					if ($script:PullRequestStatus -ne 200) { throw (New-HttpFailure $script:PullRequestStatus) }
					return $script:PullRequest
				}
				'/issues/(12|13)$' { return New-IssueResponse ([int] $Matches[1]) }
				'/issues/20$' { return New-IssueResponse 20 | Add-Member pull_request ([pscustomobject]@{ url = 'x' }) -PassThru }
				'/issues/30$' { return New-IssueResponse 3 'owner/other' }
				'/issues/40$' { throw (New-HttpFailure 410) }
				'/issues/50$' { throw (New-HttpFailure 503) }
				'/issues/60$' { throw 'No such host is known.' }
				default { throw (New-HttpFailure 404) }
			}
		}
	}

	It 'passes for "<Body>"' -ForEach @(
		'close', 'closes', 'closed', 'fix', 'fixes', 'fixed', 'resolve', 'resolves', 'resolved', 'Related to' |
			ForEach-Object { @{ Body = "$_ #12" } }
		@{ Body = 'Fixes: #12' }
		@{ Body = 'Related to: #12' }
		@{ Body = 'FIXES #12' }
		@{ Body = 'related TO #12' }
		@{ Body = 'Text before, fixes #12.' }
		@{ Body = '- Fixes #12, with text after' }
		@{ Body = '(fixes #12)' }
	) {
		$script:PullRequest.body = $Body

		Invoke-LinkedIssueCheck | Should -Be 0

		$script:Messages -join "`n" | Should -BeLike '*issue #12*'
	}

	It 'fails without a link for <Name>' -ForEach @(
		@{ Name = 'an empty description'; Body = '' }
		@{ Name = 'no description'; Body = $null }
		@{ Name = 'a bare "Fixes #"'; Body = 'Fixes #' }
		@{ Name = 'a number on the line after "Fixes"'; Body = "Fixes`n#12" }
		@{ Name = 'a number without a keyword'; Body = 'See #12' }
		@{ Name = 'a keyword without a number sign'; Body = 'Fixes 12' }
		@{ Name = 'a keyword inside a word'; Body = 'prefixes #12' }
		@{ Name = '"unrelated to"'; Body = 'Unrelated to #12' }
		@{ Name = 'a keyword at the end of a word with a hyphen'; Body = 'hot-fix #12' }
		@{ Name = 'a number that runs on into text'; Body = 'Fixes #12abc' }
		@{ Name = 'another repository'; Body = 'Fixes other/repo#12' }
		@{ Name = 'the address of an issue in another repository'; Body = 'Fixes https://github.com/other/repo/issues/12' }
		@{ Name = 'an HTML comment'; Body = '<!-- Fixes #12 -->' }
		@{ Name = 'an HTML comment of several lines'; Body = "Text`n<!-- Or`nFixes #12`n-->`nText" }
		@{ Name = 'an HTML comment that is not closed'; Body = "Text`n<!-- Or`nFixes #12" }
		@{ Name = 'inline code'; Body = 'Write `Fixes #12` in the description.' }
		@{ Name = 'a code block'; Body = "``````text`nFixes #12`n``````" }
	) {
		$script:PullRequest.body = $Body

		Invoke-LinkedIssueCheck | Should -Be 1

		$script:Messages -join "`n" | Should -BeLike '*no link to an issue*'
		$script:Requests | Should -HaveCount 1 -Because 'there is no number to look up'
	}

	It 'passes for a link <Name>' -ForEach @(
		@{ Name = 'after a comment'; Body = "<!-- Fixes #404 -->`nFixes #12" }
		@{ Name = 'between two comments'; Body = '<!-- a --> Fixes #12 <!-- b -->' }
		@{ Name = 'after a comment mark in inline code'; Body = "Strips ``<!--`` first.`nFixes #12" }
		@{ Name = 'on a line with CRLF line endings'; Body = "## Summary`r`n`r`nText`r`n`r`nFixes #12`r`n<!-- Or -->`r`n" }
	) {
		$script:PullRequest.body = $Body

		Invoke-LinkedIssueCheck | Should -Be 0
	}

	It 'fails when #<Issue> <Reason>' -ForEach @(
		@{ Issue = 404; Reason = 'does not exist' }
		@{ Issue = 40; Reason = 'does not exist' }
		@{ Issue = 30; Reason = 'does not exist' }
		@{ Issue = 20; Reason = 'is a pull request' }
	) {
		$script:PullRequest.body = "Fixes #$Issue"

		Invoke-LinkedIssueCheck | Should -Be 1

		$script:Messages -join "`n" | Should -BeLike "*#$Issue $Reason*"
	}

	It 'names the accepted forms and the label when it fails' {
		Invoke-LinkedIssueCheck | Should -Be 1

		$text = $script:Messages -join "`n"
		$text | Should -BeLike '::error*'
		foreach ($expected in 'Fixes #12', 'Closes', 'Resolves', 'Related to #12', 'no-issue') { $text | Should -BeLike "*$expected*" }
	}

	It 'passes when one of several links is valid: "<Body>"' -ForEach @(
		@{ Body = 'Fixes #404, related to #13' }
		@{ Body = "Fixes #20`nFixes #13" }
		@{ Body = "Fixes #50`nFixes #13" }
	) {
		$script:PullRequest.body = $Body

		Invoke-LinkedIssueCheck | Should -Be 0
	}

	It 'names every link when none is valid' {
		$script:PullRequest.body = "Fixes #404`nRelated to #20`nCloses #404"

		Invoke-LinkedIssueCheck | Should -Be 1

		$script:Messages -join "`n" | Should -BeLike '*#404 does not exist*#20 is a pull request*'
		$script:Requests | Should -HaveCount 3 -Because 'the same number is looked up once'
	}

	It 'reports that GitHub failed, not that the issue is missing, when <Name>' -ForEach @(
		@{ Name = 'the issue gives a server error'; Body = 'Fixes #50'; Expected = '*HTTP 503*' }
		@{ Name = 'GitHub is not reachable'; Body = 'Fixes #60'; Expected = '*No such host is known.*' }
		@{ Name = 'another link does not exist'; Body = 'Fixes #404, fixes #50'; Expected = '*HTTP 503*' }
	) {
		$script:PullRequest.body = $Body

		Invoke-LinkedIssueCheck | Should -Be 1

		$text = $script:Messages -join "`n"
		$text | Should -BeLike $Expected
		$text | Should -BeLike '*Run the check again*'
		$text | Should -Not -BeLike '*does not exist*'
	}

	It 'reports that GitHub failed when the pull request gives HTTP <Status>' -ForEach @(
		@{ Status = 404 }
		@{ Status = 500 }
	) {
		$script:PullRequestStatus = $Status

		Invoke-LinkedIssueCheck | Should -Be 1

		$script:Messages -join "`n" | Should -BeLike "*pull request #99*HTTP $Status*Run the check again*"
	}

	It 'passes without a link for a pull request of Dependabot' {
		$script:PullRequest.user.login = 'dependabot[bot]'

		Invoke-LinkedIssueCheck | Should -Be 0

		$script:Messages -join "`n" | Should -BeLike '*Dependabot*'
	}

	It 'fails without a link for the author "<Login>"' -ForEach @(
		@{ Login = 'dependabot' }
		@{ Login = 'dependabotbot' }
		@{ Login = 'other[bot]' }
	) {
		$script:PullRequest.user.login = $Login

		Invoke-LinkedIssueCheck | Should -Be 1
	}

	It 'passes without a link with the label no-issue' {
		$script:PullRequest.labels = @([pscustomobject]@{ name = 'bug' }, [pscustomobject]@{ name = 'no-issue' })

		Invoke-LinkedIssueCheck | Should -Be 0

		$script:Messages -join "`n" | Should -BeLike '*no-issue*'
	}

	It 'fails without a link with only other labels' {
		$script:PullRequest.labels = @([pscustomobject]@{ name = 'bug' }, [pscustomobject]@{ name = 'no-issues' })

		Invoke-LinkedIssueCheck | Should -Be 1
	}

	It 'fails for the pull request template as it is' {
		$script:PullRequest.body = Get-Content (Join-Path $PSScriptRoot '../../.github/pull_request_template.md') -Raw

		Invoke-LinkedIssueCheck | Should -Be 1

		$script:Messages -join "`n" | Should -BeLike '*no link to an issue*'
	}

	It 'passes for the pull request template with the number filled in' {
		$template = Get-Content (Join-Path $PSScriptRoot '../../.github/pull_request_template.md') -Raw
		$script:PullRequest.body = $template -replace '(?m)^Fixes #', 'Fixes #12'

		Invoke-LinkedIssueCheck | Should -Be 0
	}
}

Describe 'Get-GitHubResource' {
	AfterEach { $env:GH_TOKEN = $script:SavedToken }
	BeforeEach { $script:SavedToken = $env:GH_TOKEN }

	It 'sends the token when there is one' {
		$env:GH_TOKEN = 'test-token'
		Mock Invoke-RestMethod { 'result' }

		Get-GitHubResource 'issues/12' | Should -Be 'result'

		Should -Invoke Invoke-RestMethod -Times 1 -Exactly -ParameterFilter {
			"$Uri" -eq 'https://api.github.com/repos/owner/repo/issues/12' -and $Headers.Authorization -eq 'Bearer test-token'
		}
	}

	It 'sends no authorization without a token' {
		$env:GH_TOKEN = $null
		Mock Invoke-RestMethod { 'result' }

		Get-GitHubResource 'issues/12' | Should -Be 'result'

		Should -Invoke Invoke-RestMethod -Times 1 -Exactly -ParameterFilter { -not $Headers.ContainsKey('Authorization') }
	}
}
