# Moderator guide

This guide is for the people who look after the bot on the Discord server: stopping the bot temporarily, reading the alerts in the Bot Notifications channel (`#bot-meldingen` on the NLBE server), and following the daily log review. It describes the behavior as built today. For the member flows, see [User management](user-management.md); for the setup of the Discord application, see the [Discord application setup guide](discord-application-setup-guide.md).

- [Stopping the bot: `nlbe ignore`](#stopping-the-bot-nlbe-ignore)
- [Alerts in the Bot Notifications channel](#alerts-in-the-bot-notifications-channel)
- [Common alerts and warnings](#common-alerts-and-warnings)
- [Daily log review](#daily-log-review)

## Stopping the bot: `nlbe ignore`

`nlbe ignore` has two switches. Each one toggles: run the same command again to undo it.

| Command | Effect |
|---|---|
| `nlbe ignore` | The bot ignores all commands except `nlbe ignore` itself. |
| `nlbe ignore events` (also `event`) | The bot ignores Discord events (new members, reactions, messages, uploaded replays, ...) and pauses the jobs (such as the daily nickname check, the weekly winner announcement and the daily check of the Hall of Fame tiers). When you turn it off again, the bot catches up on what it missed. |

Who may use it: members with the DiscordAdmin, Deputy, Administrator or TournamentDirectors role (`[RequireBotRoles]` on the `Ignore` command). Anyone else gets the answer "Geen toegang".

The bot confirms with this message (the second form when the switch is turned off again):

- `NLBE-Bot (v <version>) negeert nu de commando's!` / `... negeert nu de commando's niet meer!`
- `NLBE-Bot (v <version>) negeert nu de events!` / `... negeert nu de events niet meer!`

The change is logged at `Warning` ("Commands are now ignored by ..." or "Events are now ignored by ...").

### What stops and what keeps working

```mermaid
flowchart TD
    cmd(["A command"]) --> ign{"nlbe ignore<br/>(commands) is on?"}
    ign -->|no| roles["Normal role check, then the command runs"]
    ign -->|yes| isIgn{"Is it the ignore command?"}
    isIgn -->|yes| roles
    isIgn -->|no| quiet(["One pause reaction, no answer<br/>(Information log: 'ignored: commands are disabled')"])

    ev(["A Discord event"]) --> ie{"nlbe ignore events<br/>is on?"}
    ie -->|yes| dropped(["Dropped<br/>(Debug log: 'ignored: events are disabled')"])
    ie -->|no| srv{"Configured server?"}
    srv -->|no| dropped2(["Dropped"])
    srv -->|yes| handler(["The handler runs"])
```

| | `nlbe ignore` (commands) | `nlbe ignore events` |
|---|---|---|
| Commands | Stopped, except `nlbe ignore`. The bot reacts to the command message with one pause reaction (⏸️), without an answer, so members see that it is alive but not listening. If the bot may not add reactions there, it only logs a warning.  | Keep working. |
| Member flows: welcome and registration, rules acceptance, member update, leave | Keep working. | Stopped. |
| Replay uploads (results, Hall of Fame, weekly event scores), tournament sign-ups, other message and reaction handling | Keep working. | Stopped. |
| Catching up after downtime (missed registrations, rules acceptances, weekly event tank choice and replays) | Keeps working. | Skipped while events are ignored. It runs on startup, after a reconnect with a new session, and when events are turned back on. |
| Daily nickname check, the weekly winner announcement, and the daily backup and tier check of the Hall of Fame | Keep working. | Paused: each heartbeat skips the jobs (Debug log: 'Jobs skipped for this heartbeat: events are ignored'). They run again from the next heartbeat after events are turned back on; a job decides itself whether it is due. |
| Alerts in Bot Notifications | Keep working. | Keep working. |

Notes:

- Events that happen while events are ignored are lost. Discord does not keep them for the bot. The bot catches up on missed registrations, rules acceptances, the weekly event tank choice and replays on startup, after a reconnect with a new session, and when events are turned back on with `nlbe ignore events` (in the background, after the confirmation).
- Events from another server than `NLBEBot:ServerId` are always dropped.
- Both switches are saved in `botstate.json` next to the bot (`IgnoreCommands`, `IgnoreEvents`). They **survive a restart of the service**, so a bot that was stopped by hand stays stopped until a moderator turns it on again. The startup log shows the state: "Bot state loaded from ...: IgnoreEvents=..., IgnoreCommands=...".
- The ignore command is the only command that works while commands are ignored; otherwise there would be no way back.

### How to undo it

1. Post `nlbe ignore` (or `nlbe ignore events`) again in any channel the bot reads. The bot answers "... negeert nu de commando's niet meer!" (or "de events").
2. If nobody with a permitted role can post the command, set `IgnoreCommands` and `IgnoreEvents` to `false` in `botstate.json` while the service is stopped, then start it again.

## Alerts in the Bot Notifications channel

The bot posts its errors as embeds in the Bot Notifications channel (or in `NLBEBot:Alerts:ChannelId` when that is set), so moderators see problems without reading the log files.

```mermaid
flowchart LR
    code["Code logs an entry"] --> provider{"Level at or above<br/>Alerts:MinimumLevel<br/>(default Error)?"}
    provider -->|no| log["Log file only"]
    provider -->|yes| queue["Alert queue"]
    queue --> conn{"Connected to Discord?"}
    conn -->|no| keep["Kept for the summary<br/>after the reconnect"]
    conn -->|yes| thr{"AlertThrottle:<br/>duplicate in the window,<br/>or too many per minute?"}
    thr -->|yes| held["Held back and counted"]
    thr -->|no| post["Embed in Bot Notifications"]
    held -.-> sum["Later: 'Meldingen onderdrukt'<br/>or the footer of the next alert"]
```

What counts as an alert:

- Only log entries at or above `NLBEBot:Alerts:MinimumLevel`. The default is `Error`, so by default **warnings are not posted**: they are only in the log file and the Windows Event Log. A problem that needs a moderator is therefore logged as an error, not a warning; one that can repeat on every event (a missing channel or role) is an error only the first time and a warning after that. Set the level to `Warning` to also see warnings in Discord. The settings reload while the bot runs.
- Nothing is alerted from the bot's own alerting code, or while an alert is being posted, so a failing alert can never cause an alert loop.
- Errors that DSharpPlus recovers from itself (rate limits, a closed connection it reconnects) are not alerted. A close it does *not* recover from (for example code 4004 or 4014) is an error, and is alerted.
- With `Alerts:Enabled` set to `false` nothing is posted at all.

### An alert embed

| Part | Content |
|---|---|
| Title | The level and the class that logged it, for example `❌ Fout in WotbConnection`. Levels: `🛑 Kritieke fout`, `❌ Fout` (red), `⚠️ Waarschuwing` (orange). |
| Description | The log message, followed by the exception type and message in a code block when there is one. Cut off at 2000 characters. |
| Gebeurtenis | The event, command or job that was running, for example `MessageCreated`, `Startup:PermissionCheck` or `Job:VerifyServerNicknames`. |
| Correlatie-ID | Ties together all log lines of that one event, command or job. |
| Logbestand | The log file of that day (`logs\nlbe-bot-yyyyMMdd.log` in the bot's folder). Search it for the correlation ID to see everything that happened around the alert. |
| Footer | `N eerdere melding(en) onderdrukt.` when alerts were held back before this one. |

### Throttling and duplicates

`AlertThrottle` keeps the channel readable:

- The same alert (same class, message template and exception type, so a different member or ID does not make it new) is posted at most once per `DuplicateWindowInMinutes` (default 15).
- At most `MaxAlertsPerMinute` alerts are posted per minute (default 5).
- Alerts that are held back are counted. The count appears in the footer of the next posted alert, or, when no alert follows within a minute, as a separate embed: **Meldingen onderdrukt** - "N melding(en) zijn niet geplaatst omdat ze herhaald werden of er te veel tegelijk waren. Zie de logbestanden voor de details."

So a problem that keeps happening is shown once per 15 minutes; check the log file for how often.

### Connection loss: "Verbinding met Discord hersteld"

While the connection to Discord is lost, alerts cannot be posted. The bot keeps them (up to 50; beyond that they are only counted) and, once the connection is back, posts one summary:

- Title **Verbinding met Discord hersteld** with "Tijdens het verbindingsverlies van HH:mm:ss tot HH:mm:ss (duration): N melding(en)." and one line per distinct alert (time, level, class, message, the number of repeats as `(3×)`, event and correlation ID). Lines that do not fit are replaced by "N melding(en) niet getoond; zie het logbestand."
- A connection loss **without** alerts is reported (same title, no lines) only when it lasted at least `OutageThresholdInSeconds` (default 60). Shorter blips stay silent.
- The summary is red (❌) when one of the alerts is an error, otherwise orange (⚠️).
- Alerts that could not be posted because Discord was unreachable (no network, Discord down) are handled the same way, under the title **Eerder niet geplaatste meldingen**, and retried every minute. An alert that posting again can never fix (no access to the channel, channel gone, rejected message) is dropped with a warning in the log: "Alert could not be posted in channel ... and is dropped."

If the Bot Notifications channel itself is missing or the bot has no access, no alert can be posted. Check the log file for "Alert not posted" and "Alert could not be posted".

## Common alerts and warnings

Alerts (errors) show up in Bot Notifications. Everything a moderator has to act on (a configuration or permission problem, a member who needs help) is logged as an error, so it reaches Bot Notifications. Warnings are problems the bot recovered from itself: they are in the log file and the Windows Event Log, and in Bot Notifications only when `Alerts:MinimumLevel` is `Warning`. The log texts are in English.

| Level | Message (abbreviated) | Meaning | What to do |
|---|---|---|---|
| Error | `WotB API ... refused the request: INVALID_IP_ADDRESS` (also `INVALID_APPLICATION_ID`, `APPLICATION_IS_BLOCKED`). "Check the application ID and the allowed IP addresses of the Wargaming application." | Wargaming refuses the bot, so every lookup (registration, `nlbe user`, replays, clans) fails. | The startup log shows the public IP address ("Ensure the public IP address ... is allowed"). Add it in the Wargaming developer room, or fix the application ID (see [Secrets](../README.md#secrets)); restart the service after changing a secret. |
| Warning | `Public IP address unknown; ensure the server's public IP address is allowed ...` | The bot could not look up its own IP address at startup. | Find the server's public IP address yourself and compare it with the Wargaming application. |
| Warning | `WotB API ... is still rate limited after N attempts.` / `returned 5xx` | Wargaming is busy or down. | Usually passes by itself. Repeats: check the Wargaming status. |
| Warning | `WotInspector rejected replay ...` / `returned ... for replay` | WotInspector could not read the replay. The member is told so. | Often a broken or too new replay. If it happens for every replay, WotInspector is probably down. |
| Warning | `WotInspector replay ... rejected the request: 404` | A member posted a link to a replay that WotInspector does not have (any more). The member is told. | Nothing. |
| Error | `Permission check found N problem(s); see the errors above in the log file ...`, preceded by lines such as `The bot is missing the server permission(s) ...`, `... is missing the permission(s) ... in channel ...`, `Channel ... of setting ... does not exist in the server`, `Role ... of setting ... does not exist in the server`, `Role ... is not below the bot's highest role` | The check at startup (after the server has been downloaded) found a missing permission, channel or role, or a role the bot cannot manage. Only channels of enabled features are checked. | Follow the errors in the log file (the alert shows the first of each kind): give the bot's role the named permissions in that channel, fix the ID in `appsettings.Production.json`, or move the bot's role above the roles it manages. See [Required Discord permissions](discord-application-setup-guide.md#6-required-discord-permissions). Restart the service to run the check again. |
| Error | `The permission check failed.` | The check itself crashed. | Look at the exception in the log. |
| Error | `The configured server ... is not one of the N guild(s) the bot is in; no guild is left. Check NLBEBot:ServerId.` | `ServerId` matches no server of the bot (it then leaves none). | Fix `ServerId` (the server, not a channel). |
| Error | `NLBEBot:BotUserId is ..., but the bot is logged in as user ...` | The configured bot user ID is not the bot of the token, so it does not recognise its own messages. | Fix `BotUserId`. |
| Error | `<Name> is missing; the action is skipped. Check its configured ID.` (for example "Bot Notifications channel", "Deputies channel") | A channel or role ID in the configuration does not exist, so that action is skipped. It is checked on every event, so only the first time per name since the bot started is an error (an alert); after that it is a warning in the log file. A command that needs the channel ends with :x: on the command message (an event has no message to mark). | Fix the ID, see the permission check errors. |
| Error | `Daily nickname check skipped until tomorrow: the Bot Notifications channel ... or the Members role ... is missing.` | The nickname check cannot post its reports. | Fix the Bot Notifications channel or Members role ID. |
| Error | `Socket closed unexpectedly ... DSharpPlus does not reconnect for this code: check the token, the gateway intents and the bot's settings in the Discord Developer Portal.` (for example code 4004 or 4014) | Discord refuses the connection: wrong token, or an intent that is not switched on. | Check the token and the intents, see the [setup guide](discord-application-setup-guide.md), then restart the service. A close that ends with "DSharpPlus reconnects" needs no action. |
| Warning | `The connection to Discord was lost. Code: -1.`, `Discord closed the connection. Code: ...`, `The bot closed the connection to Discord ... DSharpPlus reconnects.` (code 4001: Discord stopped answering) `Discord did not confirm the close of the connection within 10 seconds ...` or `The connections to Discord keep closing soon after they are made; the bot waits N seconds ...` | The network failed, Discord closed the connection, or Discord stopped answering. | Nothing, the bot reconnects by itself. If the connection is lost regularly, check the network of the server. "Discord asked the bot to reconnect (OP7)" (Information) is normal. |
| Error | `The bot could not reconnect to Discord: restart the bot.` | Discord stopped answering, and connecting again failed in a way DSharpPlus does not retry. | Look at the exception in the log and restart the service. |
| Error | `Registration of <name> not started: a required channel, role or the Discord user is missing. A moderator must register them by hand.` | A member joined, but the welcome or rules channel or the Noob or MustReadRules role is missing from the configuration. | Fix the configuration and register the member by hand. |
| Error | `Registration of <name> stopped after 5 attempts ...` | The member could not be matched to a player. They keep the Noob role; the bot told them "Het is niet gelukt om je WoTB-account te vinden. Een moderator helpt je zo snel mogelijk verder." | See [Members waiting for a moderator](#members-waiting-for-a-moderator). |
| Error | `Could not kick <name>: check the Kick Members permission and the bot's role position. A moderator is asked to remove them.` | The bot could not remove a member who did not answer in time. | See [Members waiting for a moderator](#members-waiting-for-a-moderator). |
| Error | `Not allowed to change the nickname of <name>: their role is above the bot's role or they own the server.` (also in the daily check, which then asks the member by private message) | Discord does not let a bot edit members above its own role, or the owner. | Change the nickname by hand, or move the bot's role higher. |
| Error | `Could not post the departure of <name> in the OldMembers channel ...: the bot has no access.` | The old-members embed could not be posted. | Give the bot's role View Channel, Send Messages and Embed Links in that channel. |
| Error | `Could not accept the rules for <name>: they must react again, or a moderator must give them the Members role.` | Giving the Members role failed. | Check the Manage Roles permission and the role position; give the role by hand. |
| Error | `The Hall of Fame channel contains tier messages posted by another bot, which this bot can't edit. Run nlbe migratehof to repost them.` and `Hall of Fame message ... can't be edited because another bot posted it; run nlbe migratehof.` | The Hall of Fame messages were posted by an earlier bot application; a bot can only edit its own messages, so replays are not added. | Run `nlbe migratehof` (DiscordAdmin or Administrator), answer `ja` within 5 minutes. See [Replacing the bot application](discord-application-setup-guide.md#replacing-the-bot-application). |
| Error | `Missed replay uploads not checked: N Hall of Fame tier message(s) were posted by another bot. Run nlbe migratehof first.` | The catch-up of missed uploads is skipped for the same reason. | Same: run `nlbe migratehof`. |
| Error | `Could not announce the weekly event winner in the General channel.` / `Could not post the new weekly event with tank ...; the event was not started. Start it with the weekly command.` | A weekly event step failed. | Check the permissions in the General and weekly event channels, then start the event with `nlbe weekly <tank>`. |
| Error | `Weekly winner not announced: the Bot Notifications channel ... is missing. It is not retried this week.` | The announcement needs the Bot Notifications channel. | Fix `ChannelIds:BotNotifications`; the winner is announced the next week at the earliest, so announce by hand. |
| Error | `Command <name> failed: the bot is not authorized to perform an action.` | The bot lacks a permission the command needs (for example posting in a channel). | Give the bot's role the missing permission; the member was told the bot is not allowed. |
| Error | `No new weekly event started with a random tank (<reason>); start one with the weekly command.` | The automatic weekly event could not be started. | Start it with `nlbe weekly <tank>`. |
| Error | `The Hall of Fame could not be changed for upload ... on the second attempt either; it is not checked again.` | A replay could not be added to the Hall of Fame twice. | Add the replay by hand; check the Hall of Fame permissions. |
| Error | `Unhandled error while handling <event>.`, `Error with command <name>.`, `<job> failed.` | A bug or an unexpected response. | Use the correlation ID to find the stack trace in the log. If it repeats, it is picked up by the [daily log review](#daily-log-review). |
| Warning | `Alert could not be posted in channel ...` / `Alert not posted: channel ... not found.` | The alerting itself has a problem. | Fix `Alerts:ChannelId` or the BotNotifications channel, and give the bot access. |

### Members waiting for a moderator

A member who the bot cannot help any further is remembered in `botstate.json` and is not asked again, also not after a restart. Three cases need a moderator:

1. **Registration failed after 5 attempts, or an empty answer.** The member keeps the Noob role and sees: "Het is niet gelukt om je WoTB-account te vinden. Een moderator helpt je zo snel mogelijk verder." Register them by hand: set the nickname to `[TAG] PlayerName` and swap the Noob role for the MustReadRules role.
2. **No answer within `NewPlayerWaitTimeInDays` and the kick failed.** Bot Notifications gets an orange message that mentions the DiscordAdmin role (the name is the display name while the member has no in-game name yet): "**<name>** (lid sinds dd-MM-yyyy) heeft niet binnen N dag(en) op de registratievraag geantwoord, maar de bot kon dit lid niet van de server verwijderen (controleer het recht Kick Members en de positie van de rol van de bot). Verwijder dit lid handmatig." Remove the member, and fix the permission or the role position.
3. **Found while catching up after downtime.** In Bot Notifications, an orange embed "Registratie niet afgerond (N)": "Deze leden hebben de registratie niet afgerond en wachten al langer dan N dag(en). De bot vraagt ze niet opnieuw; overweeg ze van de server te verwijderen.", with a row per member (Lid · Lid sinds · Dagen). Remove them, or register them by hand.

Once the member has a role other than Noob (or has left), the bot forgets them at the next catch-up. See [User management](user-management.md) for the flows.

### Nicknames without a WoTB player

The daily nickname check asks a member whose nickname matches no WoTB player by private message, and reports them in Bot Notifications with the day count, when they were last online and since when they are a member (for example `3/5 · 18-12-2026 · 12-03-2024`). From `NLBEBot:NicknameCheck:DaysBeforeRemovalProposal` checks in a row on (default 5), the bot no longer sends a private message, and the report "Voorstel: leden verwijderen" proposes to remove them every day, until the nickname matches again. Remove the member, or fix the nickname by hand. "Laatst online" needs the Presence intent; see [Nicknames without a WoTB player](user-management.md#nicknames-without-a-wotb-player).

### New members who need a clan role

When a new member accepts the rules and the player name they gave is in an NLBE clan, the bot posts the orange embed "Clanrol controleren" in the deputies channel and mentions the deputies of that clan. **A deputy of that clan** checks that the account really belongs to the member (anyone can give any player name, so ask the member in the game, for example) and answers with a reaction on the message:

- ✅ it is their account: the bot gives the clan role and adds the clan tag.
- ❌ it is not: the member gets no clan role. The bot tells nobody else, so correct the nickname or talk to the member yourself. The bot never asks again; a Discord admin can still give the role by hand.

Only the deputy role of that clan counts, not `Deputy`, `DiscordAdmin` or the deputy role of the other clan. The bot removes every other reaction. When it is finished, the message turns blue and shows who answered and when. Other messages it can post there:

| Message | What to do |
|---|---|
| "Clanrol nog niet gegeven" (orange) | The bot could not check something, or there is both a ✅ and a ❌. Nothing changed; do what the message says. |
| "Clanrol niet gegeven" (blue) | Nothing: the member left, already has a clan role, or the player is no longer in the clan. |
| "Clanrol niet gegeven" (red) | A Discord admin gives the role by hand. Check that the bot has Manage Roles and that its role is above the clan roles. |
| "Clanrol controleren" without reactions, with a mention of the Discord admins | The clan has no deputy role in the configuration or on the server. A deputy checks the account and says so in the channel; a Discord admin then gives the role. |

Nobody answered the request, or it could not be posted? The daily check keeps reporting the member under "Clanrol wijkt af" in Bot Notifications. After a ❌ it shows "geweigerd door deputy", and there is nothing to do. See [Clan role request](user-management.md#clan-role-request).

### Removed clan tags

The rules in #regels ask for a nickname with the clan a member is really in. The bot therefore only accepts the tag `[NLBE]` or `[NLBE2]` with the matching clan role; the rules do not mention that role. When a member without that role puts the tag in their nickname, or loses the role, the bot replaces it by the tag of their clan in the game, explains it to them by private message, and posts "Clantag verwijderd" in Bot Notifications with the old and the new nickname. A blue message needs no action. An orange one means that the private message could not be sent: explain it to the member yourself. If the member does belong to the clan, add the player to the clan in the game (if they are not in it yet) and give them the clan role; the bot then puts the tag back. With only the role, the daily check reports "Clanrol wijkt af". See [Removed clan tag](user-management.md#removed-clan-tag).

### Colours of the messages

Every message the bot posts in a channel is an embed whose colour says what it means:

| Colour | Meaning | Examples |
|---|---|---|
| Blue | Information: it went normally. | Results, confirmations, questions, announcements, an installed update |
| Orange, with ⚠️ | Warning: someone has to do or correct something. | A mistyped command, something not found, a refused replay, no permission, no answer in time |
| Red, with ❌ | Error: the bot itself failed. | A service that cannot be reached, a failed update |
| Gold | Weekly event | The event, the tank card, the winner |
| Blurple | Hall of Fame | The tier messages |

A problem with the weekly event or the Hall of Fame is orange or red. The lines in the tournament log channel stay plain text, because the bot reads them back. Private messages have no colour. A mention inside an embed notifies nobody, so the bot puts a mention that has to above it.

### Tanks that changed tier

Once a day and when it starts, the bot moves the tanks in the Hall of Fame that the game gave another tier (see [Automatic moves](replays-and-hall-of-fame.md#automatic-moves)). It only posts something when a tank moved or needs attention, and each problem once until it changes.

| Message | What to do |
|---|---|
| Blue: `Hall Of Fame: tanks naar hun nieuwe tier verplaatst`, with the scores that dropped out of the best 3 | Nothing. |
| Orange: `Hall Of Fame: deze tanks staan niet in hun huidige tier` | Nothing was moved. The message says why: more than 5 tanks at once (check the list and run `nlbe updatehof`), tier messages of another bot (run `nlbe migratehof` first), or a message that cannot be read (see the log). |
| Orange: `Hall Of Fame: de tier van deze tanks is niet zeker` | Check the tier in the game. `nlbe updatehof` uses the tier of Wargaming, or that of BlitzKit when Wargaming does not have the tank, so only run it when that tier is right. |
| Red: `Hall Of Fame: de back-up is mislukt, dus er is geen tank verplaatst` or `Hall Of Fame: het verplaatsen van deze tanks is mislukt` | See the log. The bot tries again the next day, and no score is lost. |

### Deployment messages

After the updater installed (or refused) a new release, the bot posts the result once in Bot Notifications. The updater writes the result to `deploy-status.json` next to the bot; the bot only reads it and remembers the last reported deployment in `botstate.json` (`LastReportedDeploymentId`, and `PendingScriptsWarningDeploymentId` while the warning about the scripts still has to be posted), so each message is posted once, also after a restart. It is posted on a heartbeat, so while events are ignored (`nlbe ignore events`) it waits until they are turned back on.

| Message | Meaning | What to do |
|---|---|---|
| Blue: `✅ Bijgewerkt van v1.2.3 naar v1.2.4.` with the link *Alle wijzigingen* to everything that changed between the two versions | The new version runs. | Nothing. |
| Orange, after the blue message: `⚠️ De deployscripts op de server zijn ouder dan die van v1.2.4. Een beheerder moet Update-NlbeDeployScripts.ps1 uitvoeren.` with the link *Uitleg* | The new version runs, but it was installed with other deployment scripts than the ones of that version, or by an updater that does not record its scripts yet. | An administrator runs `Update-NlbeDeployScripts.ps1` on the server, see [Automatic updates](../README.md#automatic-updates). Never run it from the program folder of the bot. |
| Red: `❌ De update naar v1.2.4 is mislukt (<reden>). Teruggezet naar v1.2.3.` with the link *Maak een issue aan* | The new version was installed but did not become ready, so the previous version was restored. The bot runs v1.2.3. | Press *Maak een issue aan*, check whether an issue with the same title exists already, and submit the prefilled issue. Do not retry blindly: the same release fails again. Read the deploy log (`logs\nlbe-deploy-yyyyMMdd.log`) and the bot log of the failed start, fix the cause (usually a bug in the release or a missing setting) and merge a fix; the next release is installed automatically. |
| Red: `❌ Update naar v1.2.4 niet geïnstalleerd: <reden>. v1.2.3 blijft draaien.` | A new release was found but not installed; the running bot was not touched. | Depends on the reason: *de herkomst van het pakket kon niet worden gecontroleerd* (the package does not come from this repository's release build; check the release), *de server voldoet niet aan de eisen van de nieuwe versie* (for example a newer .NET runtime is needed; install it), *het pakket kon niet worden gedownload* (network or GitHub; usually fixes itself at the next check), *het pakket is onvolledig of ongeldig* (rebuild the release), *de installatie is mislukt* (see the deploy log). |

Both versions in a message link to their release on GitHub. *Alle wijzigingen* is left out when an older version was installed on purpose. *Maak een issue aan* opens a new GitHub issue with the title and text filled in (the versions, the reason code, the time and links; no details about the server or members, because the repository is public). Nothing is created until someone who is signed in to GitHub submits it, and the bot does not know whether that happened. When the release address in `deploy-status.json` is not the expected GitHub address, the versions are plain text and there are no links. After a refused or failed update the previous version posts the message, so a change to these messages shows there only once that version has it.

Reasons the bot does not know are shown as *onbekende reden*; the reason code is in the bot's log and in `deploy-status.json`. A refused or failed update gives no separate alert: this message is the only one in Bot Notifications, and the bot logs it as a warning. If the running version differs from the one the message expects, the bot logs a warning ("says version ... is running, but this is ...") but still posts the message. A `deploy-status.json` that cannot be read (invalid JSON, unknown outcome) is logged once as a warning and nothing is posted. When only the fingerprint of the scripts is malformed, or the package lacks a script, the bot logs a warning and posts the report without the warning about the scripts.

## Daily log review

The bot's log files are reviewed once a day, so that errors nobody noticed in Discord still get found.

- `tools/log-review/Review-NlbeLogs.ps1` is a scheduled task (18:00) on a machine that can read the log folder. It builds a digest of the warnings and errors since its last run, grouped by message, with secrets masked. Messages that differ only in numbers or quoted text are one group; the digest says how many different messages it has and shows up to three of them.
- Claude reads only the digest, the open issues and the code, and proposes an issue for each new bug that no open issue covers. The script creates them (at most 5 per run, labelled `from-logs`, with secrets masked). Claude has no shell and does not change code.
- The issues are the to-do list for the developers. A problem that is a configuration or permission issue (see the table above) is for the moderators to fix and normally does not need an issue.
- The script's own help (`Get-Help .\tools\log-review\Review-NlbeLogs.ps1 -Full`) explains how to install the scheduled task; the folders are parameters, so nothing about the server is in the repository.
