#Requires -Modules @{ ModuleName = 'Pester'; ModuleVersion = '5.0.0' }
# Tests of Install-NlbeDeployTask.ps1. The account, the rights (icacls, sc.exe) and the scheduled task are mocked, so
# nothing here needs Windows or administrator rights. The files are real, in TestDrive.

[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSReviewUnusedParameter', '', Justification = 'Stand-ins and mocks.')]
[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSUseDeclaredVarsMoreThanAssignments', '', Justification = 'The script under test reads these variables.')]
[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSUseShouldProcessForStateChangingFunctions', '', Justification = 'Stand-ins and helpers of the tests.')]
[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSAvoidUsingPlainTextForPassword', '', Justification = 'Stand-in for Register-ScheduledTask.')]
[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSAvoidUsingUsernameAndPasswordParams', '', Justification = 'Stand-in for Register-ScheduledTask.')]
[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSAvoidOverwritingBuiltInCmdlets', '', Justification = 'Stand-in for Get-Service, which does not exist on every platform.')]
param()

BeforeAll {
	$script:InstallScript = Join-Path $PSScriptRoot '../../tools/deploy/Install-NlbeDeployTask.ps1'
	$script:Sid = 'S-1-5-21-1000-2000-3000-1001'
	$script:Descriptor = 'D:(A;;CCLCSWRPWPDTLOCRRC;;;SY)(A;;CCDCLCSWRPWPDTLOCRSDRCWDWO;;;BA)S:(AU;FA;CCDCLCSWRPWPDTLOCRSDRCWDWO;;;WD)'

	# Stand-ins for the cmdlets of Windows (they do not exist on Linux, and the real ones check the types of their arguments).
	function Get-Service { [CmdletBinding()] param([string] $Name) }
	function Get-LocalUser { [CmdletBinding()] param([string] $Name) }
	function New-LocalUser { [CmdletBinding()] param([string] $Name, [Parameter(ValueFromRemainingArguments)] $Rest) }
	function Set-LocalUser { [CmdletBinding()] param([string] $Name, [Parameter(ValueFromRemainingArguments)] $Rest) }
	function Unregister-ScheduledTask { [CmdletBinding()] param([string] $TaskName, [Parameter(ValueFromRemainingArguments)] $Rest) }
	function Register-ScheduledTask { [CmdletBinding()] param([string] $TaskName, $Action, $Trigger, $Settings, [string] $User, [string] $Password, [string] $RunLevel, [switch] $Force) }
	function New-ScheduledTaskAction { [CmdletBinding()] param([string] $Execute, [string] $Argument, [string] $WorkingDirectory) }
	function New-ScheduledTaskTrigger { [CmdletBinding()] param([Parameter(ValueFromRemainingArguments)] $Rest) }
	function New-ScheduledTaskSettingsSet { [CmdletBinding()] param([int] $Priority, [Parameter(ValueFromRemainingArguments)] $Rest) }
}

Describe 'Install-DeployTask' {
	BeforeEach {
		$root = Join-Path $TestDrive ([guid]::NewGuid().ToString('N'))
		$script:Paths = @{ Install = Join-Path $root 'install'; Backup = Join-Path $root 'backup'; State = Join-Path $root 'state' }
		New-Item -ItemType Directory -Force $script:Paths.Install | Out-Null
		$script:UserExists = $false
		$script:IcaclsExit = 0
		$script:ServiceControlExit = 0
		$script:CurrentDescriptor = $script:Descriptor
		$script:ServiceControlCalls = [Collections.Generic.List[object]]::new()
		$script:Registered = $null

		$params = @{ InstallFolder = $script:Paths.Install; BackupFolder = $script:Paths.Backup; ServiceName = 'TestService'; StateFolder = $script:Paths.State }
		. $script:InstallScript @params

		Mock Write-Step {}
		Mock Write-Warning {}
		Mock Test-Administrator { $true }
		Mock Get-ServiceEnvironmentEntry {}
		Mock Get-Service { [pscustomobject]@{ Name = 'TestService' } }
		Mock Get-LocalUser { if ($script:UserExists) { [pscustomobject]@{ SID = [pscustomobject]@{ Value = $script:Sid } } } }
		Mock New-LocalUser { $script:UserExists = $true }
		Mock Set-LocalUser {}
		Mock Unregister-ScheduledTask {}
		Mock New-ScheduledTaskAction { 'action' }
		Mock New-ScheduledTaskTrigger { 'trigger' }
		Mock New-ScheduledTaskSettingsSet { 'settings' }
		Mock Register-ScheduledTask { $script:Registered = @{ TaskName = $TaskName; User = $User; RunLevel = $RunLevel; Password = $Password } }
		Mock Invoke-IcaclsTool { $script:IcaclsExit }
		Mock Add-BatchLogonRight {}
		Mock Invoke-ServiceControl {
			$script:ServiceControlCalls.Add($Arguments)
			if ($Arguments[0] -eq 'sdshow') { return [pscustomobject]@{ Output = @('', $script:CurrentDescriptor, ''); ExitCode = 0 } }
			[pscustomobject]@{ Output = @('[SC] SetServiceObjectSecurity SUCCESS'); ExitCode = $script:ServiceControlExit }
		}
	}

	Context 'the right to log on as a batch job' {
		It 'gives it to the account before it registers the task, which Windows does not start without it' {
			# Arrange.
			$script:RegisteredBefore = $null
			Mock Add-BatchLogonRight { $script:RegisteredBefore = [bool] $script:Registered }

			# Act.
			Install-DeployTask

			# Assert.
			Should -Invoke Add-BatchLogonRight -Times 1 -Exactly -ParameterFilter { $Sid -eq $script:Sid }
			$script:RegisteredBefore | Should -BeFalse
			$script:Registered | Should -Not -BeNullOrEmpty
		}

		It 'does not register the task when it cannot be given' {
			# Arrange.
			Mock Add-BatchLogonRight { throw 'Access is denied.' }

			# Act and assert.
			{ Install-DeployTask } | Should -Throw '*Access is denied*'
			$script:Registered | Should -BeNullOrEmpty
		}

		It 'is not given with -WhatIf' {
			# Arrange.
			$script:UserExists = $true

			# Act.
			Install-DeployTask -WhatIf

			# Assert.
			Should -Invoke Add-BatchLogonRight -Times 0 -Exactly
		}
	}

	Context 'a first installation' {
		It 'creates the account, grants the rights and registers the task' {
			# Act.
			Install-DeployTask

			# Assert.
			Should -Invoke New-LocalUser -Times 1 -Exactly -ParameterFilter { $Name -eq 'svc-nlbe-deploy' }
			Should -Invoke Set-LocalUser -Times 0 -Exactly
			Should -Invoke Register-ScheduledTask -Times 1 -Exactly
			$script:Registered['TaskName'] | Should -Be 'NLBE-Bot deploy'
			$script:Registered['User'] | Should -BeLike '*\svc-nlbe-deploy'
			$script:Registered['RunLevel'] | Should -Be 'Limited'
			$script:Registered['Password'] | Should -Match '^[A-Za-z0-9]{32}aA1!$'
		}

		It 'copies the scripts to a folder that only administrators may change' {
			# Act.
			Install-DeployTask

			# Assert.
			$bin = Join-Path $script:Paths.State 'bin'
			Test-Path (Join-Path $bin 'Deploy-NlbeBot.ps1') | Should -BeTrue
			Test-Path (Join-Path $bin 'NlbeDeploy.Functions.ps1') | Should -BeTrue
			Should -Invoke Invoke-IcaclsTool -Times 1 -Exactly -ParameterFilter {
				$Arguments[0] -eq $bin -and $Arguments -contains '/inheritance:r' -and $Arguments -contains '*S-1-5-32-544:(OI)(CI)F' -and ($Arguments[-1] -like '*:(OI)(CI)RX')
			}
		}

		It 'gives the account modify rights on the three folders, and no more' {
			# Act.
			Install-DeployTask

			# Assert.
			foreach ($path in $script:Paths.State, $script:Paths.Backup, $script:Paths.Install) {
				Test-Path $path | Should -BeTrue
				Should -Invoke Invoke-IcaclsTool -Times 1 -Exactly -ParameterFilter { $Arguments[0] -eq $path -and $Arguments[1] -eq '/grant' -and $Arguments[2] -like '*:(OI)(CI)M' }
			}
		}

		It 'allows the account to query, start and stop the service only' {
			# Act.
			Install-DeployTask

			# Assert.
			$sdset = $script:ServiceControlCalls | Where-Object { $_[0] -eq 'sdset' }
			$sdset | Should -Not -BeNullOrEmpty
			$sdset[1] | Should -Be 'TestService'
			$sdset[2] | Should -Be "D:(A;;CCLCSWRPWPDTLOCRRC;;;SY)(A;;CCDCLCSWRPWPDTLOCRSDRCWDWO;;;BA)(A;;CCLCSWRPWPLOCRRC;;;$script:Sid)S:(AU;FA;CCDCLCSWRPWPDTLOCRSDRCWDWO;;;WD)"
		}

		It 'runs the updater from the copied scripts with the given folders' {
			# Arrange.
			$ReadyTimeoutSeconds = 240
			Mock New-ScheduledTaskAction { $script:ActionArguments = $Argument; 'action' }

			# Act.
			Install-DeployTask

			# Assert.
			$script:ActionArguments | Should -BeLike "*-File `"$(Join-Path (Join-Path $script:Paths.State 'bin') 'Deploy-NlbeBot.ps1')`"*"
			$script:ActionArguments | Should -BeLike "*-InstallFolder `"$($script:Paths.Install)`"*-BackupFolder `"$($script:Paths.Backup)`"*-ServiceName `"TestService`"*-StateFolder `"$($script:Paths.State)`"*-ReadyTimeoutSeconds 240"
			Should -Invoke New-ScheduledTaskTrigger -Times 2 -Exactly
		}

		It 'runs the task at a normal priority, not at the background priority Windows uses by default' {
			# Act.
			Install-DeployTask

			# Assert.
			Should -Invoke New-ScheduledTaskSettingsSet -Times 1 -Exactly -ParameterFilter { $Priority -eq 4 }
		}

		It 'does not warn when the service has no secrets in its registry key' {
			# Act.
			Install-DeployTask

			# Assert.
			Should -Invoke Write-Warning -Times 0 -Exactly
		}
	}

	Context 'running it again' {
		BeforeEach {
			$script:UserExists = $true
			$script:CurrentDescriptor = "D:(A;;CCLCSWRPWPDTLOCRRC;;;SY)(A;;CCLCSWRPWPLOCRRC;;;$script:Sid)S:(AU;FA;CCDCLCSWRPWPDTLOCRSDRCWDWO;;;WD)"
		}

		It 'replaces the password of an existing account and does not create it' {
			# Act.
			Install-DeployTask

			# Assert.
			Should -Invoke Set-LocalUser -Times 1 -Exactly
			Should -Invoke New-LocalUser -Times 0 -Exactly
			Should -Invoke Register-ScheduledTask -Times 1 -Exactly
		}

		It 'leaves the service alone when the account may already control it' {
			# Act.
			Install-DeployTask

			# Assert.
			@($script:ServiceControlCalls | Where-Object { $_[0] -eq 'sdset' }).Count | Should -Be 0
			Should -Invoke Write-Step -ParameterFilter { $Message -like '*already may query, start and stop*' }
		}
	}

	Context 'a warning' {
		It 'warns when the registry key of the service can hold a secret, with the name and without the value' {
			# Arrange.
			Mock Get-ServiceEnvironmentEntry { 'APPDATA=C:\Profile'; 'NLBEBot__DiscordToken=s3cret=='; 'l00se' }

			# Act.
			Install-DeployTask

			# Assert.
			Should -Invoke Write-Warning -Times 1 -Exactly -ParameterFilter { $Message -like '*(NLBEBot__DiscordToken, an entry without a name)*' }
			Should -Invoke Write-Warning -Times 0 -Exactly -ParameterFilter { $Message -match 's3cret|l00se|APPDATA' }
		}

		It 'does not warn when the registry key of the service only holds the folder of its settings' {
			# Arrange.
			Mock Get-ServiceEnvironmentEntry { 'APPDATA=C:\Profile' }

			# Act.
			Install-DeployTask

			# Assert.
			Should -Invoke Write-Warning -Times 0 -Exactly
		}
	}

	Context '-WhatIf' {
		It 'changes nothing and needs no administrator' {
			# Arrange.
			Mock Test-Administrator { $false }

			# Act.
			Install-DeployTask -WhatIf

			# Assert.
			Should -Invoke New-LocalUser -Times 0 -Exactly
			Should -Invoke Set-LocalUser -Times 0 -Exactly
			Should -Invoke Invoke-IcaclsTool -Times 0 -Exactly
			Should -Invoke Invoke-ServiceControl -Times 0 -Exactly
			Should -Invoke Register-ScheduledTask -Times 0 -Exactly
			Test-Path $script:Paths.State | Should -BeFalse
			Test-Path $script:Paths.Backup | Should -BeFalse
		}

		It 'still shows the service step for an account that exists' {
			# Arrange.
			$script:UserExists = $true

			# Act.
			Install-DeployTask -WhatIf

			# Assert.
			Should -Invoke Invoke-ServiceControl -Times 0 -Exactly
			Should -Invoke Set-LocalUser -Times 0 -Exactly
		}
	}

	Context '-Uninstall' {
		It 'removes the task and leaves the account, the rights and the folders' {
			# Arrange.
			$Uninstall = $true

			# Act.
			Install-DeployTask

			# Assert.
			Should -Invoke Unregister-ScheduledTask -Times 1 -Exactly -ParameterFilter { $TaskName -eq 'NLBE-Bot deploy' }
			Should -Invoke New-LocalUser -Times 0 -Exactly
			Should -Invoke Invoke-IcaclsTool -Times 0 -Exactly
			Test-Path $script:Paths.State | Should -BeFalse
		}

		It 'only describes it with -WhatIf' {
			# Arrange.
			$Uninstall = $true

			# Act.
			Install-DeployTask -WhatIf

			# Assert.
			Should -Invoke Unregister-ScheduledTask -Times 0 -Exactly
		}
	}

	Context 'a refusal' {
		It 'needs an administrator' {
			# Arrange.
			Mock Test-Administrator { $false }

			# Act and assert.
			{ Install-DeployTask } | Should -Throw '*elevated PowerShell 7*'
			Should -Invoke New-LocalUser -Times 0 -Exactly
		}

		It 'needs absolute paths' {
			# Arrange.
			$BackupFolder = 'relative/backup'

			# Act and assert.
			{ Install-DeployTask } | Should -Throw "*'relative/backup' is not an absolute path*"
		}

		It 'does not accept a state folder inside the install folder' {
			# Arrange.
			$StateFolder = Join-Path $script:Paths.Install 'state'

			# Act and assert.
			{ Install-DeployTask } | Should -Throw '*must not be inside the install folder*'
			Should -Invoke New-LocalUser -Times 0 -Exactly
		}

		It 'needs an installed bot' {
			# Arrange.
			Remove-Item -LiteralPath $script:Paths.Install -Recurse

			# Act and assert.
			{ Install-DeployTask } | Should -Throw '*The install folder does not exist*'
		}

		It 'needs the service to exist' {
			# Arrange.
			Mock Get-Service {}

			# Act and assert.
			{ Install-DeployTask } | Should -Throw "*The service 'TestService' does not exist*"
		}

		It 'stops when icacls fails' {
			# Arrange.
			$script:IcaclsExit = 5

			# Act and assert.
			{ Install-DeployTask } | Should -Throw '*icacls failed*'
			Should -Invoke Register-ScheduledTask -Times 0 -Exactly
		}

		It 'stops when the security descriptor of the service cannot be read' {
			# Arrange.
			$script:CurrentDescriptor = 'no descriptor'

			# Act and assert.
			{ Install-DeployTask } | Should -Throw '*Could not read the security descriptor of TestService*'
			Should -Invoke Register-ScheduledTask -Times 0 -Exactly
		}

		It 'stops when the security descriptor of the service cannot be changed' {
			# Arrange.
			$script:ServiceControlExit = 5

			# Act and assert.
			{ Install-DeployTask } | Should -Throw '*sc.exe sdset failed for TestService*'
			Should -Invoke Register-ScheduledTask -Times 0 -Exactly
		}

		It 'does not accept an account name that is not a valid name' {
			# Act and assert.
			{ . $script:InstallScript -InstallFolder $script:Paths.Install -BackupFolder $script:Paths.Backup -ServiceName 'TestService' -StateFolder $script:Paths.State -AccountName 'bad name!' } | Should -Throw
		}
	}
}

Describe 'the helpers of the installer' {
	BeforeEach {
		. $script:InstallScript -InstallFolder (Join-Path $TestDrive 'install') -BackupFolder (Join-Path $TestDrive 'backup') -ServiceName 'TestService' -StateFolder (Join-Path $TestDrive 'state')
	}

	It 'generates a different password that meets the complexity rules each time' {
		# Act.
		$first = Get-RandomPassword
		$second = Get-RandomPassword

		# Assert.
		$first | Should -Match '^[A-Za-z0-9]{32}aA1!$'
		$first | Should -Not -Be $second
	}

	It 'writes a step to the information stream' {
		# Act.
		$output = Write-Step 'A step.' 6>&1

		# Assert.
		"$output" | Should -Be 'A step.'
	}

	It 'knows whether it runs as administrator' {
		# Act and assert.
		Test-Administrator | Should -BeOfType [bool]
	}

	It 'finds no environment value for a service that does not exist' {
		# Act and assert.
		Get-ServiceEnvironmentEntry 'NoSuchTestService' | Should -BeNullOrEmpty
	}

	It 'does not give the batch logon right to something that is not an account' {
		# Act and assert.
		{ Add-BatchLogonRight -Sid 'no SID' } | Should -Throw
	}

	It 'runs icacls' -Skip:(-not $IsWindows) {
		# Act and assert.
		Invoke-IcaclsTool @('/?') | Should -Be 0
	}

	It 'runs sc.exe' -Skip:(-not $IsWindows) {
		# Act.
		$result = Invoke-ServiceControl @('query', 'NoSuchTestService')

		# Assert.
		$result.ExitCode | Should -Not -Be 0
		$result.Output | Should -Not -BeNullOrEmpty
	}
}
