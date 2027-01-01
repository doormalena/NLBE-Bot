# Discord Application Setup Guide

*Production & Development Configuration*

This document describes how to configure a Discord Developer Application for NLBE‑Bot.
Use this guide when creating a new application, migrating from a legacy bot, or onboarding new contributors.

---

## 1. Overview

NLBE‑Bot is a Discord bot designed for the NLBE community.
This guide documents all Discord Developer Portal settings required to recreate the bot’s identity, permissions, OAuth2 configuration, and gateway behavior.

---

## 2. General Information

**Application Name:** NLBE-Bot (or NLBE-BOT (dev/test)
**Team**: NLBE-Bot team
**Application ID:** Generated automatically.  
**Public Key:** Generated automatically. Required for slash command interactions.  
**Interactions Endpoint URL:** Leave empty unless you implement HTTP-based interactions. NLBE‑Bot uses Gateway interactions.  
**Linked Roles Verification URL:** Leave empty unless Linked Roles are implemented.  
**Terms of Service URL:** Optional but recommended.  
**Privacy Policy URL:** Optional but recommended.

---

## 3. Installation Settings

### Installation Contexts
- User Install: OFF
- Guild Install: ON

### Default Install Settings

**Guild Install**

**Scopes:**  
- bot  

NLBE‑Bot uses prefix text commands (`nlbe …`), not slash commands, so the `applications.commands` scope is not needed.

**Permissions:**  
- Add Reactions  
- Embed Links  
- Kick Members  
- Manage Messages  
- Manage Nicknames  
- Manage Roles  
- Read Message History  
- Send Messages  
- View Channels  
- Mention Everyone (for the clan role requests in the `Deputies` channel, and the Tournaments and Polls features)  

See [6. Required Discord Permissions](#6-required-discord-permissions) for why each permission is needed.

These settings only apply when the bot is added to a server. Changing them later doesn't change a bot that is already on a server. Update that bot in one of two ways:

- In the server, under **Server Settings → Roles**, give the bot's role (the role with the bot's name) the missing permissions.
- Or open the [invite link](#invite-link) again and authorize it for the same server. This updates the permissions of the bot's role.

The startup check logs the permissions the bot still misses (see [Startup check](#startup-check)).

---

## 4. OAuth2 Settings

**Client Information:**  
- Client ID: auto-generated  
- Client Secret: keep private. The bot doesn't use it. It is **not** the bot token (see [5. Bot Settings](#5-bot-settings)); using it as `NLBEBot:DiscordToken` fails with `401 Unauthorized`.

**Redirects:** Leave empty unless you implement OAuth2 login flows.

---

## 5. Bot Settings

**Username:** NLBE-Bot (or NLBE-BOT (dev/test)
**Token:** Click **Reset Token** on this page and copy the token; Discord shows it only once. A bot token has three parts separated by dots and is about 70 characters long. Use a separate application and token for the dev/test server. Store it as `NLBEBot:DiscordToken` in user secrets (`dotnet user-secrets set "NLBEBot:DiscordToken" "<token>" --project NLBE-Bot`) or, on the server, in the user secrets of the service account with `tools\service\Set-NlbeServiceAccount.ps1` (see [Secrets](../README.md#secrets)). Never commit it.  
**Public Bot:** ON  
**Requires OAuth2 Code Grant:** OFF  

### Privileged Gateway Intents
- Presence Intent: ON — needed to record when members were last online, for the daily nickname check. Turn it on before deploying a version that requests it: without it Discord refuses the connection.  
- Server Members Intent: ON — needed for member join/leave events and for loading all members for the daily nickname check.  
- Message Content Intent: ON — needed to read `nlbe …` commands and replay attachments in the replay channels.  

The bot requests these intents in code (`DiscordIntents.AllUnprivileged | MessageContents | GuildMembers | GuildPresences` in `Program.CreateDiscordConfiguration`). It fails to connect if they are not enabled in the Developer Portal.

---

## 6. Required Discord Permissions

The permissions below were derived from the Discord API calls in the code. Features that are disabled in `NLBEBot:Features` (all of them by default) don't need their extra permissions.

### Invite link

Replace `<APPLICATION_ID>` with the application ID:

- Default features: `https://discord.com/oauth2/authorize?client_id=<APPLICATION_ID>&scope=bot&permissions=402746438`
- With a `Deputies` channel, Tournaments or Polls (adds Mention Everyone): `https://discord.com/oauth2/authorize?client_id=<APPLICATION_ID>&scope=bot&permissions=402877510`

### Server permissions

| Permission | Needed for |
|---|---|
| View Channels | Seeing every configured channel (`NLBEBot:ChannelIds`). |
| Send Messages | Welcome and goodbye messages, replay results, Hall of Fame messages, command replies, and error reports in the bot notifications channel. |
| Embed Links | Every message of the bot in a channel is an embed (see [Colours of the messages](moderation.md#colours-of-the-messages)), except the tournament log lines. Without it, they are not shown. |
| Add Reactions | Marking commands and uploads as in progress, done or failed, and the reaction choices on bot messages. Only standard (Unicode) emojis are used, so Use External Emojis is not needed. |
| Read Message History | Reading the Hall of Fame tier messages, map images in the maps channel, old messages in the welcome channel, reactions on messages in the rules channel, and the answers on clan role requests in the `Deputies` channel. |
| Manage Messages | Removing the in-progress reaction from a member's command message, removing a member's `:ok:` reaction in the rules channel after processing it, cleaning up a member's messages in the welcome channel, and removing reactions that do not count from clan role requests in the `Deputies` channel. |
| Manage Roles | Giving new members the Noob role, swapping it for the MustReadRules role, and swapping MustReadRules for the Members role when the rules are accepted. Giving the `Nlbe` or `Nlbe2` role after a deputy confirmed the member. |
| Manage Nicknames | Setting the `[clan] name` nickname after a new member registers, updating it when the rules are accepted or a member changes their name, and correcting nicknames in the daily nickname check. |
| Kick Members | Removing a new member who doesn't answer the bot's question in the welcome channel within `NewPlayerWaitTimeInDays`. |
| Mention Everyone | Optional. Requests to moderators in the bot notifications channel (members who never finished registering, or who the bot could not remove) mention the `DiscordAdmin` role. The request in the `Deputies` channel to confirm a new member mentions the deputy role of the clan, or the `Deputy` and `DiscordAdmin` roles when the clan has none; when the bot can't give the role it mentions `DiscordAdmin`. Tournaments: the tournament announcement mentions `@everyone`. Polls: `Deputypoll` mentions the deputy roles. Role mentions only notify without this permission when the role is set to "Allow anyone to @mention this role". |

Not needed, and can be removed if the bot already has them: Attach Files, Ban Members, Change Nickname, Connect, Moderate Members, Use External Emojis, Use Application (Slash) Commands, Administrator.

### Role hierarchy

Discord only lets a bot change roles and nicknames of members whose highest role is **below** the bot's highest role. Move the bot's role in **Server Settings → Roles**:

- Above **Noob**, **MustReadRules** and **Members** (`NLBEBot:RoleIds`), or giving roles to new members fails.
- Above the clan roles (`NLBEBot:RoleIds:Nlbe` and `Nlbe2`), or giving the clan role after a deputy confirmed a member fails.
- Above the highest role of the members whose nickname it should correct. The bot can never change the server owner's nickname.
- Above new members' roles, so it can kick them.

### Channel overrides

If channel permission overrides are used, make sure the bot keeps these permissions in each channel:

| Channel (`NLBEBot:ChannelIds`) | Bot needs |
|---|---|
| `Welcome` | View, Send, Embed Links, Read Message History, Manage Messages |
| `Rules` | View, Read Message History, Manage Messages |
| `General`, `OldMembers` | View, Send, Embed Links |
| `ReplayResults` | View, Send, Embed Links, Add Reactions, Manage Messages |
| `MasteryReplays` | View, Send, Embed Links, Add Reactions, Manage Messages, Read Message History (to restore the Hall of Fame in `nlbe migratehof`) |
| `HallOfFame` | View, Send, Embed Links, Read Message History, Manage Messages (to delete the messages of a previous bot in `nlbe migratehof`) |
| `Maps` | View, Read Message History |
| `BotNotifications` | View, Send, Embed Links (alerts, member reports) |
| Any channel where members use commands | View, Send, Embed Links, Add Reactions, Manage Messages |
| `Deputies` (when configured; required with Polls) | View, Send, Embed Links, Mention Everyone, Add Reactions, Read Message History, Manage Messages (to ask the deputies to confirm a new member, read their answers and remove other reactions) |
| `DeputiesPolls` (Polls) | View, Send, Embed Links, Add Reactions, Mention Everyone |
| `TournamentLog` (Tournaments, ReactionTools) | View, Send, Read Message History |
| `TournamentSignUp` (Tournaments) | View, Send, Embed Links, Add Reactions, Read Message History, Manage Messages, Mention Everyone |
| `WeeklyEvent` (WeeklyEvent) | View, Send, Embed Links, Read Message History |

### Startup check

After connecting, the bot checks the configured channels and roles against the tables above and logs a warning for every channel or role that doesn't exist, every missing permission and every managed role that is not below the bot's role. When everything is in place, it logs `Permission check passed`.

Discord hides the name of a channel the bot is not allowed to see (it sends `___hidden___`), so that warning names the channel ID instead: open `https://discord.com/channels/<server ID>/<channel ID>` with an account that can see the channel and give the bot's role the listed permissions there.

### Replacing the bot application

Discord only lets a bot edit messages it posted itself. When a new bot application replaces the old one:

1. Set `NLBEBot:BotUserId` to the user ID of the new bot (the bot logs an error on startup when it differs).
2. Run `nlbe migratehof` once. It first posts a preview of what it would change: how many tier messages are reposted, which results would be added to the Hall of Fame (player, tank, damage and position) and which missed uploads would be checked. Nothing is changed until the caller answers `ja` within 5 minutes; any other answer, or none, cancels it. When there is nothing to migrate or restore, the command says so and stops. After the confirmation it reposts the Hall of Fame tier messages as the new bot, in the same order, and deletes the old ones. Until then, replays are not added to the Hall of Fame.
3. Only when the repost succeeded, the same command restores the Hall of Fame from the `MasteryReplays` channel, since the new bot joined the server, oldest first:
   - Results of the bot that report a Hall of Fame position (the `Hoera!` line, or in older messages `Hall of Fame position` or `Positie in HOF`) but never reached the Hall of Fame, for example because the bot couldn't edit the old tier messages, are added.
   - Replay uploads of NLBE members that the bot never finished (no 👍, 👎 or ❌ from the bot, for example because it was offline or hung) are checked as if they were just uploaded. The result is posted as a reply to the upload.
   - The usual rules apply: a replay that is in the Hall of Fame is skipped, and a tank with three entries only takes a replay with more damage than its lowest entry. Running the command again is therefore safe.
   - The bot replies with what it restored; every entry is logged at `Information`.
   - The Hall of Fame channel is read once per run, not once per result, to stay within the Discord rate limits. It is read again after a missed upload was processed, since that may have changed the Hall of Fame.
4. From then on, the bot checks replay uploads it missed by itself, on every startup and reconnect (see [Catching up after downtime](user-management.md#catching-up-after-downtime)). Until the migration, that check is skipped with a warning.

### Direct messages

Direct messages need no permission, but only arrive if the member allows direct messages from server members. The bot sends them when the daily nickname check can't fix a nickname itself, and for the WeeklyEvent feature (tank selection).

---

## 8. Emojis

NLBE‑Bot does not use custom Emojis. Leave default.

---

## 9. Webhooks (Application Webhooks)

NLBE‑Bot does not use application webhooks. Leave default.

---

## 10. Rich Presence

Not used by NLBE‑Bot. Leave default.

---

## 11. App Testers

Optional — add Discord users who should test the app.

---

## 12. App Verification

Verification is only required if:  
- your bot joins 100+ servers, and  
- you want to scale beyond that limit.

Requirements include:  
- Team ownership  
- Terms of Service URL  
- Privacy Policy URL  
- Verified emails + 2FA  
- Identity verification for team owner  

Production NLBE‑Bot does not require verification as it's dedicated for one server (NLBE).
If you plan to scale, follow Discord’s verification process.
