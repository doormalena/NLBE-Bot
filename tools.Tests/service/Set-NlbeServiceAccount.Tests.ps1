#Requires -Modules @{ ModuleName = 'Pester'; ModuleVersion = '5.0.0' }
# Tests of Set-NlbeServiceAccount.ps1. The machine (icacls, sc.exe, the registry, the Event Log, the service) is mocked,
# so nothing here needs Windows or administrator rights. The files are real, in TestDrive. The secrets in these tests
# are made up.

[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSReviewUnusedParameter', '', Justification = 'Stand-ins and mocks.')]
[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSUseDeclaredVarsMoreThanAssignments', '', Justification = 'The script under test reads these variables.')]
[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSUseShouldProcessForStateChangingFunctions', '', Justification = 'Stand-ins and helpers of the tests.')]
[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSAvoidOverwritingBuiltInCmdlets', '', Justification = 'Stand-in for Get-Service, which does not exist on every platform.')]
param()

BeforeAll {
	$script:Script = Join-Path $PSScriptRoot '../../tools/service/Set-NlbeServiceAccount.ps1'
	$script:SecretsId = '11111111-2222-3333-4444-555555555555'
	$script:Account = 'NT SERVICE\TestService'

	# Stand-ins for the cmdlets of Windows (they do not exist on Linux).
	function Get-Service { [CmdletBinding()] param([string] $Name) }
	function Get-CimInstance { [CmdletBinding()] param([string] $ClassName, [string] $Filter) }
}

Describe 'Set-ServiceAccountSetup' {
	BeforeEach {
		$root = Join-Path $TestDrive ([guid]::NewGuid().ToString('N'))
		$script:Content = Join-Path $root 'content'
		$script:Profiles = Join-Path $root 'profiles'
		New-Item -ItemType Directory -Force $script:Content | Out-Null
		$script:SecretsFile = Join-Path $script:Profiles "TestService/AppData/Roaming/Microsoft/UserSecrets/$script:SecretsId/secrets.json"
		$script:IcaclsExit = 0
		$script:ScExit = 0
		$script:StartName = 'LocalSystem'
		$script:SourceExists = $true
		$script:HasEnvironment = $true
		$script:Typed = [Collections.Generic.Queue[string]]::new()
		$script:Prompts = [Collections.Generic.List[string]]::new()
		$script:IcaclsCalls = [Collections.Generic.List[object]]::new()
		$script:ScCalls = [Collections.Generic.List[object]]::new()
		$script:EnvironmentRemoved = $false
		$script:SourceCreated = $null
		$script:ProfilePath = Join-Path $script:Profiles 'TestService'
		$script:ProfileRegistered = $true
		$script:Restarts = 0
		$script:Stops = 0
		$script:AclCount = 3

		$script:Params = @{ ContentRoot = $script:Content; ServiceName = 'TestService'; UserSecretsId = $script:SecretsId; ServiceProfilesFolder = $script:Profiles }
		. $script:Script @script:Params
		$script:ProfileWaitSeconds = 3

		Mock Write-Step {}
		Mock Write-Warning {}
		Mock Test-Administrator { $true }
		Mock Get-Service { [pscustomobject]@{ Name = 'TestService' } }
		Mock Get-ServiceStartName { $script:StartName }
		Mock Test-EventLogSource { $script:SourceExists }
		Mock Register-EventLogSource { $script:SourceCreated = "$LogName/$Source" }
		Mock Test-ServiceEnvironmentValue { $script:HasEnvironment }
		Mock Clear-ServiceEnvironmentValue { $script:EnvironmentRemoved = $true }
		Mock Invoke-IcaclsTool { $script:IcaclsCalls.Add($Arguments); $script:IcaclsExit }
		Mock Invoke-ServiceControl { $script:ScCalls.Add($Arguments); $script:ScExit }
		Mock Read-SecretValue { $script:Prompts.Add($Prompt); $script:Typed.Dequeue() }
		Mock Get-AccountSid { 'S-1-5-80-1' }
		Mock Get-ProfilePath { if ($script:ProfileRegistered) { $script:ProfilePath } }
		Mock Invoke-ServiceRestart { $script:Restarts++; $script:ProfileRegistered = $true }
		Mock Invoke-ServiceStop { $script:Stops++ }
		Mock Get-AclEntryCount { $script:AclCount }
		Mock Start-Sleep {}
	}

	Context 'a first run' {
		BeforeEach {
			$script:Typed.Enqueue('fake-token')
			$script:Typed.Enqueue('fake-app-id')
		}

		It 'writes both secrets to the secrets file in the profile of the service account' {
			# Act.
			Set-ServiceAccountSetup

			# Assert.
			$json = Get-Content $script:SecretsFile -Raw | ConvertFrom-Json -AsHashtable
			$json['NLBEBot:DiscordToken'] | Should -Be 'fake-token'
			$json['NLBEBot:WotbApi:ApplicationId'] | Should -Be 'fake-app-id'
			(Get-Content $script:SecretsFile -AsByteStream -TotalCount 1) | Should -Not -Be 0xEF
		}

		It 'restricts the folder and the file to system, administrators and the service account' {
			# Act.
			Set-ServiceAccountSetup

			# Assert.
			$folder = Split-Path $script:SecretsFile
			Should -Invoke Invoke-IcaclsTool -Times 1 -Exactly -ParameterFilter {
				$Arguments[0] -eq $folder -and $Arguments -contains '/inheritance:r' -and $Arguments -contains '*S-1-5-18:(OI)(CI)F' -and
				$Arguments -contains '*S-1-5-32-544:(OI)(CI)F' -and $Arguments -contains "${script:Account}:(OI)(CI)R"
			}
			Should -Invoke Get-AclEntryCount -Times 1 -Exactly -ParameterFilter { $Path -eq $folder }
		}

		It 'restricts the file without the inheritance flags of a folder, which would leave it without any access' {
			# Act.
			Set-ServiceAccountSetup

			# Assert.
			Should -Invoke Invoke-IcaclsTool -Times 1 -Exactly -ParameterFilter {
				$Arguments[0] -eq $script:SecretsFile -and $Arguments -contains '/inheritance:r' -and $Arguments -contains '*S-1-5-18:F' -and
				$Arguments -contains '*S-1-5-32-544:F' -and $Arguments -contains "${script:Account}:R" -and -not ($Arguments -match '\(OI\)|\(CI\)')
			}
			Should -Invoke Get-AclEntryCount -Times 1 -Exactly -ParameterFilter { $Path -eq $script:SecretsFile }
		}

		It 'restarts the service, so it runs with its account and secrets' {
			# Act.
			Set-ServiceAccountSetup

			# Assert.
			$script:Restarts | Should -Be 1
		}

		It 'restricts the folder before the secrets are written' {
			# Arrange.
			$script:FileExistedAtFirstAcl = $null
			Mock Invoke-IcaclsTool { $script:IcaclsCalls.Add($Arguments); if ($null -eq $script:FileExistedAtFirstAcl) { $script:FileExistedAtFirstAcl = Test-Path $script:SecretsFile }; 0 }

			# Act.
			Set-ServiceAccountSetup

			# Assert.
			$script:FileExistedAtFirstAcl | Should -BeFalse
		}

		It 'asks for the secrets with a masked prompt and never logs them' {
			# Act.
			Set-ServiceAccountSetup

			# Assert.
			$script:Prompts.Count | Should -Be 2
			Should -Invoke Write-Step -Times 0 -Exactly -ParameterFilter { $Message -like '*fake-token*' -or $Message -like '*fake-app-id*' }
			Should -Invoke Write-Warning -Times 0 -Exactly -ParameterFilter { $Message -like '*fake-*' }
		}

		It 'gives the service account modify rights on the content root' {
			# Act.
			Set-ServiceAccountSetup

			# Assert.
			Should -Invoke Invoke-IcaclsTool -Times 1 -Exactly -ParameterFilter {
				$Arguments[0] -eq $script:Content -and $Arguments[1] -eq '/grant' -and $Arguments[2] -eq "${script:Account}:(OI)(CI)M" -and $Arguments.Count -eq 3
			}
		}

		It 'sets the service account and an unrestricted service SID' {
			# Act.
			Set-ServiceAccountSetup

			# Assert.
			$script:ScCalls.Count | Should -Be 2
			($script:ScCalls[0] -join ' ') | Should -Be "config TestService obj= $script:Account"
			($script:ScCalls[1] -join ' ') | Should -Be 'sidtype TestService unrestricted'
		}

		It 'removes the Environment value after the secrets are stored' {
			# Act.
			Set-ServiceAccountSetup

			# Assert.
			$script:EnvironmentRemoved | Should -BeTrue
			Should -Invoke Write-Warning -Times 0 -Exactly
		}

		It 'does not register the Event Log source when it exists' {
			# Act.
			Set-ServiceAccountSetup

			# Assert.
			Should -Invoke Register-EventLogSource -Times 0 -Exactly
		}
	}

	Context 'the Event Log source is missing' {
		It 'registers it' {
			# Arrange.
			$script:SourceExists = $false
			$script:Typed.Enqueue('fake-token')
			$script:Typed.Enqueue('fake-app-id')

			# Act.
			Set-ServiceAccountSetup

			# Assert.
			$script:SourceCreated | Should -Be 'Application/.NET Runtime'
		}
	}

	Context 'running it again' {
		BeforeEach {
			New-Item -ItemType Directory -Force (Split-Path $script:SecretsFile) | Out-Null
			@{ 'NLBEBot:DiscordToken' = 'old-token'; 'NLBEBot:WotbApi:ApplicationId' = 'old-app-id'; 'Other:Setting' = 'x' } |
				ConvertTo-Json | Set-Content $script:SecretsFile
			$script:StartName = 'NT SERVICE\TestService'
			$script:HasEnvironment = $false
		}

		It 'keeps the secrets, asks for nothing and changes nothing' {
			# Act.
			Set-ServiceAccountSetup

			# Assert.
			Should -Invoke Read-SecretValue -Times 0 -Exactly
			Should -Invoke Invoke-ServiceControl -Times 0 -Exactly
			Should -Invoke Clear-ServiceEnvironmentValue -Times 0 -Exactly
			(Get-Content $script:SecretsFile -Raw | ConvertFrom-Json).'NLBEBot:DiscordToken' | Should -Be 'old-token'
			$script:Restarts | Should -Be 0
		}

		It 'gives the administrators access to a file an earlier version left without any access, and reads it' {
			# Arrange.
			$script:Denied = $true
			Mock Read-SecretsFileText {
				if ($script:Denied) { $script:Denied = $false; throw [UnauthorizedAccessException]::new('Access denied.') }
				[IO.File]::ReadAllText($Path)
			}

			# Act.
			Set-ServiceAccountSetup

			# Assert.
			Should -Invoke Invoke-IcaclsTool -Times 1 -Exactly -ParameterFilter { $Arguments[0] -eq $script:SecretsFile -and $Arguments[1] -eq '/grant' -and $Arguments[2] -eq '*S-1-5-32-544:F' }
			Should -Invoke Read-SecretValue -Times 0 -Exactly
		}

		It 'passes on an error reading the file that is not about access' {
			# Arrange.
			Mock Read-SecretsFileText { throw [IO.IOException]::new('The disk is gone.') }

			# Act and assert.
			{ Set-ServiceAccountSetup } | Should -Throw '*The disk is gone*'
		}

		It 'replaces the secrets with -ResetSecrets and keeps the other settings' {
			# Arrange.
			$script:Typed.Enqueue('new-token')
			$script:Typed.Enqueue('new-app-id')
			$ResetSecrets = [switch] $true

			# Act.
			Set-ServiceAccountSetup

			# Assert.
			$json = Get-Content $script:SecretsFile -Raw | ConvertFrom-Json -AsHashtable
			$json['NLBEBot:DiscordToken'] | Should -Be 'new-token'
			$json['NLBEBot:WotbApi:ApplicationId'] | Should -Be 'new-app-id'
			$json['Other:Setting'] | Should -Be 'x'
		}

		It 'asks only for a secret that is missing' {
			# Arrange.
			@{ 'NLBEBot:DiscordToken' = 'old-token' } | ConvertTo-Json | Set-Content $script:SecretsFile
			$script:Typed.Enqueue('fake-app-id')

			# Act.
			Set-ServiceAccountSetup

			# Assert.
			$script:Prompts.Count | Should -Be 1
			(Get-Content $script:SecretsFile -Raw | ConvertFrom-Json).'NLBEBot:WotbApi:ApplicationId' | Should -Be 'fake-app-id'
		}
	}

	Context 'the service account has no profile yet' {
		BeforeEach {
			$script:ProfileRegistered = $false
			$script:HasEnvironment = $true
		}

		It 'starts the service once, so Windows creates the profile, and writes the secrets there' {
			# Arrange.
			$script:Typed.Enqueue('fake-token')
			$script:Typed.Enqueue('fake-app-id')

			# Act.
			Set-ServiceAccountSetup

			# Assert.
			$script:Restarts | Should -Be 2
			Should -Invoke Invoke-ServiceStop -Times 0 -Exactly
			(Get-Content $script:SecretsFile -Raw | ConvertFrom-Json).'NLBEBot:DiscordToken' | Should -Be 'fake-token'
		}

		It 'moves a folder Windows did not register aside, and takes its secrets over without asking' {
			# Arrange.
			New-Item -ItemType Directory -Force (Split-Path $script:SecretsFile) | Out-Null
			@{ 'NLBEBot:DiscordToken' = 'old-token'; 'NLBEBot:WotbApi:ApplicationId' = 'old-app-id' } | ConvertTo-Json | Set-Content $script:SecretsFile

			# Act.
			Set-ServiceAccountSetup

			# Assert.
			$aside = @(Get-ChildItem $script:Profiles -Directory -Filter 'TestService.unregistered-*')
			$aside.Count | Should -Be 1
			$script:Stops | Should -Be 1
			Should -Invoke Read-SecretValue -Times 0 -Exactly
			$json = Get-Content $script:SecretsFile -Raw | ConvertFrom-Json
			$json.'NLBEBot:DiscordToken' | Should -Be 'old-token'
			$json.'NLBEBot:WotbApi:ApplicationId' | Should -Be 'old-app-id'
			$script:EnvironmentRemoved | Should -BeTrue
			$script:Restarts | Should -Be 2
			Should -Invoke Write-Warning -Times 1 -Exactly -ParameterFilter { $Message -like "*$($aside[0].Name)*still holds a copy of the secrets file*" }
		}

		It 'still asks for the secrets with -ResetSecrets' {
			# Arrange.
			New-Item -ItemType Directory -Force (Split-Path $script:SecretsFile) | Out-Null
			@{ 'NLBEBot:DiscordToken' = 'old-token'; 'NLBEBot:WotbApi:ApplicationId' = 'old-app-id' } | ConvertTo-Json | Set-Content $script:SecretsFile
			$script:Typed.Enqueue('new-token')
			$script:Typed.Enqueue('new-app-id')
			$ResetSecrets = [switch] $true

			# Act.
			Set-ServiceAccountSetup

			# Assert.
			(Get-Content $script:SecretsFile -Raw | ConvertFrom-Json).'NLBEBot:DiscordToken' | Should -Be 'new-token'
		}

		It 'goes on when the service stops at once without its secrets' {
			# Arrange.
			$script:Typed.Enqueue('fake-token')
			$script:Typed.Enqueue('fake-app-id')
			$script:FailedOnce = $false
			Mock Invoke-ServiceRestart {
				$script:Restarts++
				$script:ProfileRegistered = $true
				if (-not $script:FailedOnce) { $script:FailedOnce = $true; throw 'Failed to start service.' }
			}

			# Act.
			Set-ServiceAccountSetup

			# Assert.
			Test-Path $script:SecretsFile | Should -BeTrue
			Should -Invoke Write-Step -Times 1 -Exactly -ParameterFilter { $Message -like '*did not keep running*' }
		}

		It 'fails when Windows does not create the profile' {
			# Arrange.
			Mock Invoke-ServiceRestart { $script:Restarts++ }

			# Act and assert.
			{ Set-ServiceAccountSetup } | Should -Throw '*did not create a profile*'
			Should -Invoke Start-Sleep -Times 3 -Exactly
			Should -Invoke Read-SecretValue -Times 0 -Exactly
		}

		It 'only describes it with -WhatIf' {
			# Arrange.
			New-Item -ItemType Directory -Force (Split-Path $script:SecretsFile) | Out-Null

			# Act.
			Set-ServiceAccountSetup -WhatIf

			# Assert.
			$script:Restarts | Should -Be 0
			$script:Stops | Should -Be 0
			Test-Path (Split-Path $script:SecretsFile) | Should -BeTrue
		}
	}

	Context 'failures' {
		It 'fails when the access list of the secrets file is not as expected after icacls' {
			# Arrange.
			$script:Typed.Enqueue('fake-token')
			$script:Typed.Enqueue('fake-app-id')
			$script:AclCount = 0

			# Act and assert.
			{ Set-ServiceAccountSetup } | Should -Throw '*does not hold the three entries*'
			Should -Invoke Clear-ServiceEnvironmentValue -Times 0 -Exactly
		}

		It 'writes nothing when no value is typed' {
			# Arrange.
			$script:Typed.Enqueue('')

			# Act and assert.
			{ Set-ServiceAccountSetup } | Should -Throw '*nothing was written*'
			Test-Path $script:SecretsFile | Should -BeFalse
			Should -Invoke Clear-ServiceEnvironmentValue -Times 0 -Exactly
		}

		It 'fails when icacls fails' {
			# Arrange.
			$script:IcaclsExit = 5
			$script:Typed.Enqueue('fake-token')
			$script:Typed.Enqueue('fake-app-id')

			# Act and assert.
			{ Set-ServiceAccountSetup } | Should -Throw 'icacls failed*'
		}

		It 'fails when sc.exe config fails' {
			# Arrange.
			$script:ScExit = 5
			$script:Typed.Enqueue('fake-token')
			$script:Typed.Enqueue('fake-app-id')

			# Act and assert.
			{ Set-ServiceAccountSetup } | Should -Throw 'sc.exe config failed*'
		}

		It 'fails when sc.exe sidtype fails' {
			# Arrange.
			$script:Typed.Enqueue('fake-token')
			$script:Typed.Enqueue('fake-app-id')
			Mock Invoke-ServiceControl { if ($Arguments[0] -eq 'sidtype') { 1 } else { 0 } }

			# Act and assert.
			{ Set-ServiceAccountSetup } | Should -Throw 'sc.exe sidtype failed*'
		}

		It 'refuses to run without administrator rights' {
			# Arrange.
			Mock Test-Administrator { $false }

			# Act and assert.
			{ Set-ServiceAccountSetup } | Should -Throw '*elevated*'
		}

		It 'fails when the content root does not exist' {
			# Arrange.
			Remove-Item $script:Content

			# Act and assert.
			{ Set-ServiceAccountSetup } | Should -Throw '*does not exist*'
		}

		It 'fails when the service does not exist' {
			# Arrange.
			Mock Get-Service { $null }

			# Act and assert.
			{ Set-ServiceAccountSetup } | Should -Throw "*service 'TestService' does not exist*"
		}

		It 'keeps the Environment value when the secrets are not complete' {
			# Arrange.
			Mock Set-ServiceSecret { $false }

			# Act.
			Set-ServiceAccountSetup

			# Assert.
			$script:EnvironmentRemoved | Should -BeFalse
			Should -Invoke Write-Warning -Times 1 -Exactly -ParameterFilter { $Message -like '*is kept*' }
		}
	}

	Context '-WhatIf' {
		It 'changes and asks nothing' {
			# Act.
			Set-ServiceAccountSetup -WhatIf

			# Assert.
			Should -Invoke Read-SecretValue -Times 0 -Exactly
			Should -Invoke Invoke-IcaclsTool -Times 0 -Exactly
			Should -Invoke Invoke-ServiceControl -Times 0 -Exactly
			Should -Invoke Register-EventLogSource -Times 0 -Exactly
			Should -Invoke Clear-ServiceEnvironmentValue -Times 0 -Exactly
			Test-Path $script:SecretsFile | Should -BeFalse
		}

		It 'does not need administrator rights' {
			# Arrange.
			Mock Test-Administrator { $false }

			# Act and assert.
			{ Set-ServiceAccountSetup -WhatIf } | Should -Not -Throw
		}
	}
}

Describe 'Get-UserSecretsId' {
	BeforeEach {
		. $script:Script
	}

	It 'defaults to the UserSecretsId in the csproj of the bot, so the script works without the repository' {
		# Act.
		$id = Get-UserSecretsId

		# Assert.
		$id | Should -Match '^[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$'
		(Get-Content (Join-Path $PSScriptRoot '../../NLBE-Bot/NLBE-Bot.csproj') -Raw) | Should -BeLike "*<UserSecretsId>$id</UserSecretsId>*"
	}

	It 'rejects an id that is not a GUID, so no path can be injected' {
		# Arrange.
		$UserSecretsId = '..\..\evil'

		# Act and assert.
		{ Get-UserSecretsId } | Should -Throw '*not a valid UserSecretsId*'
	}
}

Describe 'Read-SecretValue' {
	BeforeAll {
		. $script:Script -UserSecretsId $script:SecretsId
	}

	It 'reads masked input and trims it' {
		# Arrange.
		Mock Read-Host { $secure = [securestring]::new(); foreach ($c in ' fake '.ToCharArray()) { $secure.AppendChar($c) }; $secure } -ParameterFilter { $AsSecureString }

		# Act.
		$value = Read-SecretValue 'Prompt'

		# Assert.
		$value | Should -Be 'fake'
		Should -Invoke Read-Host -Times 1 -Exactly -ParameterFilter { $AsSecureString -and $Prompt -eq 'Prompt' }
	}
}

Describe 'machine wrappers' {
	BeforeAll {
		. $script:Script -UserSecretsId $script:SecretsId
	}

	It 'Test-Administrator is false off Windows or without the role' -Skip:($IsWindows) {
		Test-Administrator | Should -BeFalse
	}

	It 'Test-EventLogSource and Test-ServiceEnvironmentValue are harmless off Windows' -Skip:($IsWindows) {
		Test-EventLogSource 'x' | Should -BeTrue
		Test-ServiceEnvironmentValue 'x' | Should -BeFalse
	}

	It 'Get-ServiceStartName reads the account of the service' {
		# Arrange.
		Mock Get-CimInstance { [pscustomobject]@{ StartName = 'LocalSystem' } }

		# Act and assert.
		Get-ServiceStartName 'TestService' | Should -Be 'LocalSystem'
	}

	It 'Get-ProfilePath finds nothing off Windows' -Skip:($IsWindows) {
		Get-ProfilePath 'S-1-5-80-1' | Should -BeNullOrEmpty
	}

	It 'Get-ProfilePath finds no profile for an account without one' -Skip:(-not $IsWindows) {
		Get-ProfilePath 'S-1-5-80-0-0-0-0-0' | Should -BeNullOrEmpty
	}

	It 'Get-ProfilePath reads the profile folder of an account' -Skip:(-not $IsWindows) {
		Get-ProfilePath 'S-1-5-18' | Should -Match 'system32'
	}

	It 'Get-AccountSid translates an account name' -Skip:(-not $IsWindows) {
		Get-AccountSid 'NT AUTHORITY\SYSTEM' | Should -Be 'S-1-5-18'
	}

	It 'Get-AclEntryCount counts the entries of the access list' -Skip:(-not $IsWindows) {
		# Arrange.
		$file = Join-Path $TestDrive 'acl.txt'
		Set-Content $file 'x'

		# Act and assert.
		Get-AclEntryCount $file | Should -BeGreaterThan 0
	}

	It 'Read-SecretsFileText reads the file' {
		# Arrange.
		$file = Join-Path $TestDrive 'secrets.json'
		Set-Content $file '{}' -NoNewline

		# Act and assert.
		Read-SecretsFileText $file | Should -Be '{}'
	}

	It 'Invoke-ServiceRestart and Invoke-ServiceStop restart and stop the service' {
		# Arrange.
		function Restart-Service { [CmdletBinding()] param([string] $Name, [switch] $Force) }
		function Stop-Service { [CmdletBinding()] param([string] $Name, [switch] $Force) }
		Mock Restart-Service {}
		Mock Stop-Service {}

		# Act.
		Invoke-ServiceRestart 'TestService'
		Invoke-ServiceStop 'TestService'

		# Assert.
		Should -Invoke Restart-Service -Times 1 -Exactly -ParameterFilter { $Name -eq 'TestService' -and $Force }
		Should -Invoke Stop-Service -Times 1 -Exactly -ParameterFilter { $Name -eq 'TestService' -and $Force }
	}

	It 'Clear-ServiceEnvironmentValue removes the value of the service' {
		# Arrange.
		Mock Remove-ItemProperty {}

		# Act.
		Clear-ServiceEnvironmentValue 'TestService'

		# Assert.
		Should -Invoke Remove-ItemProperty -Times 1 -Exactly -ParameterFilter { $Name -eq 'Environment' -and $Path -like '*Services\TestService' }
	}
}
