function Get-Sample {
	param([int] $Value)
	if ($Value -gt 0) {
		Write-Host "positive"
		return 'positive'
	}
	return 'other'
}
