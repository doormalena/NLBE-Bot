# PSScriptAnalyzer settings for every PowerShell file in the repository (see the PowerShell section in the README).
@{
	Severity     = @('Error', 'Warning')
	ExcludeRules = @(
		# The files are UTF-8 without a BOM (.editorconfig); PowerShell 7 reads that correctly.
		'PSUseBOMForUnicodeEncodedFile'
	)
}
