#Requires -Modules @{ ModuleName = 'Pester'; ModuleVersion = '5.0.0' }
# Tests of Stop-OlderRelease.ps1. Every call to GitHub goes through Invoke-Gh, which is mocked: nothing here needs the
# network or gh, and no real run is ever cancelled.

BeforeAll {
	. (Join-Path $PSScriptRoot '../../tools/releasing/Stop-OlderRelease.ps1') -Repository 'owner/repo' -PublishedVersion '3.10.0'

	function Get-TestRun {
		param([long] $Id, [string] $Sha = "sha$Id", [string] $Status = 'waiting', [string] $EventName = 'push', [string] $Branch = 'main', [string] $Path = '.github/workflows/release.yml')
		[pscustomobject]@{ id = $Id; status = $Status; event = $EventName; head_branch = $Branch; head_sha = $Sha; path = $Path }
	}

	function Get-TestTag {
		param([string] $Name, [string] $Sha)
		[pscustomobject]@{ ref = "refs/tags/$Name"; sha = $Sha }
	}

	function Get-TestResult {
		param([string[]] $Output = @(), [int] $ExitCode = 0, [string] $ErrorText = '')
		[pscustomobject]@{ Output = $Output; ExitCode = $ExitCode; Error = $ErrorText }
	}
}

Describe 'Select-OlderRun' {
	It 'selects an older waiting run, with its version' {
		$selected = @(Select-OlderRun -Run (Get-TestRun 1) -Tag (Get-TestTag 'v3.8.1' 'sha1') -PublishedVersion '3.10.0')
		$selected.Count | Should -Be 1
		$selected[0].Id | Should -Be 1
		$selected[0].Version | Should -Be '3.8.1'
	}

	It 'compares versions numerically, not as text: v3.9.0 is older than v3.10.0' {
		$runs = (Get-TestRun 1), (Get-TestRun 2)
		$tags = (Get-TestTag 'v3.9.0' 'sha1'), (Get-TestTag 'v3.10.0' 'sha2')
		(Select-OlderRun -Run $runs -Tag $tags -PublishedVersion '3.10.0').Id | Should -Be 1
		Select-OlderRun -Run $runs -Tag $tags -PublishedVersion '3.9.0' | Should -BeNullOrEmpty
	}

	It 'returns the oldest version first' {
		$runs = (Get-TestRun 1), (Get-TestRun 2), (Get-TestRun 3)
		$tags = (Get-TestTag 'v3.9.10' 'sha1'), (Get-TestTag 'v3.9.2' 'sha2'), (Get-TestTag 'v3.8.32' 'sha3')
		(Select-OlderRun -Run $runs -Tag $tags -PublishedVersion '3.10.0').Id | Should -Be 3, 2, 1
	}

	It 'never selects a run of version <version> when 3.10.0 is published' -ForEach @(
		@{ version = 'v3.10.0' }, @{ version = 'v3.10.1' }, @{ version = 'v3.11.0' }, @{ version = 'v4.0.0' }
	) {
		Select-OlderRun -Run (Get-TestRun 1) -Tag (Get-TestTag $version 'sha1') -PublishedVersion '3.10.0' | Should -BeNullOrEmpty
	}

	It 'never selects a run whose commit has no version tag' {
		$tags = (Get-TestTag 'v3.8.1' 'other'), (Get-TestTag 'latest' 'sha1'), (Get-TestTag 'v3.8' 'sha1')
		Select-OlderRun -Run (Get-TestRun 1) -Tag $tags -PublishedVersion '3.10.0' | Should -BeNullOrEmpty
		Select-OlderRun -Run (Get-TestRun 1) -Tag @() -PublishedVersion '3.10.0' | Should -BeNullOrEmpty
	}

	It 'never selects a run with status <status>' -ForEach @(
		@{ status = 'queued' }, @{ status = 'pending' }, @{ status = 'in_progress' }, @{ status = 'completed' }
	) {
		Select-OlderRun -Run (Get-TestRun 1 -Status $status) -Tag (Get-TestTag 'v3.8.1' 'sha1') -PublishedVersion '3.10.0' | Should -BeNullOrEmpty
	}

	It 'never selects a run of another workflow, another branch or a pull request' {
		$runs = (Get-TestRun 1 -Path '.github/workflows/ci.yml'), (Get-TestRun 2 -Branch 'feature'), (Get-TestRun 3 -EventName 'pull_request')
		$tags = 1..3 | ForEach-Object { Get-TestTag "v3.8.$_" "sha$_" }
		Select-OlderRun -Run $runs -Tag $tags -PublishedVersion '3.10.0' | Should -BeNullOrEmpty
	}

	It 'uses the highest version of a commit with more than one tag' {
		$tags = (Get-TestTag 'v3.8.1' 'sha1'), (Get-TestTag 'v3.11.0' 'sha1')
		Select-OlderRun -Run (Get-TestRun 1) -Tag $tags -PublishedVersion '3.10.0' | Should -BeNullOrEmpty
	}

	It 'refuses a published version that is not a version' {
		{ Select-OlderRun -Run (Get-TestRun 1) -Tag (Get-TestTag 'v3.8.1' 'sha1') -PublishedVersion 'latest' } | Should -Throw '*not a version*'
	}
}

Describe 'Invoke-Gh' {
	It 'returns the output, the error text and the exit code separately' {
		function gh { 'out'; Write-Error 'HTTP 409' -ErrorAction Continue; $global:LASTEXITCODE = 1 }
		$result = Invoke-Gh @('api', 'x')
		$result.Output | Should -Be 'out'
		$result.Error | Should -BeLike '*HTTP 409*'
		$result.ExitCode | Should -Be 1
	}
}

Describe 'Invoke-Main' {
	BeforeAll {
		function Invoke-TestMain { Invoke-Main -Repository 'owner/repo' -PublishedVersion '3.10.0' -SummaryFile $script:summary }
	}

	BeforeEach {
		$script:summary = Join-Path $TestDrive "$([guid]::NewGuid()).md"
		$script:runs = (Get-TestRun 1), (Get-TestRun 2), (Get-TestRun 3)
		$script:tags = (Get-TestTag 'v3.8.1' 'sha1'), (Get-TestTag 'v3.9.0' 'sha2'), (Get-TestTag 'v3.11.0' 'sha3')
		Mock Wait-BeforeNextRun { }
		Mock Invoke-Gh { throw "Unexpected call: $Arguments" }
		Mock Invoke-Gh { Get-TestResult ($script:runs | ForEach-Object { $_ | ConvertTo-Json -Compress }) } -ParameterFilter { "$Arguments" -like '*workflows/release.yml/runs*status=waiting*' }
		Mock Invoke-Gh { Get-TestResult ($script:tags | ForEach-Object { $_ | ConvertTo-Json -Compress }) } -ParameterFilter { "$Arguments" -like '*matching-refs/tags/v*' }
		Mock Invoke-Gh { Get-TestResult 'waiting' } -ParameterFilter { "$Arguments" -like '*actions/runs/*--jq .status' }
		Mock Invoke-Gh { Get-TestResult } -ParameterFilter { "$Arguments" -like '*/cancel' }
	}

	It 'cancels only the older waiting runs' {
		$output = Invoke-TestMain
		Should -Invoke Invoke-Gh -Times 2 -Exactly -ParameterFilter { "$Arguments" -like '*/cancel' }
		Should -Invoke Invoke-Gh -Times 1 -Exactly -ParameterFilter { "$Arguments" -eq 'api --method POST repos/owner/repo/actions/runs/1/cancel' }
		Should -Invoke Invoke-Gh -Times 1 -Exactly -ParameterFilter { "$Arguments" -eq 'api --method POST repos/owner/repo/actions/runs/2/cancel' }
		$output -join "`n" | Should -Not -Match '::warning'
		Get-Content $script:summary -Raw | Should -Match 'Cancelled 2 of 2'
	}

	It 'cancels nothing when there is no older run' {
		$script:runs = @(Get-TestRun 3)
		Invoke-TestMain | Should -Match 'No older release'
		Should -Invoke Invoke-Gh -Times 0 -Exactly -ParameterFilter { "$Arguments" -like '*/cancel' }
	}

	It 'leaves a run that was approved after the list was read' {
		Mock Invoke-Gh { Get-TestResult 'in_progress' } -ParameterFilter { "$Arguments" -like '*actions/runs/1 --jq .status' }
		$output = (Invoke-TestMain) -join "`n"
		Should -Invoke Invoke-Gh -Times 0 -Exactly -ParameterFilter { "$Arguments" -like '*/runs/1/cancel' }
		Should -Invoke Invoke-Gh -Times 1 -Exactly -ParameterFilter { "$Arguments" -like '*/runs/2/cancel' }
		$output | Should -Match 'v3\.8\.1.*in_progress'
		$output | Should -Not -Match '::warning'
	}

	It 'goes on after a failed cancel and reports which run is left' {
		Mock Invoke-Gh { Get-TestResult -ExitCode 1 -ErrorText "HTTP 409`nConflict" } -ParameterFilter { "$Arguments" -like '*/runs/1/cancel' }
		$output = (Invoke-TestMain) -join "`n"
		Should -Invoke Invoke-Gh -Times 1 -Exactly -ParameterFilter { "$Arguments" -like '*/runs/2/cancel' }
		$output | Should -Match '::warning[^\n]*v3\.8\.1[^\n]*actions/runs/1[^\n]*HTTP 409 Conflict'
		$output | Should -Not -Match '::warning[^\n]*v3\.9\.0'
		Get-Content $script:summary -Raw | Should -Match 'actions/runs/1\)'
	}

	It 'does not cancel a run whose status cannot be read, and reports it as left' {
		Mock Invoke-Gh { Get-TestResult -ExitCode 1 -ErrorText 'HTTP 502' } -ParameterFilter { "$Arguments" -like '*actions/runs/1 --jq .status' }
		(Invoke-TestMain) -join "`n" | Should -Match '::warning[^\n]*v3\.8\.1[^\n]*HTTP 502'
		Should -Invoke Invoke-Gh -Times 0 -Exactly -ParameterFilter { "$Arguments" -like '*/runs/1/cancel' }
	}

	It 'warns instead of failing, and cancels nothing, when <what> cannot be read' -ForEach @(
		@{ what = 'the runs'; call = '*workflows/release.yml/runs*' }
		@{ what = 'the tags'; call = '*matching-refs/tags/v*' }
	) {
		$script:failingCall = $call
		Mock Invoke-Gh { Get-TestResult -ExitCode 1 -ErrorText 'HTTP 500' } -ParameterFilter { "$Arguments" -like $script:failingCall }
		{ $script:output = (Invoke-TestMain) -join "`n" } | Should -Not -Throw
		$script:output | Should -Match '::warning[^\n]*HTTP 500'
		Should -Invoke Invoke-Gh -Times 0 -Exactly -ParameterFilter { "$Arguments" -like '*/cancel' }
	}

	It 'works without a summary file' {
		$script:summary = ''
		(Invoke-TestMain) -join "`n" | Should -Match 'Cancelled 2 of 2'
	}
}

Describe 'Stop-OlderRelease.ps1' {
	It 'ends with exit code 0, also when the last gh call failed' {
		function gh { $global:LASTEXITCODE = 1 }
		$output = & (Join-Path $PSScriptRoot '../../tools/releasing/Stop-OlderRelease.ps1') -Repository 'owner/repo' -PublishedVersion '3.10.0'
		$output | Should -Match '::warning'
		$LASTEXITCODE | Should -Be 0
	}
}
