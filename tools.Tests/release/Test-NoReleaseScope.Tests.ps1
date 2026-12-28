#Requires -Modules @{ ModuleName = 'Pester'; ModuleVersion = '5.0.0' }
# Tests of Test-NoReleaseScope.ps1, which decides in release.yml whether a merge gets a release.

BeforeAll {
	$script:ScopeScript = Join-Path $PSScriptRoot '../../tools/release/Test-NoReleaseScope.ps1'
}

Describe 'Test-NoReleaseScope' {
	It 'returns true for the title "<Title>"' -ForEach @(
		@{ Title = 'docs(no-release): x' }
		@{ Title = 'fix(tools, no-release): x' }
		@{ Title = 'fix(no-release, tools): x' }
		@{ Title = 'fix(tools/no-release): x' }
		@{ Title = 'fix(tools no-release): x' }
		@{ Title = 'fix(tools,no-release)!: x' }
		@{ Title = 'feat(no-release)!: x' }
	) {
		& $ScopeScript -Message $Title | Should -BeExactly $true
	}

	It 'returns false for the title "<Title>"' -ForEach @(
		@{ Title = 'docs: x' }
		@{ Title = 'docs(readme): x' }
		@{ Title = 'docs: no-release x' }
		@{ Title = 'docs: explain docs(no-release): x' }
		@{ Title = 'docs(readme): explain (no-release): x' }
		@{ Title = 'docs(no-releases): x' }
		@{ Title = 'docs(my-no-release): x' }
		@{ Title = 'docs(no-release) x' }
		@{ Title = '(no-release): x' }
		@{ Title = '' }
	) {
		& $ScopeScript -Message $Title | Should -BeExactly $false
	}

	It 'returns true when the scope is in the first line of a message with <Name> line endings' -ForEach @(
		@{ Name = 'LF'; NewLine = "`n" }
		@{ Name = 'CRLF'; NewLine = "`r`n" }
	) {
		$message = 'docs(no-release): x', '', '## Summary', 'Text.' -join $NewLine

		& $ScopeScript -Message $message | Should -BeExactly $true
	}

	It 'returns false when the scope is only in <Name>' -ForEach @(
		@{ Name = 'the second line'; Message = "docs: x`ndocs(no-release): y" }
		@{ Name = 'the second line after CRLF'; Message = "docs: x`r`ndocs(no-release): y" }
		@{ Name = 'the body'; Message = "docs: x`n`nText.`n`ndocs(no-release): y" }
		@{ Name = 'the line after an empty first line'; Message = "`ndocs(no-release): x" }
		@{ Name = 'a scope that continues on the second line'; Message = "docs(tools,`nno-release): x" }
	) {
		& $ScopeScript -Message $Message | Should -BeExactly $false
	}
}
