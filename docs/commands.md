# Commands

This document lists every command of NLBE-Bot: what it does, its aliases, its arguments, who may use it, and an example. It describes the behavior as built today, in the command classes in `NLBE-Bot/Commands/`. For the member flows that need no command (joining, rules, nicknames), see [User management](user-management.md).

A test (`CommandsDocumentationTests`) fails when a command has no section here, so this list can't silently fall behind the code. The bot's own `nlbe help` and `nlbe help <command>` show the same information in Dutch, limited to what the caller may use.

- [How commands work](#how-commands-work)
- [Overview](#overview)
- [Roles](#roles)
- [Players and clans](#players-and-clans)
- [Maps](#maps)
- [Hall of Fame](#hall-of-fame)
- [Weekly event](#weekly-event)
- [Tournaments](#tournaments)
- [Polls and reaction tools](#polls-and-reaction-tools)
- [Administration](#administration)
- [Notes and open points](#notes-and-open-points)

## How commands work

**Prefix.** Every command starts with `nlbe ` (the word and a space), for example `nlbe map mines`. Command names are English; the former Dutch names still work as aliases (`nlbe tournament` and `nlbe toernooi` are the same command). Names and aliases are not case sensitive. Arguments are separated by spaces; put an argument that contains spaces between double quotes (`"Quick Tournament"`).

**Only in the configured server.** Commands only work in the Discord server the bot is configured for (`NLBEBot:ServerId`). In any other server, and in private messages, the bot ignores them without an answer.

**Reactions on your message.** The bot shows how far your command is with a reaction on your own message:

| Reaction | Meaning |
|---|---|
| :hourglass_flowing_sand: | The command is being executed. Commands that call the Wargaming API or Discord a lot (user list, clan members, Hall of Fame) can take a while. |
| :white_check_mark: | The command did what was asked (the hourglass is removed). Also when there was nothing to do, when a list is empty, or when you cancelled a question (such as the confirmation of `nlbe resethof`). |
| :x: | The command did not do what was asked (the hourglass is removed): something was not found (a user, clan, map, tournament, player in the Hall of Fame), the input is invalid (a tier that is not a number, an unknown option), a channel the command needs is not configured or not found (a warning is logged), or a post failed. The bot also answers in the channel with the reason. An unexpected error and wrong or missing arguments (for example `nlbe react` without a channel) end with :x: too, and the error is logged and shown in the Bot Notifications channel as an alert. |
| none | The command was not run: it does not exist, commands are ignored (see below), or the member has no permission (see the next paragraph). `nlbe tagteams` deletes your message, so there is nothing to react on. |

```mermaid
flowchart TD
    msg(["Message starting with 'nlbe '"]) --> server{"Sent in the<br/>configured server?"}
    server -->|no| quiet1["Ignored without an answer"]
    server -->|yes| ignored{"Commands ignored<br/>(nlbe ignore)?"}
    ignored -->|"yes, and not nlbe ignore"| quiet2["Ignored without an answer"]
    ignored -->|no| role{"Member has one of<br/>the required roles?"}
    role -->|no| denied["Answer: 'Geen toegang'"]
    role -->|yes| run["Run the command:<br/>hourglass, then check mark<br/>(or :x: when it failed)"]
```

**Colours.** The answer is blue when all is well, orange (:warning:) when you have to correct something, and red (:x:) when the bot itself failed. See [Colours of the messages](moderation.md#colours-of-the-messages).

**Not allowed.** When a member without one of the required roles uses a command, the bot answers with an embed titled `Geen toegang` and the text ":raised_back_of_hand: Je hebt onvoldoende rechten om dit commando uit te voeren!". Nothing else happens. A role that is not configured never matches, so it gives nobody access. `nlbe help` only lists the commands the member may use.

**Ignoring commands.** A moderator can switch commands off with [`nlbe ignore`](#nlbe-ignore): the bot then ignores every command (without an answer) except `nlbe ignore` itself, so it can be switched on again. The setting is stored in `botstate.json`, so it survives a restart.

**Feature switches.** The commands of the optional features exist only when the feature is enabled under `NLBEBot:Features` (see the README). Without the feature, the command is not registered: it is unknown to the bot, and not in `nlbe help`.

## Overview

| Command | Needs feature | Who | What it does |
|---|---|---|---|
| [`nlbe help`](#nlbe-help) | | Everyone | Lists the commands, or explains one. |
| [`nlbe user`](#nlbe-user) | | Everyone | Shows a Discord member (by nickname or username) or Discord user (by ID). |
| [`nlbe userlist`](#nlbe-userlist) | | Everyone | Lists server members, filtered and sorted. |
| [`nlbe playerinfo`](#nlbe-playerinfo) | | Everyone | Shows World of Tanks Blitz account info. |
| [`nlbe clan`](#nlbe-clan) | | Everyone | Shows a clan. |
| [`nlbe clanmembers`](#nlbe-clanmembers) | | Everyone | Lists the members of a clan. |
| [`nlbe map`](#nlbe-map) | | Everyone | Shows a map, or lists the maps. |
| [`nlbe bonuscode`](#nlbe-bonuscode) | | Everyone | Gives the link to redeem a bonus code. |
| [`nlbe hof`](#nlbe-hof) | | `Nlbe`, `Nlbe2` | Hall of Fame positions per player. |
| [`nlbe hofplayer`](#nlbe-hofplayer) | | `Nlbe`, `Nlbe2` | Hall of Fame positions of one player. |
| [`nlbe removeplayerhof`](#nlbe-removeplayerhof) | | `DiscordAdmin`, `Deputy` | Removes a player from the Hall of Fame. |
| [`nlbe renameplayerhof`](#nlbe-renameplayerhof) | | `DiscordAdmin`, `Deputy` | Renames a player in the Hall of Fame. |
| [`nlbe resethof`](#nlbe-resethof) | | `Administrator`, `DiscordAdmin` | Empties the Hall of Fame. |
| [`nlbe migratehof`](#nlbe-migratehof) | | `Administrator`, `DiscordAdmin` | Moves the Hall of Fame messages to this bot and restores missing entries. |
| [`nlbe updatehof`](#nlbe-updatehof) | | `Administrator`, `DiscordAdmin` | Replaces old tank names and tier titles in the Hall of Fame, moves tanks to their current tier and removes double tanks, after a backup. |
| [`nlbe restorehof`](#nlbe-restorehof) | | `Administrator`, `DiscordAdmin` | Puts back a backup of the Hall of Fame. |
| [`nlbe hofrules`](#nlbe-hofrules) | | `Administrator`, `DiscordAdmin` | Places the post with the rules at the top of the Hall of Fame, or shows or changes its text. |
| [`nlbe weekly`](#nlbe-weekly) | `WeeklyEvent` | `Administrator`, `DiscordAdmin` | Sets the tank of the next weekly event. |
| [`nlbe tournament`](#nlbe-tournament) | `Tournaments` | `TournamentDirectors` | Posts a tournament sign-up. |
| [`nlbe tournaments`](#nlbe-tournaments) | `Tournaments` | `TournamentDirectors` | Shows the Wargaming tournaments. |
| [`nlbe teams`](#nlbe-teams) | `Tournaments` | `Nlbe`, `Nlbe2`, `DiscordAdmin`, `Deputy`, `Administrator`, `TournamentDirectors` | Shows the teams of a tournament sign-up. |
| [`nlbe tagteams`](#nlbe-tagteams) | `Tournaments` | `DiscordAdmin`, `Administrator`, `TournamentDirectors` | Mentions everyone who signed up. |
| [`nlbe deputypoll`](#nlbe-deputypoll) | `Polls` | `Deputy`, `DeputyNlbe`, `DeputyNlbe2`, `DiscordAdmin` | Starts a deputy poll about a clan member. |
| [`nlbe react`](#nlbe-react) | `ReactionTools` | `DiscordAdmin`, `Deputy`, `Administrator`, `TournamentDirectors` | Adds a reaction to a message. |
| [`nlbe removereaction`](#nlbe-removereaction) | `ReactionTools` | `DiscordAdmin`, `Deputy`, `Administrator`, `TournamentDirectors` | Removes a reaction from a message. |
| [`nlbe ignore`](#nlbe-ignore) | | `DiscordAdmin`, `Deputy`, `Administrator`, `TournamentDirectors` | Switches ignoring of commands or events on or off. |

## Roles

The permissions in the code (`[RequireBotRoles]`, `[AllowEveryone]`) use role keys. The server IDs behind them are configured in `NLBEBot:RoleIds`. A member may use a command when they have **at least one** of the listed roles.

| Role key | Discord role |
|---|---|
| `Administrator` | Server administrators (`Beheerder`). |
| `DiscordAdmin` | The moderators of the Discord server. |
| `Deputy` | The deputies of the clans, both clans together. |
| `DeputyNlbe`, `DeputyNlbe2` | The deputies of the NLBE clan and of the NLBE2 clan. |
| `Nlbe`, `Nlbe2` | Members of the NLBE clan and of the NLBE2 clan (given by a deputy, see [User management](user-management.md)). |
| `TournamentDirectors` | Tournament organisers (`Toernooi directie`). |

## Players and clans

### `nlbe help`

Lists the commands the caller may use (with the bot version), or explains one command: its arguments, aliases, description and example. The explanation is in Dutch.

- **Aliases:** none
- **Arguments:** `[command]` (optional): the name or an alias of the command to explain. At most one; more answers "Te veel parameters! Max 1 parameter!". An unknown command answers "Kan info voor ... niet vinden omdat deze commando niet bestaat!".
- **Who:** everyone
- **Example:** `nlbe help teams`

### `nlbe user`

Shows information about a Discord member of this server, or about any Discord user by ID.

- **Aliases:** `gebruiker`, `speler`
- **Arguments:**
  - `<search term>`: a part of the nickname on the server, which includes the clan tag, or of `username#discriminator`, case insensitive. One match is shown at once. With several matches the bot lists their nicknames, each with the username, and those whose nickname matches first; reply with the number (or click the number emoji) to choose. More matches than fit in one list asks you to be more specific.
  - `-i <id>`: look the Discord user up by ID, also when they are not in this server.
- **Who:** everyone
- **Example:** `nlbe user sjt`, `nlbe user -i 123456789012345678`

### `nlbe userlist`

Lists the members of the server in three columns, with the number found and how the list is sorted.

- **Aliases:** `gebruikerslijst`, `gl`
- **Arguments:** `[option] [search term]`. Without an option the search term is looked for in `username#discriminator`. An option starts with `-` and combines letters:
  - `u` username, `d` discriminator, `n` nickname: the fields the search term must occur in (all of the named fields).
  - `!` negates the fields that follow it: the search term must *not* occur in them.
  - `b` shows the nicknames instead of `username#discriminator` (display only; it also sorts by nickname).
  - `o` sorts by the creation date of the Wargaming account (most recent first), `c` by the date the player joined their clan. Members whose account is not found follow alphabetically. These two look up every member in the Wargaming API, so a long list takes a while.
  - An unknown letter answers "Oei! De parameter waarop gezocht moet worden ... bestaat niet!".
- **Who:** everyone
- **Example:** `nlbe userlist -n [NLBE]` (everyone with `[NLBE]` in the nickname), `nlbe userlist -!n [NLBE` (everyone without it)

### `nlbe playerinfo`

Shows the World of Tanks Blitz account of a player: statistics, clan and more. Unlike `nlbe user` it searches Wargaming, not the Discord server.

- **Aliases:** `spelerinfo`, `si`
- **Arguments:**
  - `<player name>`: searched at Wargaming. With several matches the bot asks which one you mean.
  - `-i <id>`: the Wargaming account ID. A non-numeric ID answers "Geef een ID!".
- **Who:** everyone
- **Example:** `nlbe playerinfo sjt`, `nlbe playerinfo -i 1234567`

### `nlbe clan`

Shows a clan: tag, name, members and more.

- **Aliases:** none
- **Arguments:** `<clan name>`: the tag or name, searched at Wargaming. With several matches the bot asks which one you mean. Nothing found answers "Geen clan gevonden met deze naam".
- **Who:** everyone
- **Example:** `nlbe clan NLBE`

### `nlbe clanmembers`

Lists the members of a clan in three columns.

- **Aliases:** `cm`
- **Arguments:** `[option] <clan name>`. Options: `-s` marks the players who are Discord members of this server, `-d` sorts by last active (the default is alphabetical). Combine them as `-sd`.
- **Who:** everyone
- **Example:** `nlbe clanmembers -s NLBE`

## Maps

### `nlbe map`

Shows a card of a map, or lists all maps. The card has the picture of the map (with the bases and spawns) on the right and links to the page of the map on [BlitzInfo](https://blitzinfo.app/en/wg/maps/), a 3D view.

- **Aliases:** `maps`
- **Arguments:** `[map name]` (optional): the exact name of the map, case insensitive. Without a name, or with `list`, the bot lists the map names. An unknown name answers "De map `...` kon niet gevonden worden.".
- **Who:** everyone
- **Example:** `nlbe map mines`, `nlbe map list`

### `nlbe bonuscode`

Gives the link to redeem a Wargaming bonus code. Only PC players need it; others redeem codes in the game.

- **Aliases:** `bc`
- **Arguments:** none
- **Who:** everyone
- **Example:** `nlbe bonuscode`

## Hall of Fame

The Hall of Fame has the best replays per tank, per tier, in its own channel. These commands read and correct it. The replays themselves are added when a member posts a replay file.

### `nlbe hof`

Shows how many Hall of Fame positions each player has, most positions first.

- **Aliases:** none
- **Arguments:** none
- **Who:** `Nlbe`, `Nlbe2`
- **Example:** `nlbe hof`

### `nlbe hofplayer`

Shows the Hall of Fame positions of one player, per tier and tank, with the position and the damage. A player without positions answers "Deze speler heeft nog geen plekken in de Hall Of Fame gehaald.".

- **Aliases:** `hofp`
- **Arguments:** `<player name>`: not case sensitive.
- **Who:** `Nlbe`, `Nlbe2`
- **Example:** `nlbe hofplayer sjt`

### `nlbe removeplayerhof`

Removes all positions of a player from the Hall of Fame. A tank that has no positions left is removed too. The bot confirms per tier.

- **Aliases:** `verwijderspelerhof`
- **Arguments:** `<player name>`: **case sensitive**, exactly as shown in the Hall of Fame. A name not in the Hall of Fame answers "Persoon met `...` als naam komt niet voor in de HOF.".
- **Who:** `DiscordAdmin`, `Deputy`
- **Example:** `nlbe removeplayerhof sjt`

### `nlbe renameplayerhof`

Changes a player name in the Hall of Fame, in every tier.

- **Aliases:** `hernoemspelerhof`
- **Arguments:** `<old name> <new name>`: the old name is **case sensitive**. Put a name with spaces between quotes.
- **Who:** `DiscordAdmin`, `Deputy`
- **Example:** `nlbe renameplayerhof sjt sjt_nl`

### `nlbe resethof`

Removes all stored replays from the Hall of Fame and posts empty tier messages. The bot first shows how many tier messages will be reset and waits for `ja` from the same user within 5 minutes; any other answer, or no answer, cancels it without changing anything. It saves a backup first, which [`nlbe restorehof`](#nlbe-restorehof) puts back.

- **Arguments:** none
- **Who:** `Administrator`, `DiscordAdmin`
- **Example:** `nlbe resethof`

### `nlbe migratehof`

Needed after the bot was replaced (for example after a new bot application): Discord only lets a bot edit its own messages, so the Hall of Fame tier messages are posted again as this bot. Afterwards the bot adds results with a Hall of Fame position that are missing, and checks replays that were missed.

The bot first shows a preview of what it would change, and changes nothing until you reply `ja` within 5 minutes. Any other answer, or no answer, answers "Geannuleerd: er is niets aangepast.". When there is nothing to repost or restore, it says so ("Er is niets te migreren of te herstellen: de Hall Of Fame is bijgewerkt.").

- **Aliases:** `migreerhof`
- **Arguments:** none
- **Who:** `Administrator`, `DiscordAdmin`
- **Example:** `nlbe migratehof`, then `ja`

### `nlbe updatehof`

Gives tanks that are listed under an older name (`Object 140`) the name in the game (`Obj. 140`), moves tanks that the game gave another tier to that tier, writes the tier in the titles as a Roman numeral (`Tier X`), and removes a tank from a message when another message of the tier has it too. The bot first shows a preview, with every tank that moves and every score that drops out of the best 3, and changes nothing until you reply `ja` within 5 minutes. The bot also [moves tanks itself](replays-and-hall-of-fame.md#automatic-moves), a few at a time. It then saves a backup of the Hall of Fame on disk before it edits anything; without a backup it changes nothing. See [Replays and Hall of Fame](replays-and-hall-of-fame.md#updatehof-and-restorehof).

- **Aliases:** `bijwerkenhof`
- **Arguments:** none
- **Who:** `Administrator`, `DiscordAdmin`
- **Example:** `nlbe updatehof`, then `ja`

### `nlbe restorehof`

Puts back a backup of the Hall of Fame: without a number the newest one that differs from the Hall of Fame as it is now. The bot makes one every day, and every command that changes the Hall of Fame makes one first (`removeplayerhof`, `renameplayerhof`, `resethof`, `migratehof`, `updatehof` and this one). The preview shows the last 10 backups with their number, the chosen one, and the scores that are not in it, which disappear. Nothing changes until you reply `ja` within 5 minutes. The bot first saves a backup of the current Hall of Fame, so running the command again undoes it.

- **Aliases:** `herstelhof`
- **Arguments:** `[number]`: the number of a backup in the preview, 1 for the newest
- **Who:** `Administrator`, `DiscordAdmin`
- **Example:** `nlbe restorehof` or `nlbe restorehof 3`, then `ja`

### `nlbe hofrules`

Changes the post with the rules above the tiers of the Hall of Fame, without a release. With a text, the bot shows how the post will look, and changes nothing until you reply `ja` within 5 minutes. When there is no post yet, it is placed above the highest tier; the bot saves a backup of the Hall of Fame first. Line breaks, markdown and channel links stay as you type them. Without a text, the bot shows the current text to copy, or offers a default text when there is no post.

The rules in the text are not linked to the rules the bot applies: whoever changes a rule has to change the text too. See [Replays and Hall of Fame](replays-and-hall-of-fame.md#the-post-with-the-rules).

- **Aliases:** `hofregels`
- **Arguments:** `[text]`: the whole new text, without a code block, at most 4,088 characters. Discord allows 2,000 characters in a message (4,000 with Nitro), with the command.
- **Who:** `Administrator`, `DiscordAdmin`
- **Example:** `nlbe hofrules`, or `nlbe hofrules Hier staan per tank de beste replays.`, then `ja`

## Weekly event

### `nlbe weekly`

Sets the tank of the next weekly event, normally done by the winner of the previous event.

- **Needs feature:** `WeeklyEvent`
- **Aliases:** none
- **Arguments:**
  - `<tank name>`: starts a new event with that tank (its name or another name for it, see [Tank names](weekly-event.md#tank-names)) in the weekly event channel at once, and clears a winner who was still choosing. An unknown name, a name of more than one tank, or a failed post, is answered and not marked as done.
  - none: the bot asks you by private message ("Hoi [NLBE] PlayerName! Welke tank wordt het voor het volgende wekelijkse event? Stuur me de naam van de tank.") and registers you as the one who chooses; your answer starts the event. Refused, naming the member and the deadline, while another member is still choosing.
- **Who:** `Administrator`, `DiscordAdmin`
- **Example:** `nlbe weekly Tiger II`

## Tournaments

All tournament commands need the feature `Tournaments`. Members sign up for a tournament by reacting with their tier on the sign-up message.

### `nlbe tournament`

Posts a tournament sign-up in the tournament sign-up channel: an embed titled `Toernooi` with the type, when it is and the organiser (you), mentioning `@everyone`, with a reaction per tier to sign up with.

- **Needs feature:** `Tournaments`
- **Aliases:** `toernooi`
- **Arguments:** `<type> <when> <tier> [<tier> ...]`
  - `type`: the name of the tournament; `""` means `Quick Tournament` (the default).
  - `when`: free text, for example `"Morgen 20u"`.
  - tiers: numbers from 1 to 10, separated by spaces. No tier answers "Je moet minstens één tier geven!"; a non-number "Je moet als tiers getallen opgeven!"; a number outside 1-10 "De tiers moeten groter dan 0 en maximum 10 zijn!".
- **Who:** `TournamentDirectors`
- **Example:** `nlbe tournament "Quick Tournament" "Morgen 20u" 6 8 10`, `nlbe tournament "" "Morgen 20u" 6 8 10`

### `nlbe tournaments`

Shows the Wargaming tournaments (upcoming, and those that ended at most 30 days ago), not the sign-ups in Discord.

- **Needs feature:** `Tournaments`
- **Aliases:** `toernooien`
- **Arguments:** `[number]` (optional): without it, a numbered list with the tiers and the registration period of every tournament. With a number, the details of that tournament (1 is the first). A number higher than the count answers "Er zijn maar ... toernooien beschikbaar."; more than one value answers "Je mag maar 1 extra waarde meegeven.".
- **Who:** `TournamentDirectors`
- **Example:** `nlbe tournaments`, `nlbe tournaments 2`

### `nlbe teams`

Shows the teams of a tournament sign-up: one column per tier with the players who signed up, and all participants when there is more than one tier. The sign-ups are read from the tournament log (one line per sign-up).

- **Needs feature:** `Tournaments`
- **Aliases:** none
- **Arguments:** `[number]` (optional): which sign-up message, counted from the most recent one, starting at 1. Default 1.
- **Who:** `Nlbe`, `Nlbe2`, `DiscordAdmin`, `Deputy`, `Administrator`, `TournamentDirectors`
- **Example:** `nlbe teams`, `nlbe teams 2`

### `nlbe tagteams`

Mentions everyone who signed up for the most recent tournament. Use it in the channel where the message must appear: the bot deletes your command and posts the mentions itself, with your text in an embed below them (without a text: "Oproep voor de deelnemers van het toernooi."). Mentions in your text notify nobody.

- **Needs feature:** `Tournaments`
- **Aliases:** none
- **Arguments:** `[text]` (optional): added under the mentions.
- **Who:** `DiscordAdmin`, `Administrator`, `TournamentDirectors`
- **Example:** `nlbe tagteams De ronde begint over 10 minuten!`

## Polls and reaction tools

### `nlbe deputypoll`

Starts a poll for the deputies about a clan member, in the deputies polls channel. It must be used in the deputies channel (or the Bot Notifications channel); elsewhere the bot answers where to use it. The bot searches the player at Wargaming and asks "Is dit de gebruiker dat je zocht? ( ja / nee / stop )":

- `ja` posts the poll;
- `stop` stops;
- `nee` (or anything else) asks "Geef opnieuw een naam:", and searches again.

When you don't answer in time, the bot stops asking and does not post the poll. The poll is an embed titled `Poll`, tagging the chosen deputies, with the reactions :thumbsup: (agree), :thinking: (neutral) and :thumbsdown: (disagree).

- **Needs feature:** `Polls`
- **Aliases:** `dp`
- **Arguments:** `<tag> <subject> <player name> [clan name]`
  - `tag`: who is tagged: `nlbe` (deputies of NLBE), `nlbe2` (deputies of NLBE2) or `all` (all deputies). Anything else answers "Je hebt een verkeerde `Tag` meegegeven.".
  - `subject`: `nieuw` (a new candidate for a clan, with a link to the Blitzstars statistics), `inactief` (a clan member who is inactive: shows the last battle, the total number of battles, in how many different tanks the member played in the last 30 and 90 days, a link to the Blitzstars statistics and the join date of the clan) or `overstap` (a member of NLBE2 who wants to move to NLBE). Anything else answers "Je hebt een verkeerde `Wat` meegegeven.".
  - `player name`: the WoTB player name.
  - `clan name`: only for `nieuw` and required there: the clan the candidate wants to join ("Je moet de clan meegeven waarin de speler wilt joinen!").
- **Who:** `Deputy`, `DeputyNlbe`, `DeputyNlbe2`, `DiscordAdmin`
- **Example:** `nlbe deputypoll nlbe nieuw sjt NLBE`, `nlbe deputypoll all inactief sjt`

### `nlbe react`

Makes the bot add a reaction to a message in a channel, for example to correct a sign-up poll.

- **Needs feature:** `ReactionTools`
- **Aliases:** `reageer`
- **Arguments:** `<channel name> <message number> <emoji>`
  - `channel name`: the name of the channel without `#`.
  - `message number`: counted from the most recent message of that channel, starting at 1.
  - `emoji`: a standard emoji or `:name:`. An unknown emoji answers "De emoji(...) geen bestaande emoji!".
  - A message number below 1, an unknown channel or a channel with fewer messages answers "Dat getal is te klein, het moet groter dan 0 zijn!", "Kanaal(...) kon niet gevonden worden." or "Bericht(...) bestaat niet in kanaal(...).", and marks your message with :x:.
- **Who:** `DiscordAdmin`, `Deputy`, `Administrator`, `TournamentDirectors`
- **Example:** `nlbe react toernooi-aanmelden 1 :two:`, `nlbe react polls 4 :tada:`

### `nlbe removereaction`

Makes the bot remove all reactions with an emoji from a message. In the tournament sign-up channel it also removes the matching sign-ups from the tournament log, so `nlbe teams` stays correct; the bot says so ("In de log werden er ook aanpassingen gedaan om het teams commando up-to-date te houden.").

- **Needs feature:** `ReactionTools`
- **Aliases:** `verwijderreactie`
- **Arguments:** `<channel name> <message number> <emoji>`, as for `nlbe react`. The message number must be a number above 0 ("Dat getal is geen bruikbaar getal!", "Dat getal is te klein, het moet groter dan 0 zijn!"). An unknown channel answers "Kanaal kon niet gevonden worden.".
- **Who:** `DiscordAdmin`, `Deputy`, `Administrator`, `TournamentDirectors`
- **Example:** `nlbe removereaction toernooi-aanmelden 1 :two:`

## Administration

### `nlbe ignore`

Makes the bot ignore commands, or events, until you switch it on again with the same command. The command toggles: the bot answers "NLBE-Bot (`v ...`) negeert nu de commando's!" (or "... niet meer!").

- **Aliases:** none
- **Arguments:**
  - none: toggles ignoring **commands**. While ignored, the bot answers no command except `nlbe ignore`, so you can always switch it back on.
  - `events` (or `event`): toggles ignoring **events**: member joins and leaves, the rules reaction, replays and the other things the bot does on its own. Commands keep working. The daily nickname check is not an event and keeps running.
  - The setting is saved, so it stays after a restart. Use it for maintenance, or when the bot misbehaves.
- **Who:** `DiscordAdmin`, `Deputy`, `Administrator`, `TournamentDirectors`
- **Example:** `nlbe ignore`, `nlbe ignore events`

## Notes and open points

Things that look inconsistent in the current code, written down so they can be judged. They are not changed here.

- **Aliases.** The English name, the former Dutch name and at most one deliberate short alias (`bc`, `cm`, `dp`, `gl`, `hofp`, `si`) per command are kept. Single-letter aliases and truncated spellings (`v`, `r`, `s`, `t`, `verwijderre`, `gebrui`, ...) were removed because they were easy to trigger by accident. Commands that remove or change something (`removereaction`, `removeplayerhof`, `renameplayerhof`, `resethof`, `migratehof`, `ignore`) have no short alias.
- **`nlbe user` and a number.** A single argument is always a name search, also when it is a number (`nlbe user 1` looks for the name `1`). Only `nlbe user -i 1` searches by ID.
- **Wargaming tournaments.** `nlbe tournaments` shows the Wargaming tournaments, not the sign-ups in Discord; those are shown by `nlbe teams`.
