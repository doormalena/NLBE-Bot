BeforeAll {
	. $PSScriptRoot/../../tools/sample/Get-Sample.ps1
}
Describe 'Get-Sample' {
	It 'Returns positive' {
		Get-Sample -Value 1 | Should -Be 'positive'
	}
}
