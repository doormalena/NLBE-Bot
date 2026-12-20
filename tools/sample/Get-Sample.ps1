function Get-Sample {
	param([int] $Value)
	if ($Value -gt 0) {
		return "positive"
	}
	return "other"
}
