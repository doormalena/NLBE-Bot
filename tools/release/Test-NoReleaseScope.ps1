<#
.SYNOPSIS
	Tells whether a commit message asks for a merge without a release.

.DESCRIPTION
	Returns $true when the first line of the message is a Conventional Commit title with no-release as one of its scopes,
	such as "docs(no-release): ..." or "fix(tools, no-release)!: ...". Scopes are separated by a comma, a slash or
	whitespace. The words in the description or in the body don't count: every other message returns $false, so in doubt
	there is a release.

	Used by .github/workflows/release.yml. The message is untrusted input: pass it through an environment variable.

.PARAMETER Message
	The whole commit message. May be empty.

.EXAMPLE
	./tools/release/Test-NoReleaseScope.ps1 -Message 'docs(no-release): explain the updater'

	Returns $true.
#>
[CmdletBinding()]
[OutputType([bool])]
param(
	[Parameter(Mandatory)] [AllowEmptyString()] [string] $Message
)

# Only the first line is the title. The scopes are in the parentheses directly after the type.
$title = ($Message -split '\r?\n', 2)[0]
if ($title -notmatch '^[a-z]+\((?<scopes>[^()]*)\)!?: ') { return $false }
return ($Matches.scopes -split '[,/\s]+') -contains 'no-release'
