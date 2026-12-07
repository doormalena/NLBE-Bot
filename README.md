# NLBE-Bot

## Installation

### On Windows

01. Download `NLBE-Bot-<version>-win-x64.zip` from the [latest release](https://github.com/doormalena/NLBE-Bot/releases/latest) and extract it to `C:\ProgramData\NLBEBot\`.
02. Install the latest .NET 10.0 Runtime from <https://dotnet.microsoft.com/en-us/download/dotnet/10.0>.	
03. Run PowerShell as an Administrator.
04. Register a Windows Service by executing the following commands:

	```pwsh
	sc create "NLBE-Bot" binpath="C:\ProgramData\NLBEBot\NLBE-Bot.exe"
	sc config "NLBE-Bot" start=auto
	```

### Configuration

  ``NLBEBot:DiscordToken`` --> create new app on https://discord.com/developers/applications using [Discord Application Setup Guide](docs/discord-application-setup-guide.md)
  ``NLBEBot:WotbApi:ApplicationId`` --> Create new app of type `Server` on https://developers.wargaming.net/applications/. Ensure all IP addresses of the running server are registered. Copy the ID into the configuration.

## Releasing

Every push to `main` runs the **Release** workflow (`.github/workflows/release.yml`). It calculates the version with GitVersion, runs the tests and builds the Windows package. The run then waits for approval in the `release` environment: open the run in the Actions tab and choose **Review deployments** → **Approve**. After approval the commit is tagged `v<version>` and a GitHub release is created with the package and generated release notes. Reject the run to skip a release.

The version follows the commit messages since the last tag: `feat!:` or `BREAKING CHANGE:` → major, `feat:` → minor, any other commit → patch.

