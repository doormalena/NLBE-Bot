# NLBE-Bot

[![CI](https://github.com/doormalena/NLBE-Bot/actions/workflows/ci.yml/badge.svg)](https://github.com/doormalena/NLBE-Bot/actions/workflows/ci.yml)
[![Quality Gate Status](https://sonarcloud.io/api/project_badges/measure?project=NLBE-Bot&metric=alert_status)](https://sonarcloud.io/summary/new_code?id=NLBE-Bot)
[![Latest release](https://img.shields.io/github/v/release/doormalena/NLBE-Bot)](https://github.com/doormalena/NLBE-Bot/releases/latest)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)

A Discord bot for the NLBE World of Tanks Blitz community server. It runs as a Windows service and uses the Wargaming World of Tanks Blitz API, WotInspector and BlitzKit.

## Contents

- [Features](#features)
- [Requirements](#requirements)
- [Installation](#installation)
  - [Automatic updates](#automatic-updates)
- [Configuration](#configuration)
- [Logs and monitoring](#logs-and-monitoring)
- [Documentation](#documentation)
- [Development](#development)
- [Releasing](#releasing)
- [License](#license)

## Features

- **Member management:** welcomes new members, links their Discord account to their in-game player, gives them the member role after they accept the rules, and checks every day that nicknames still match their World of Tanks Blitz player.
- **Catching up after downtime:** on startup and after a reconnect, the bot registers members who joined while it was offline and resumes interrupted registrations without asking again, lists members who waited too long in the Bot Notifications channel, accepts the rules for members who reacted meanwhile, handles the tank the weekly event winner chose meanwhile, and reads the replays it missed (see [Catching up after downtime](docs/user-management.md#catching-up-after-downtime)).
- **Replays and Hall of Fame:** posts the results of uploaded `.wotbreplay` files and WotInspector links and keeps the Hall of Fame per tier up to date (see [Replays and the Hall of Fame](docs/replays-and-hall-of-fame.md)).
- **Player and clan info:** `nlbe user`, `nlbe userlist`, `nlbe playerinfo`, `nlbe clan`, `nlbe clanmembers` (see the [command reference](docs/commands.md)).
- **Other commands:** `nlbe map`, `nlbe bonuscode`. Run `nlbe help` in Discord, or see the [command reference](docs/commands.md), for the full list.
- **Moderation:** `nlbe ignore` stops the bot's commands or events, and the Bot Notifications channel shows its errors (see the [moderator guide](docs/moderation.md)).
- **Optional features**, off by default: polls, reaction tools, tournaments and the weekly event (see [Feature switches](#feature-switches), the [weekly event](docs/weekly-event.md) and [tournaments and polls](docs/tournaments-and-polls.md) guides).

Commands have English names; the former Dutch names still work as aliases. The bot answers in Dutch.

## Requirements

- Windows with the [.NET 11 Runtime](https://dotnet.microsoft.com/download/dotnet/11.0), installed before you deploy or update the bot
- A Discord application with a bot token, see the [Discord application setup guide](docs/discord-application-setup-guide.md)
- A Wargaming application of type **Server** from the [Wargaming developer room](https://developers.wargaming.net/applications/), with the public IP addresses of the server registered

## Installation

1. Download `NLBE-Bot-<version>-win-x64.zip` from the [latest release](https://github.com/doormalena/NLBE-Bot/releases/latest) and extract it to `C:\ProgramData\NLBEBot\`.
2. Check the configuration, see [Configuration](#configuration).
3. In PowerShell as an administrator, register the Windows service. The service restarts itself one minute after a crash.

	```pwsh
	sc.exe create "NLBE-Bot" binpath= "C:\ProgramData\NLBEBot\NLBE-Bot.exe" start= auto
	sc.exe failure "NLBE-Bot" reset= 86400 actions= restart/60000
	```

4. Run the service as its own low-privilege account and set its secrets with `tools\service\Set-NlbeServiceAccount.ps1`, see [Secrets](#secrets). The service must exist first.
5. Start the service: `sc.exe start "NLBE-Bot"`.
6. Check the log (see [Logs and monitoring](#logs-and-monitoring)): it shows the public IP address, which must be allowed in the Wargaming application.

**Upgrading from a version before .NET 11:** install the [.NET 11 Runtime](https://dotnet.microsoft.com/download/dotnet/11.0) on the server before deploying, because the package is framework-dependent and will not start without it.

To update:

1. Verify the package before you use it, see [Verifying a package](#verifying-a-package). Stop when the verification fails.
2. Stop the service: `sc.exe stop "NLBE-Bot"`.
3. Back up the whole folder (for example copy it next to it with the date in the name). It holds `botstate.json` and the logs, which the package does not.
4. Remove the files of the old version that the new one does not use. An older version can leave files behind, such as DLLs that moved into the .NET shared framework; they are not overwritten, and can make the bot fail to start or load the wrong version. The safe way is to extract the new release into an emptied folder, keeping only `botstate.json`, `botstate.json.bak` and the `hof-backups\` and `logs\` folders of the old one. Alternatively, compare the folder with the contents of the package and delete what is not in it.
5. Extract the new release into the folder. The package contains `appsettings.json` and `appsettings.Production.json`, so **changes made to these files on the server are overwritten**. The production configuration is kept in the repository: `appsettings.Production.json` there is what is deployed, so make a change (an ID, a log level) in the repository and release it instead of on the server. If you must change something on the server temporarily (for example a log level), write it down and put it back after every update, or use an environment variable (see [Configuration](#configuration)), which is not overwritten.
6. Start the service: `sc.exe start "NLBE-Bot"`, and check the log.

Keep `botstate.json`: it holds the bot's runtime state, including whether commands or events are ignored. `botstate.json.bak` is the version before it, which the bot uses (with an error in the log) when `botstate.json` is incomplete. To start with an empty state, remove `botstate.json` while the service is stopped. `blitzkit-tanks.pb` is a copy of BlitzKit's tank list that the bot refreshes itself; without it, the bot downloads it again. `hof-backups\` holds the backups of the Hall of Fame that the bot makes every day, and before a command changes the Hall of Fame; `nlbe restorehof` puts one back. When the [automatic updates](#automatic-updates) are installed, these manual steps are only a fallback.

### Automatic updates

A small updater on the server (`tools/deploy/Deploy-NlbeBot.ps1`) installs a new release a few minutes after it is published, so the manual steps above are only a fallback. It pulls from GitHub, so the server needs no inbound access, and the repository holds nothing about the server: every location is a parameter. Each run it:

1. asks the public GitHub API for the latest release (no token) and stops when that version is installed, older, or failed before;
2. downloads the package and installs it only when its build attestation (GitHub artifact attestation, [#87](https://github.com/doormalena/NLBE-Bot/issues/87)) verifies (`gh attestation verify`, signed by the release workflow on `main`);
3. checks that the archive is complete and that the .NET runtime in `NLBE-Bot.runtimeconfig.json` is installed, before anything is stopped;
4. stops the service, backs up the program folder (not `logs\`; the last 5 backups are kept), replaces the program files and removes the files that are not in the package. It never touches `botstate.json` (and its `.bak` and `.tmp`), `deploy-status.json`, `blitzkit-tanks.pb`, `hof-backups\` or `logs\`;
5. starts the service and waits for `Client (v<version>) is ready to process events` in the bot's log. When that does not appear within `-ReadyTimeoutSeconds` (default 180), it restores the backup and starts the previous version again;
6. writes the outcome (`updated`, `rolled-back` or `refused`, with a reason code) and a fingerprint of the deployment scripts that ran to `deploy-status.json` in the program folder. The bot reports the outcome in the Bot Notifications channel, and warns there when the scripts are older than those of the new version.

It logs every step to `logs\nlbe-deploy-yyyyMMdd.log` in the format of the bot's own log files (kept 30 days), and the [daily log review](#logs-and-monitoring) reads it too. Its state (the versions that failed, so a broken release is not retried every 5 minutes) is in its own folder, not in the program folder. A newer release, or a run with `-Version`, clears it. Exit codes: 0 done or nothing to do, 1 error, 2 GitHub could not be reached (retried), 3 release refused, 4 rolled back, 5 rollback failed (act by hand), 9 another run is busy.

**Installing the GitHub CLI** for all users. `winget` is not available on Windows Server, so use the MSI from the GitHub CLI releases. In an elevated PowerShell 7:

```pwsh
# Find the latest 64-bit MSI and download it.
$release = Invoke-RestMethod https://api.github.com/repos/cli/cli/releases/latest
$asset = $release.assets | Where-Object name -like 'gh_*_windows_amd64.msi'
$msi = Join-Path $env:TEMP $asset.name
Invoke-WebRequest $asset.browser_download_url -OutFile $msi
# Status must be Valid (signed by GitHub); do not install it otherwise.
Get-AuthenticodeSignature $msi | Format-List Status, SignerCertificate
# Install for the whole machine (C:\Program Files\GitHub CLI, on the system PATH).
Start-Process msiexec.exe -ArgumentList "/i `"$msi`" /qn ALLUSERS=1" -Wait
Remove-Item $msi
```

In a new PowerShell window, `gh --version` must work and `where.exe gh` must show `C:\Program Files\GitHub CLI\gh.exe`. `gh` does not update itself; run the same commands again now and then.

**Installing the updater** (once, in an elevated PowerShell 7, from a copy of `tools\deploy\`; the repository is not needed; needs the GitHub CLI above, no sign-in):

```pwsh
# Look first: -WhatIf lists every change without making it.
.\tools\deploy\Install-NlbeDeployTask.ps1 -InstallFolder <InstallFolder> -BackupFolder <BackupFolder> `
	-ServiceName <ServiceName> -StateFolder <StateFolder> -WhatIf
# Then run it for real (it is safe to repeat).
.\tools\deploy\Install-NlbeDeployTask.ps1 -InstallFolder <InstallFolder> -BackupFolder <BackupFolder> `
	-ServiceName <ServiceName> -StateFolder <StateFolder>
```

`<BackupFolder>` and `<StateFolder>` must be outside `<InstallFolder>`. The script:

- creates a local account (`svc-nlbe-deploy`, or `-AccountName`) with a random password that nobody sees: it is handed to the task and discarded (a repeat run sets a new one). The account is not an administrator and not the bot's account;
- copies the scripts to `<StateFolder>\bin`, where only administrators can write, so the account cannot change the code the task runs;
- gives the account **Modify** on `<InstallFolder>`, `<BackupFolder>` and `<StateFolder>`, and nothing else;
- adds an entry for the account to the service's security descriptor (`sc.exe sdset`), allowing it to query, start and stop that one service (`CCLCSWRPWPLOCRRC`), not to reconfigure, delete or change the permissions of it;
- gives the account the right *Log on as a batch job*, without which Windows never starts the task;
- registers the task `NLBE-Bot deploy` (every 5 minutes and at startup, at normal priority, one instance at a time, 30 minutes at most) to run as that account.

The account has **no access to the bot's secrets** ([#33](https://github.com/doormalena/NLBE-Bot/issues/33)): not to the service account's profile with the user secrets (`Set-NlbeServiceAccount.ps1` restricts it to SYSTEM, the administrators and `NT SERVICE\NLBE-Bot`), and the service's registry key must not hold an `Environment` value with them, because any local user can read that (the script warns when it can hold a secret, and names the settings; run `Set-NlbeServiceAccount.ps1` first). A value with only `APPDATA`, the folder of the user secrets, is fine. The updater itself uses no secrets: only public GitHub data. It works the same when the service runs as `NT SERVICE\NLBE-Bot`: the updater only queries, starts and stops the service, which is allowed by the service's own security descriptor and not by the account it runs as, and the files it writes in `<InstallFolder>` get the Modify rights of both accounts through inheritance.

Steps to do by hand, because they are risky to automate:

1. Deny the account interactive and remote sign-in: in the Local Security Policy under *User Rights Assignment*, add it to *Deny log on locally* and *Deny log on through Remote Desktop Services*. The account must keep *Log on as a batch job*, and must not be covered by *Deny log on as a batch job*. In a domain, a group policy that sets one of these rights replaces the local setting at its next refresh; add the account in that policy then.
2. Check that `gh` works for the account: it must be in the PATH of all users and needs no sign-in. The updater keeps `gh`'s cache in `<StateFolder>\gh`.
3. Run the updater once by hand with `-WhatIf` as that account (or as an administrator), and look at the log.

**Deploying or rolling back by hand** is one command (also when the version is older, or failed before; the updater then holds automatic updates until a release newer than the latest one appears):

```pwsh
.\tools\deploy\Deploy-NlbeBot.ps1 -InstallFolder <InstallFolder> -BackupFolder <BackupFolder> `
	-ServiceName <ServiceName> -StateFolder <StateFolder> -Version 3.8.31
```

Releases from before attestations existed cannot be verified and are refused; add `-AllowUnattested` (only with `-Version`, logged as a warning) when you trust that version. The backups in `<BackupFolder>` (`NLBE-Bot-v<version>-<time>`) hold the whole program folder except `logs\`. A release that is refused or rolled back is reported in Bot Notifications and stays in the updater's list of failed versions until a newer release appears.

**Updating the deployment scripts:** the updater never replaces its own code. The release package has the scripts of that version in `tools\deploy\`, but only so that the bot can compare them with the ones the updater ran: after an update with other scripts, it posts a warning in Bot Notifications. **Never run the scripts from the bot's program folder** (`<InstallFolder>\tools\deploy`): the updater's account can write there, so anything that changes them would run with your administrator rights. Only run them from the folder that `Update-NlbeDeployScripts.ps1` maintains.

The warning has limits. It comes after the first deployment with old scripts, not before it. It does not notice a change in only `Install-NlbeDeployTask.ps1` or `Update-NlbeDeployScripts.ps1`, because the updater does not run those; the release notes have to name such a change. It cannot tell older scripts from newer ones, only that they differ. And it shows that a copy is old, not that someone changed the scripts on purpose. An updater from before the fingerprint existed always counts as outdated.

When a release changes the scripts, an administrator updates the copy on the server with `Update-NlbeDeployScripts.ps1`. The first time, copy `tools\deploy\` of the repository to the server by hand, to a folder where only administrators can write: outside `<InstallFolder>` and `<StateFolder>`, because the updater's account can write there. After that, the script also updates itself. In an elevated PowerShell 7, from that folder:

```pwsh
# Look first: -WhatIf verifies the release and shows which scripts would change.
.\Update-NlbeDeployScripts.ps1 -StateFolder <StateFolder> -WhatIf
# Then run it for real (it is safe to repeat).
.\Update-NlbeDeployScripts.ps1 -StateFolder <StateFolder>
```

It takes the scripts from the latest release, or from the one named by `-Version`. Before it changes anything, it verifies the attestation of that release's package for the commit of the release (it needs the GitHub CLI, no sign-in), and checks each script against that commit. It then:

- updates the scripts in its own folder (or `-Folder`) and, when the scheduled task is installed, the copy in `<StateFolder>\bin`. The access rights stay the same, and a script that the release does not have is left alone;
- keeps the previous scripts in `previous-scripts\` in its own folder, and puts everything back when a replacement fails;
- stops when a deployment is running (only with `-StateFolder`);
- says when `Install-NlbeDeployTask.ps1` changed. Run that script again then, as described below.

**Running the installer again** gives the account a new password and registers the task again. Switch the task off first and wait until no update is running, so an update is not interrupted. In an elevated PowerShell 7:

```pwsh
Disable-ScheduledTask -TaskName 'NLBE-Bot deploy'
# Switching the task off does not stop an update that is running: wait for it.
while (Get-Process pwsh -IncludeUserName | Where-Object UserName -like '*\svc-nlbe-deploy') { Start-Sleep 2 }
```

Then run `Install-NlbeDeployTask.ps1` with the same parameters as before. It switches the task on again.

The script reads the scripts from the tag of a release, so a change to them on `main` reaches the server only with the next release. Merge a change that the server needs soon without the `no-release` scope, or release it by running the **Release** workflow by hand (see [Merging without a release](#merging-without-a-release)).

It never touches the bot, its service or the scheduled task. Do not use `-Version` to go back to old scripts without a reason: they can lack a check or a protection that a newer release relies on.

## Configuration

Settings are read from `appsettings.json`, then `appsettings.{Environment}.json`, then environment variables. The Windows service runs in the `Production` environment. The bot validates its configuration on startup and refuses to start, naming the setting, when a required value is missing.

### Secrets

Never put secrets in the `appsettings` files in the repository.

| Setting | Description |
| --- | --- |
| `NLBEBot:DiscordToken` | Bot token of the Discord application. |
| `NLBEBot:WotbApi:ApplicationId` | ID of the Wargaming application. |

The Windows service runs as the virtual account `NT SERVICE\NLBE-Bot` ([#33](https://github.com/doormalena/NLBE-Bot/issues/33)): it needs no password, has no rights outside its own folder, and is not an administrator. The secrets are in that account's [user secrets](https://learn.microsoft.com/aspnet/core/security/app-secrets) file, in the profile Windows creates for the account: `C:\Windows\ServiceProfiles\NLBE-Bot\AppData\Roaming\Microsoft\UserSecrets\a2a1dbc7-2786-42fe-9349-55d40d0b3123\secrets.json` (the id is in `NLBE-Bot.csproj`), which only SYSTEM, the administrators and that account can open. They are not in the service's registry key, which every local user can read, and not in the updater's reach.

Set this up once, in PowerShell 7 as an administrator, from a copy of `tools\service\` on the server (the repository is not needed; the service must exist):

```pwsh
# Look first: -WhatIf lists every change without making it.
.\tools\service\Set-NlbeServiceAccount.ps1 -WhatIf
# Then run it for real (it is safe to repeat). It asks for both secrets with hidden input and restarts the service.
.\tools\service\Set-NlbeServiceAccount.ps1
```

Parameters: `-ContentRoot` (default `C:\ProgramData\NLBEBot`), `-ServiceName` (default `NLBE-Bot`; also the name of the account and its profile folder), `-UserSecretsId` (default `a2a1dbc7-2786-42fe-9349-55d40d0b3123`, the bot's id; a test keeps it equal to the one in `NLBE-Bot.csproj`), `-ServiceProfilesFolder` (default `C:\Windows\ServiceProfiles`) and `-ResetSecrets`. The script:

- registers the Event Log source `.NET Runtime` (Application log) when it is missing: the bot's Event Log provider uses that default source, and a virtual account cannot create a source at runtime;
- gives the account **Modify** on `-ContentRoot` (`botstate.json`, `logs\`, `appsettings*.json`) and nothing else;
- sets the service to run as `NT SERVICE\NLBE-Bot` (`sc.exe config obj=`, with an unrestricted service SID);
- makes sure Windows has a profile for the account. Windows creates it the first time the service starts as that account, so when there is none yet the script starts the service once (the bot may stop at once without its secrets; that is expected). Never create the profile folder yourself: a folder Windows did not register makes it log the service on with a **temporary profile** (event 1511 in the Application log), whose `APPDATA` does not hold the secrets. The script moves such a folder aside (`NLBE-Bot.unregistered-<time>`), takes its secrets over and tells you to delete it afterwards;
- asks for the Discord token and the Wargaming application ID with hidden input. A secret is never an argument, is not shown and is not logged. A secret already in the file is kept; use `-ResetSecrets` to replace both (for example after regenerating the token). Other settings in the file are kept;
- restricts the secrets folder and file to SYSTEM, the administrators and the service account (read only), and checks the file's access list afterwards;
- removes the `Environment` value from the service's registry key (the old secrets, or an `APPDATA` override), only when the secrets file holds both secrets;
- restarts the service when it changed something.

Then check:

1. The log (`logs\nlbe-bot-yyyyMMdd.log`) shows the bot starting and connecting, and `botstate.json` and the log files are still written (the account has Modify on the folder).
2. A missing secret still fails fast: temporarily rename `secrets.json`, restart the service, and the log must name the missing setting (`NLBEBot:DiscordToken`); rename it back.
3. The service gets its own profile, not a temporary one: no new event 1511 from the User Profile Service in the Application log after a restart.
4. **Regenerate the Discord token** in the Discord developer portal (Bot, **Reset Token**) and run the script with `-ResetSecrets`: the old token was readable in the registry, so treat it as exposed. If the Wargaming application ID was readable too, you can create a new application and use its ID.

To check which settings are set without showing their values:

```pwsh
(Get-Content "C:\Windows\ServiceProfiles\NLBE-Bot\AppData\Roaming\Microsoft\UserSecrets\<UserSecretsId>\secrets.json" -Raw |
	ConvertFrom-Json).PSObject.Properties.Name
```

If a secret is missing or misspelled, the bot does not start and the log names the setting. Environment variables (`NLBEBot__DiscordToken`) still override the file, but do not use them for the service.
For development, use [user secrets](#development).

### Discord server

`appsettings.Production.json` holds the IDs of the NLBE server: `ServerId`, `BotUserId`, the channels in `ChannelIds` and the roles in `RoleIds`. IDs that only an optional feature uses are required only when that feature is enabled.

- `ServerId` is the server, not a channel. On startup the bot leaves every other server; if `ServerId` matches none of its servers, it logs an error and leaves none.
- `BotUserId` must be the user ID of the bot application whose token is used. The bot uses it to recognise its own messages, and logs an error on startup when it differs.
- After the downloads of the servers, the bot checks that the configured channels and roles exist, that it has the permissions it needs and that its role is above the roles it manages. Every problem is logged as a warning (see the [Discord application setup guide](docs/discord-application-setup-guide.md#6-required-discord-permissions)).
- Discord only lets a bot edit its own messages. After the bot application is replaced, run `nlbe migratehof` once (DiscordAdmin or Administrator) to repost the Hall of Fame messages as the new bot; until then, replays are not added to the Hall of Fame. The command first shows a preview and only changes something after the answer `ja` within 5 minutes. After a successful repost, the command also restores the Hall of Fame from the mastery replays channel: results with a Hall of Fame position that never reached it, and replay uploads the bot never finished (see [Replacing the bot application](docs/discord-application-setup-guide.md#replacing-the-bot-application)).

### Feature switches

| Setting | Default | Description |
| --- | --- | --- |
| `NLBEBot:Features:Polls` | `false` | `nlbe deputypoll`. |
| `NLBEBot:Features:ReactionTools` | `false` | `nlbe react` and `nlbe removereaction`. |
| `NLBEBot:Features:Tournaments` | `false` | Tournament announcements and the tournament commands. |
| `NLBEBot:Features:WeeklyEvent` | `false` | The weekly event and `nlbe weekly`. An event runs from one Wargaming weekly reset (Monday 12:00 UTC) to the next; the winner then chooses the next tank by private message until the first 08:00 (server time) at least 8 hours after being asked, otherwise the bot picks a random tier VIII, IX or X tech tree tank. |

A disabled feature ignores its Discord events, and its commands disappear from `nlbe help`.

### Other settings

| Setting | Default | Description |
| --- | --- | --- |
| `NLBEBot:ClanIds` | `[ 865, 48814 ]` | The Wargaming IDs of the NLBE clans. Only replays of their members get into the Hall of Fame. |
| `NLBEBot:DiscordTimeOutInSeconds` | `30` | How long the bot waits for a reply, such as a choice from a list. |
| `NLBEBot:NewPlayerWaitTimeInDays` | `1` | How long a new member has to answer the registration questions before being removed from the server. |
| `NLBEBot:Replays:MaxSizeInBytes` | `5242880` (5 MB) | The largest attachment read as a replay. Larger ones are refused before they are downloaded. |
| `NLBEBot:Replays:MaxConcurrentReads` | `2` | How many replays are read at the same time; others wait their turn (up to 2 minutes). |
| `NLBEBot:Replays:MaxPerMemberPerMinute` | `5` | How many replays one member can have read per minute. |
| `NLBEBot:Replays:DownloadTimeoutInSeconds`, `NLBEBot:Replays:UploadTimeoutInSeconds` | `30`, `60` | Timeouts of the download from Discord and the request to WotInspector (an upload, or getting a linked replay). |
| `NLBEBot:Alerts:*` | | Errors posted in Discord, see [Logs and monitoring](#logs-and-monitoring). |
| `NLBEBot:WotbApi:BaseUri`, `NLBEBot:WotInspectorApi:BaseUri` | EU endpoints | API addresses. |

## Logs and monitoring

- **Log files:** `logs\nlbe-bot-yyyyMMdd.log` in the application folder, kept for 30 days. Every entry starts with a timestamp; its further lines (such as a stack trace) are indented.
- **Windows Event Log:** warnings and errors. When the Event Log is not available (for example while Windows shuts down), its entries are dropped and the log file notes it once; the other logs are not affected.
- **Discord alerts:** errors are posted in the Bot Notifications channel. Configure this under `NLBEBot:Alerts` (`Enabled`, `MinimumLevel`, `ChannelId`, `MaxAlertsPerMinute`, `DuplicateWindowInMinutes`, `OutageThresholdInSeconds`). Alerts raised while the connection to Discord is lost are kept (up to 50) and posted after the reconnect as one summary with the duration of the connection loss. A connection loss without alerts is only reported when it lasted at least `OutageThresholdInSeconds` (default 60).
- **Daily log review:** [tools/log-review/Review-NlbeLogs.ps1](tools/log-review/Review-NlbeLogs.ps1) summarises the warnings and errors of the bot's logs and of the updater's `nlbe-deploy-*.log` files since its last run. Claude then proposes an issue for each new bug, which the script creates with the label `from-logs`. It runs from a scheduled task on a machine that can read the log folder; the folders are parameters (see the script for how to install it).

Log levels are set under `Logging:LogLevel` and are picked up without a restart. Production logs at `Debug` (set in `appsettings.Production.json`, which is part of the package): heartbeats, job checks and API calls are in the log files; the Event Log and the Discord alerts keep their own levels. For example, `"NLBE_Bot.Services.HallOfFameService": "Debug"` shows details for the Hall of Fame only.

To stop the bot's reactions to Discord events without stopping the service, use `nlbe ignore events` in Discord (see the [moderator guide](docs/moderation.md#stopping-the-bot-nlbe-ignore)). The [moderator guide](docs/moderation.md#common-alerts-and-warnings) also explains the alerts in Bot Notifications.

## Documentation

| Guide | Contents |
| --- | --- |
| [Commands](docs/commands.md) | All commands with arguments, aliases and who may use them. |
| [User management](docs/user-management.md) | Joining, registration, rules, leaving, the daily nickname check and catching up after downtime. |
| [Weekly event](docs/weekly-event.md) | The weekly event: scores, the winner and the choice of the next tank. |
| [Replays and the Hall of Fame](docs/replays-and-hall-of-fame.md) | What happens to a posted replay, why one is refused and the Hall of Fame commands. |
| [Tournaments and polls](docs/tournaments-and-polls.md) | Tournament sign-ups, the deputy poll and the reaction tools. |
| [Moderator guide](docs/moderation.md) | `nlbe ignore`, the alerts in Bot Notifications and the daily log review. |
| [Discord application setup guide](docs/discord-application-setup-guide.md) | Creating the Discord application, its permissions and replacing the bot application. |
| [Architecture](docs/architecture.md) | The design of the bot in diagrams. |

## Development

Requires the [.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0).

```pwsh
dotnet user-secrets set "NLBEBot:DiscordToken" "<token>" --project NLBE-Bot
dotnet user-secrets set "NLBEBot:WotbApi:ApplicationId" "<application id>" --project NLBE-Bot

dotnet build
dotnet test
dotnet run --project NLBE-Bot   # Development environment: appsettings.Development.json
```

Use a test Discord server and put its IDs in `appsettings.Development.json`.

| Project | Description |
| --- | --- |
| `NLBE-Bot` | The bot: Windows service host, commands, event handlers, jobs and services. |
| `WorldOfTanksBlitzApi` | Client for the Wargaming World of Tanks Blitz API and WotInspector. |
| `NLBE-Bot.Tests`, `WorldOfTanksBlitzApi.Tests` | MSTest unit tests. |
| `tools`, `tools.Tests` | PowerShell scripts and their Pester tests. |

`NLBE-Bot` and `WorldOfTanksBlitzApi` have a NuGet lock file (`packages.lock.json`) with the version and content hash of every package, including the ones other packages bring in. After you add, update or remove a package, run `dotnet restore` and commit the changed lock files: the workflows restore with `--locked-mode`, which fails when a lock file does not match its project. The test projects have no lock file on purpose: they are not released, and Dependabot does not update the lock files of projects that get a package through a project reference.

[CONTRIBUTING.md](CONTRIBUTING.md) describes how to make a change: the test-first approach, the commit messages and the checks a pull request must pass. [CLAUDE.md](CLAUDE.md) describes the architecture and conventions in more detail. The [architecture](docs/architecture.md) and [user management](docs/user-management.md) documents show the design in diagrams.

### PowerShell

The scripts live in `tools/`; their [Pester](https://pester.dev) tests live in `tools.Tests/`, mirroring `tools/` the way `NLBE-Bot.Tests` mirrors `NLBE-Bot` (`tools/deploy/Deploy-NlbeBot.ps1` is tested by `tools.Tests/deploy/Deploy-NlbeBot.Tests.ps1`). Install Pester 5 and [PSScriptAnalyzer](https://github.com/PowerShell/PSScriptAnalyzer) in the versions of `tools.Tests/requirements.psd1`, once and again when that file changes (PowerShell 7, from the repository root):

```pwsh
$modules = Import-PowerShellDataFile tools.Tests/requirements.psd1
$modules.Keys | ForEach-Object { Install-Module $_ -RequiredVersion $modules[$_] -Scope CurrentUser -Force -SkipPublisherCheck }
```

Then run the tests from VS Code (the *Pester Tests* extension) or from the repository root. The import matters when a newer Pester is installed too: PowerShell loads the newest, and Pester 6 fails some of the tests.

```pwsh
Import-Module Pester -RequiredVersion (Import-PowerShellDataFile tools.Tests/requirements.psd1).Pester
Invoke-Pester -Path tools.Tests -Output Detailed
Invoke-ScriptAnalyzer -Path . -Recurse -Settings PSScriptAnalyzerSettings.psd1
```

The **CI** workflow (`ci.yml`) runs four reusable workflows: `dotnet.yml` (build and test), `powershell.yml` and `windows.yml` side by side, then `sonarcloud.yml`. `powershell.yml` installs the same modules, runs `Invoke-ScriptAnalyzer` (an error fails the build, warnings do not) and every `*.Tests.ps1` under `tools.Tests/` (none is fine) with code coverage of `tools/**/*.ps1`, and uploads the coverage. SonarCloud analyses the PowerShell files itself. Its analysis starts in `dotnet.yml` (`sonarscanner begin`) and ends in `sonarcloud.yml`, which waits for `dotnet.yml` and `powershell.yml`; see the comments in the workflows. `windows.yml` runs the .NET and Pester tests again on Windows, where the bot runs, so the tests that need Windows run too; it reports nothing to SonarCloud.

The **Pull request** workflow (`linked-issue.yml`) checks that a pull request is linked to an issue; see [CONTRIBUTING.md](CONTRIBUTING.md#commits-and-pull-requests).

### Keeping dependencies up to date

Every dependency has a fixed version, so a build only changes with a commit. [Dependabot](.github/dependabot.yml) checks weekly and opens one pull request per group for the minor and patch updates, and a separate one for each major update. MSTest and `Microsoft.NET.Test.Sdk` are always updated together, because MSTest needs a minimum version of the other. Dependabot offers a new version only after 14 days, so a bad or malicious release can be found and withdrawn first. Security updates don't wait.

| Dependency | Version is in | Updated by |
| --- | --- | --- |
| NuGet packages | `*.csproj`, and `packages.lock.json` for the released projects | Dependabot |
| `dotnet-sonarscanner`, `dotnet-coverage` | `.config/dotnet-tools.json` (`dotnet tool restore`) | Dependabot |
| GitHub Actions | `.github/workflows/*.yml`, pinned to a commit SHA with the version in a comment | Dependabot |
| Pester, PSScriptAnalyzer | `tools.Tests/requirements.psd1` | By hand: Dependabot does not support the PowerShell Gallery |
| GitVersion | `versionSpec` in `dotnet.yml` and `release.yml` (keep them the same). Each major version of the `gittools/actions` only accepts [certain GitVersion versions](https://github.com/GitTools/actions/blob/main/docs/versions.md) | By hand |

The .NET SDK is the exception: the workflows use the latest 11.0 version. [`global.json`](global.json) is there for Dependabot, which can't read the projects without the .NET 11 SDK and installs the version named in that file. That version is a minimum: a newer installed 11.0 SDK is used instead, so it does not need an update for every patch.

Check the versions that are updated by hand now and then, for example when you merge a Dependabot pull request (`Find-Module Pester, PSScriptAnalyzer` shows the latest modules).

GitHub does not give Dependabot's pull requests the repository's Actions secrets. The SonarCloud steps only work there when `SONAR_TOKEN` also exists as a [Dependabot secret](https://github.com/doormalena/NLBE-Bot/settings/secrets/dependabot).

### Moving to a new major .NET version

Dependabot does not move the bot to a new major .NET version. It only offers that version of the packages that follow .NET, each in its own pull request. Don't merge such a pull request by itself: it is the sign to plan the whole move.

First install the new .NET Runtime on the server. The package does not contain it, so the bot can't start without it. Then change everything else together in one pull request:

- `TargetFramework` in the four `*.csproj` files
- `sdk.version` in `global.json`
- `dotnet-version` in `dotnet.yml`, `release.yml`, `sonarcloud.yml` and `windows.yml`
- the packages that follow .NET: `Microsoft.Extensions.*` and `Serilog.Extensions.Logging`
- both `packages.lock.json` files (run `dotnet restore`)
- the version in `README.md`, `CONTRIBUTING.md`, `CLAUDE.md` and `docs/architecture.md`

## Releasing

Every push to `main` runs the **Release** workflow (`.github/workflows/release.yml`). It calculates the version with GitVersion, runs the tests, builds the Windows package and tags the commit `v<version>`, so every merge gets its own version, except one [without a release](#merging-without-a-release). The run then waits for approval in the `release` environment: open the run in the Actions tab and choose **Review deployments** → **Approve**. After approval, a GitHub release is created for that tag with the package and generated release notes. The package of a push to `main` is attested (build provenance) by the `attest` job, the only job with `id-token` and `attestations` write permission, and the `release` job verifies that attestation before it creates the release; see [Verifying a package](#verifying-a-package). Reject the run, or leave it, to keep the version without a release. Publishing the release is also the signal to deploy: the [updater](#automatic-updates) on the server picks it up within minutes.

The version follows the commit messages since the last tag: `feat!:` or `BREAKING CHANGE:` → major, `feat:` → minor, any other commit → patch. When two merges land shortly after each other, the second run can calculate the version the first just tagged; its tag job then fails, and **Re-run all jobs** gives it the next version.

Only the newest version waits for approval. As soon as a newer version is ready for approval, GitHub cancels the `release` job of the older one (`concurrency` in `release.yml`); the older version keeps its tag, and the newer one contains its changes. So a merge while you are testing a version cancels its approval, and a merge just after an approval can interrupt a release that is still being published: check then that the release is complete. To publish an older version anyway, open its run, choose **Re-run failed jobs** and approve it. That cancels the newer version that waits in turn; re-run that one afterwards to publish it. GitHub allows a re-run until 30 days after the run first started.

### Merging without a release

A merge that does not change the package, such as documentation or tests, does not need a version. Give its pull request title the scope `no-release`, for example `docs(no-release): restructure the pull request template` (see [CONTRIBUTING.md](CONTRIBUTING.md#commits-and-pull-requests)). The Release workflow then still builds and tests the package, but creates no tag, attestation, approval request or release, and an older version that waits for approval keeps waiting.

The change is part of the next version, which counts its commit message too: a `feat(no-release):` followed by a `fix:` gives a minor version. To release a skipped change without a new commit, run the **Release** workflow by hand on `main` (Actions → **Release** → **Run workflow**); re-running the skipped run does not release it.

## Verifying a package

The release workflow attests every package it builds on `main`, except after a merge [without a release](#merging-without-a-release), with a [GitHub artifact attestation](https://docs.github.com/en/actions/security-for-github-actions/using-artifact-attestations/using-artifact-attestations-to-establish-provenance-for-builds) (build provenance, signed with Sigstore). It proves that the file was built by `.github/workflows/release.yml` of this repository from `main`, and was not replaced or altered afterwards. It is not an Authenticode signature: Windows does not show it. Verify the package with the [GitHub CLI](https://cli.github.com/) before you install it, and do not install it when the command fails:

```pwsh
gh attestation verify NLBE-Bot-<version>-win-x64.zip --repo doormalena/NLBE-Bot --signer-workflow github.com/doormalena/NLBE-Bot/.github/workflows/release.yml --source-ref refs/heads/main
```

This needs network access to GitHub and a signed-in CLI (`gh auth login`), or a `GH_TOKEN`: `gh` asks for a token for every online verification, even though the repository is public.

To verify without any GitHub account or token, download the attestation from the public API (no authentication needed) and verify offline with `--bundle`; `gh` still fetches the public Sigstore trusted root, which needs no login either. The API returns each bundle as a link to a Snappy-compressed JSON file, so the snippet below decompresses it (`gh` itself cannot download without a token):

```pwsh
$package = 'NLBE-Bot-<version>-win-x64.zip'
$digest = (Get-FileHash $package -Algorithm SHA256).Hash.ToLower()
$attestations = (Invoke-RestMethod "https://api.github.com/repos/doormalena/NLBE-Bot/attestations/sha256:$digest").attestations

function Expand-Snappy([byte[]] $s) { # Snappy block format
	$i = 0; $len = 0; $shift = 0
	do { $c = $s[$i++]; $len = $len -bor (([int] ($c -band 0x7f)) -shl $shift); $shift += 7 } while ($c -band 0x80)
	$o = New-Object byte[] $len; $p = 0
	while ($i -lt $s.Length) {
		$t = [int] $s[$i++]; $k = $t -band 3
		if ($k -eq 0) {
			$n = $t -shr 2
			if ($n -ge 60) { $e = $n - 59; $n = 0; for ($j = 0; $j -lt $e; $j++) { $n = $n -bor ([int] $s[$i++] -shl (8 * $j)) } }
			$n++; [Array]::Copy($s, $i, $o, $p, $n); $i += $n; $p += $n
		} else {
			if ($k -eq 1) { $n = (($t -shr 2) -band 7) + 4; $off = (($t -shr 5) -shl 8) -bor [int] $s[$i++] }
			elseif ($k -eq 2) { $n = ($t -shr 2) + 1; $off = [int] $s[$i] -bor ([int] $s[$i + 1] -shl 8); $i += 2 }
			else { $n = ($t -shr 2) + 1; $off = [int] $s[$i] -bor ([int] $s[$i + 1] -shl 8) -bor ([int] $s[$i + 2] -shl 16) -bor ([int] $s[$i + 3] -shl 24); $i += 4 }
			if ($off -le 0 -or $off -gt $p) { throw 'Corrupt attestation.' }
			for ($j = 0; $j -lt $n; $j++) { $o[$p] = $o[$p - $off]; $p++ }
		}
	}
	, $o
}

$bundles = foreach ($a in $attestations) {
	Invoke-WebRequest $a.bundle_url -OutFile bundle.sn
	[Text.Encoding]::UTF8.GetString((Expand-Snappy ([IO.File]::ReadAllBytes("$PWD\bundle.sn")))).Trim()
}
[IO.File]::WriteAllLines("$PWD\bundle.jsonl", [string[]] $bundles)

gh attestation verify $package --repo doormalena/NLBE-Bot --bundle bundle.jsonl --signer-workflow github.com/doormalena/NLBE-Bot/.github/workflows/release.yml --source-ref refs/heads/main
```

The command prints nothing and exits with 0 when the package verifies; a non-zero exit code means it does not. An offline verification compares the repository only by the name recorded in the attestation, so use the online command when you can.

The `release` job of the workflow runs the online verification before it publishes a package, so a release never contains a package without a valid attestation.


## Security

Found a vulnerability? Report it privately as described in the [security policy](SECURITY.md), not in a public issue.

## License

[MIT](LICENSE)
