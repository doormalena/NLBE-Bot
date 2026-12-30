# Tournaments, polls and reaction tools

This guide is for moderators, deputies and tournament directors. It describes how members sign up for a tournament, what the bot writes to the tournament log channel, the commands `tournament`, `tournaments`, `teams` and `tagteams`, the deputy poll (`deputypoll`), and the reaction tools `react` and `removereaction`. It describes the behavior as built today. For the overall structure, see [Architecture](architecture.md); for the member flows, see [User management](user-management.md).

All three parts are optional and off by default. Each has a feature switch in `NLBEBot:Features`:

| Feature switch | Turns on | Needs |
|---|---|---|
| `Tournaments` | The sign-up reactions and the log, and the commands `tournament`, `tournaments`, `teams` and `tagteams`. | Channels `TournamentSignUp` and `TournamentLog`, role `TournamentDirectors`. |
| `Polls` | The command `deputypoll`. | Channels `Deputies`, `DeputiesPolls` and `BotNotifications`, roles `DeputyNlbe` and `DeputyNlbe2`. |
| `ReactionTools` | The commands `react` and `removereaction`. | Channel `TournamentLog`. |

The IDs of a feature are checked when the bot starts: with a feature on and an ID missing (0), the bot refuses to start and names the setting. A feature that is off has no commands (they are unregistered, so `nlbe help` does not list them and the bot treats them as unknown commands), and its events are ignored (logged at `Debug`). The channel and role IDs are in the `ChannelIds` and `RoleIds` sections of the configuration. The bot needs permissions in these channels (including Mention Everyone for the tournament announcement and the polls), see [the channel permissions in the Discord application setup guide](discord-application-setup-guide.md).

Like every command, these are answered only on the NLBE server and are ignored while commands are ignored (`nlbe ignore`). A member without one of the roles of the command gets an embed titled `Geen toegang`: ":raised_back_of_hand: Je hebt onvoldoende rechten om dit commando uit te voeren!". A command shows an hourglass reaction (:hourglass_flowing_sand:) on the message while it runs, replaced by :white_check_mark: when it is done, or by :x: when it failed.

| Part | Commands | Code |
|---|---|---|
| [Tournaments](#tournaments) | `tournament`, `tournaments`, `teams`, `tagteams` | `TournamentCommands`, `TournamentService`, `MessageEventHandler` |
| [Deputy polls](#deputy-polls) | `deputypoll` | `DeputyPollCommands.HandleDeputyPoll` |
| [Reaction tools](#reaction-tools) | `react`, `removereaction` | `ReactionCommands.HandleRespond`, `HandleRemoveResponse` |

## Tournaments

An NLBE tournament is announced in the sign-up channel (`ChannelIds:TournamentSignUp`, called Toernooi-aanmelden in the code). Members sign up by clicking a tier reaction. The bot writes one line per sign-up to the tournament log channel (`ChannelIds:TournamentLog`, `#toernooi-log` on the NLBE server), and the command `teams` rebuilds the teams from that log.

### Who may do what

| Command | Aliases | Roles (`RoleIds:...`) |
|---|---|---|
| `nlbe tournament` | `toernooi`, `to`, `toer`, `t` | `TournamentDirectors` |
| `nlbe tournaments` | `toernooien`, `trn` | `TournamentDirectors` |
| `nlbe teams` | `te`, `tea`, `team` | `Nlbe`, `Nlbe2`, `DiscordAdmin`, `Deputy`, `Administrator`, `TournamentDirectors` |
| `nlbe tagteams` | `tt`, `tagt`, `tagte`, `tagtea`, `tgt`, `tgte`, `tgtea`, `tgteam`, `tte`, `ttea`, `tteam` | `DiscordAdmin`, `Administrator`, `TournamentDirectors` |

Signing up needs no role: every member can click a reaction.

### Announcing a tournament

```
nlbe tournament "<type>" "<when>" <tier> [<tier> ...]
```

| Argument | Meaning |
|---|---|
| `type` | The kind of tournament, between quotes when it has spaces. An empty `""` means `Quick Tournament`. |
| `when` | Free text, between quotes when it has spaces (for example `"Morgen 20u"`). The bot does not read it as a date. |
| tiers | One or more tiers separated by spaces, each a number from 1 to 10. |

Example: `nlbe tournament "" "Morgen 20u" 6 8 10` announces a Quick Tournament with sign-up for tier 6, 8 and 10.

The bot posts an embed titled `Toernooi` in the sign-up channel, with `@everyone` in the message. The embed has the fields `Type`, `Wanneer?` and `Organisator` (the in-game name, with the clan tag, of whoever ran the command). The bot adds one reaction per tier (:six:, :eight:, :keycap_ten:, and so on). These reactions are the sign-up buttons, and they also decide which tiers count: a tier without a bot reaction cannot be signed up for.

The command answers in the channel where it was used when the input is wrong:

| Answer | Cause |
|---|---|
| `**Je moet minstens één tier geven!**` | No tiers. |
| `**Je moet als tiers getallen opgeven!**` | A tier is not a number. |
| `**De tiers moeten groter dan 0 en maximum 10 zijn!**` | A tier is outside 1 to 10. |

### Signing up

```mermaid
flowchart TD
    start(["A member reacts in the sign-up channel"]) --> bot{"The reacting user<br/>is a bot?"}
    bot -->|yes| endIgnored(["Ignored (the bot's own tier reactions)"])
    bot -->|no| feature{"Tournaments<br/>enabled?"}
    feature -->|no| endOff(["Ignored (Debug log)"])
    feature -->|yes| own{"The sign-up message is by the bot<br/>and the emoji is a tier 1-10?"}
    own -->|no| endOther(["Nothing logged<br/>(teams reads the reactions instead)"])
    own -->|yes| offered{"Did the bot react with this emoji?<br/>(is the tier offered)"}
    offered -->|no| remove["Remove this emoji from the message<br/>(all reactions with it)"]
    offered -->|yes| member{"Member found<br/>on the server?"}
    member -->|no| warn(["Warning log, nothing written"])
    member -->|yes| logLine["Write a line to the tournament log channel:<br/>date|Teams|name|emoji|organiser|user ID"]
```

Only the sign-up messages posted by the bot are logged. A sign-up message that a person posted by hand in the sign-up channel is not logged; `teams` reads its reactions directly (see [Showing the teams](#showing-the-teams)). A reaction with an emoji that is not a tier (not :one: to :keycap_ten:) is ignored.

When a member removes their reaction, the bot removes their line from the log (matched on name and emoji, within the log entries of that sign-up message). If that was the last reaction with that emoji, the bot puts its own reaction back, so the tier stays available. When the sign-up message itself is deleted, the bot removes all log lines of that message.

Reactions made while the bot was offline, or while events were ignored (`nlbe ignore events`), are caught up when the server becomes available again (startup, or a reconnect with a new session; see [Catching up after downtime](user-management.md#catching-up-after-downtime)), only when the `Tournaments` feature is on. The bot looks at the latest 5 messages in the sign-up channel that it posted itself, and writes a log line for every reaction with a tier emoji (not from a bot) that has no line yet (matched on user ID and tier within the log lines of that announcement). The catch-up is bounded on purpose: a sign-up on an announcement older than the latest 5 messages, or older than the oldest of the 100 log messages that can be read, is not caught up. It also does not remove log lines: a member who withdrew their reaction while the bot was offline stays in the log until the reaction is removed again or a moderator uses `removereaction`. The log is only read for the latest 100 messages: older entries are not found, deleted or shown.

### The tournament log channel

Each sign-up is one message in the tournament log channel. The format is:

```
<date>|Teams|<display name>|<tier emoji>|<organiser>|<user ID>
```

Example: `5-03-2026 20:05:09|Teams|Piet|6️⃣|Jan|123456789012345678`.

| Part | Meaning |
|---|---|
| `date` | The date and time (local time of the server, format `d-MM-yyyy H:mm:ss`) of the sign-up message in the sign-up channel, not of the click. All sign-ups for one announcement share the same date, and that is how they are matched with it. Discord timestamps are UTC, so every read and write of the log converts the message time to local time first; the server does not have to run on UTC. |
| `Teams` | The kind of line. Other lines in the tournament log channel are ignored by the tournament code. |
| display name | The display name of the member at the moment of the sign-up (markdown is escaped). |
| tier emoji | The emoji they clicked, as the emoji itself (for example a keycap digit). |
| organiser | The `Organisator` field of the announcement (or the author's display name when the announcement has no embed). |
| user ID | The Discord ID of the member. |

A line that does not start with a date in this format is skipped when the log is read. The `|` character is the separator, so the lines are best left alone: remove a sign-up by removing the reaction (or with `removereaction`, see below), not by editing or deleting log messages by hand. Deleting a log line removes that sign-up from `teams`.

### Showing the teams

```
nlbe teams [<number>]
```

| Argument | Meaning |
|---|---|
| `number` | Optional. Which sign-up message to show, counted from the most recent message in the sign-up channel: `1` (the default) is the latest, `2` the one before, up to `100`. |

Examples: `nlbe teams` and `nlbe teams 1` show the latest tournament, `nlbe teams 2` the one before.

The number counts all messages in the sign-up channel, not just announcements. The bot then does one of two things:

- When the message was posted by the bot, it takes the log lines with the date of that message. It posts an embed titled `Teams` with the description `Organisator: <name>` and a field `Tier VI` (and so on) for each tier, with a numbered list of the participants by their in-game name with the clan tag. A list that does not fit in one field continues in a field with `(vervolg)` in its name. With more than one tier, an extra field `Alle deelnemers (<n>):` lists every participant once, including the organiser. When nobody signed up, the bot posts no embed.
- When the message was posted by someone else, it reads the reactions on that message instead of the log, and shows them in the same embed, with the author of the message as organiser. When there are no tier reactions, the bot posts no embed. A member who signed up in more than one tier (recognised without the clan tag, which can change in between) is marked in each of those tiers: a name in `code` format when the member is in exactly two tiers, **bold** when only in that tier, plain when in three or more. Then the stored name is shown, not the current one. Someone who reacted and left the server is shown as `Onbekend lid (<user ID>)`.

Answers for wrong input:

| Answer | Cause |
|---|---|
| `**Je mag maar één cijfer meegeven!**` | More than one argument. |
| `**Je moet cijfer meegeven!**` | The argument is not a number. |
| `**Het getal mag maximum 100 zijn!**` | The number is above 100. |
| `**Het getal moet groter zijn dan 0!**` | The number is below 1. |
| `**Dit bericht kon niet gevonden worden!**` | The channel has fewer messages than the number. |
| `**De teams konden niet geladen worden.**` | The teams could not be read. |

### Tagging the participants

```
nlbe tagteams [<message>]
```

Run it in the channel where the message must be posted. The bot deletes your command, reads the teams of the latest sign-up message (like `teams 1`), and posts one message in that channel that mentions the organiser and every participant once, in bold, followed by your text (the optional `message`, all remaining words). Example: `nlbe tagteams We starten over 5 minuten!`.

Answers: `**De teams konden niet geladen worden.**`, `**De mentions konden niet geladen worden.**` and `**Er konden geen mentions geladen worden.**` (nobody to tag, for example no sign-ups yet). A member who left the server is mentioned by name with an `@` in front of it, without a real mention. For a sign-up message that someone posted by hand, `tagteams` tags the members who reacted with a tier emoji, like `teams` reads them.

### Showing Wargaming tournaments

```
nlbe tournaments [<number>]
```

This command has nothing to do with the sign-up channel or the log: it reads the tournaments from the Wargaming API: the tournaments that have a start date and that are upcoming or recent (ended at most 30 days ago; without an end date, started at most 30 days ago), in reverse order of the Wargaming list.

- Without a number (or with a value that is not a positive number) it lists them: `<n>: <title> -> Tiers: <lowest> - <highest> -> Registraties: <start> - <end>` per tournament, with the tiers as Roman numerals. With none, it answers `**Geen enkel toernooi kon ingeladen worden.**`.
- With a number, it shows that tournament as an embed titled `1ste toernooi`, `2de toernooi`, and so on. The fields (shown when Wargaming has the value) are `Titel`, `Status`, `Overige regels`, `Start op`, `Registreren`, `Matchen beginnen op`, `Matchen eindigen op`, `Minimum spelers vereist`, `Prijsbeschrijving`, `Inschrijvingsgeld`, `Winnaarsgeld`, `Extra media link`, `Tiers`, `Type`, `Staat`, `Best of`, `Regels` and `Toernooi beschrijving`. Long texts are split into extra fields.
- More than one argument gives `**Je mag maar 1 extra waarde meegeven.**`, and a number above the number of tournaments gives `**Er zijn maar <n> toernooien beschikbaar.**`.

### What a tournament director does

```mermaid
sequenceDiagram
    autonumber
    actor D as Tournament director
    participant B as Bot
    participant S as Sign-up channel
    participant L as Tournament log channel
    actor M as Member

    D->>B: nlbe tournament "" "Morgen 20u" 6 8 10
    B->>S: Embed 'Toernooi' with @everyone and reactions 6, 8, 10
    M->>S: Clicks the 8 reaction
    S->>B: Reaction added
    B->>L: date|Teams|Piet|emoji 8|Jan|user ID
    D->>B: nlbe teams
    B->>L: Reads the log lines of that date
    B->>D: Embed 'Teams' (Tier VIII: Piet, ...)
    D->>B: nlbe tagteams Start over 5 minuten
    B->>S: Mentions of all participants + the text
```

Tips:

- To open an extra tier after the announcement, add the bot's reaction with `nlbe react` (see [Reaction tools](#reaction-tools)). Reactions of the bot on its own announcement are what make a tier valid.
- To remove a tier, or to clear all sign-ups for a tier, use `nlbe removereaction`. It also removes the matching log lines.
- When a name is wrong in the log (a member changed their name after signing up), the participant is shown with their current name when they are still on the server, and otherwise with the name in the log.

## Deputy polls

A deputy poll lets the deputies vote about a clan member: a new candidate, an inactive member, or a switch from NLBE2 to NLBE. The bot looks the player up, asks for confirmation, and posts the poll in the polls channel (`ChannelIds:DeputiesPolls`) with three voting reactions.

### Who may use it

`nlbe deputypoll` (aliases `dp`, `dpo`, `dpol`, `dpoll`, `depoll`, `deppoll`, `depupoll`, `deputpoll`) is for the roles `Deputy`, `DeputyNlbe`, `DeputyNlbe2` and `DiscordAdmin`. It must be used in the deputies channel (`ChannelIds:Deputies`) or the Bot Notifications channel (`ChannelIds:BotNotifications`). Elsewhere the bot answers `**Je mag deze commando enkel vanuit <deputies channel> uitvoeren!**`.

### Arguments

```
nlbe deputypoll <tag> <subject> <player name> [<clan name>]
```

| Argument | Values |
|---|---|
| `tag` | Who is mentioned above the poll: `nlbe` (the `DeputyNlbe` role), `nlbe2` (the `DeputyNlbe2` role) or `all` (the general `Deputy` role; when that role does not exist, both clan deputy roles). Anything else gives `**Je hebt een verkeerde `Tag` meegegeven.**`. |
| `subject` | `nieuw` (a new candidate), `inactief` (an inactive member) or `overstap` (a member of NLBE2 who wants to move to NLBE). Anything else gives `**Je hebt een verkeerde `Wat` meegegeven.**`. |
| `player name` | The WoTB player name, one word (between quotes if it has a space). The bot searches for names that start with it. |
| `clan name` | Only for `nieuw`: the clan the candidate wants to join (all remaining words). Without it the bot answers `**Je moet de clan meegeven waarin de speler wilt joinen!**`. |

Examples: `nlbe deputypoll nlbe nieuw SomePlayer NLBE`, `nlbe deputypoll all inactief SomePlayer`, `nlbe deputypoll nlbe2 overstap SomePlayer`.

### Flow

```mermaid
flowchart TD
    start(["nlbe deputypoll tag subject name [clan]"]) --> channel{"Used in the deputies<br/>or Bot Notifications channel?"}
    channel -->|no| wrongChannel(["'Je mag deze commando enkel vanuit ... uitvoeren!'"])
    channel -->|yes| tag{"Known tag<br/>(nlbe, nlbe2, all)?"}
    tag -->|no| badTag(["'Je hebt een verkeerde Tag meegegeven.'"])
    tag -->|yes| subj{"Known subject<br/>(nieuw, inactief, overstap)?"}
    subj -->|no| badSubj(["'Je hebt een verkeerde Wat meegegeven.'"])
    subj -->|yes| search["Search the player name (starts with)"]
    search --> found{"Player found?"}
    found -->|no| notFound(["'Gebruiker (name) kon niet gevonden worden!' Stop"])
    found -->|"several"| pick["Numbered list: type the number or name<br/>(time-limit)"]
    pick --> info
    found -->|one| info["Show the player's info"]
    info --> ask["Ask: 'Is dit de gebruiker dat je zocht? ( ja / nee / stop )'"]
    ask -->|no answer in time| timeout(["'Time-out: Geen antwoord.' Stop"])
    ask -->|stop| stopped(["Stop, no poll"])
    ask -->|ja| load["Load the clan info"]
    ask -->|anything else| again["Ask: 'Geef opnieuw een naam:'"]
    again -->|no answer in time| timeout
    again -->|new name| search
    load --> clan{"nieuw without<br/>a clan name?"}
    clan -->|yes| noClan(["'Je moet de clan meegeven waarin de speler wilt joinen!'"])
    clan -->|no| post["Post the poll in the polls channel<br/>with the reactions thumbsup, thinking, thumbsdown"]
```

Step by step:

1. The bot checks the channel, the tag and the subject. Each failure gives an answer in the channel and no poll.
2. It searches the player name. When more than one player matches, it shows a numbered list; answer with the number or the name. With no match it answers `**Gebruiker (`<name>`) kon niet gevonden worden!**`.
3. It shows the info of the found player and asks `**Is dit de gebruiker dat je zocht? ( ja / nee / stop )**`.
4. `ja` accepts the player. `stop` ends the command without a poll. `nee`, or any other answer, makes the bot ask `**Geef opnieuw een naam:**`, after which it searches for the new name and asks again, as often as needed.
5. The bot waits for each answer for `NLBEBot:DiscordTimeOutInSeconds` seconds (default 30). After that it posts `` `Time-out: Geen antwoord.` `` and stops, without a poll. Only the person who ran the command can answer.
6. It loads the clan info and posts the poll. For `inactief`, the last battle and the total number of battles (regular and rating battles together, as in the profile in the game) come from the Wargaming API, which has no numbers per period. When Wargaming gives no total, the poll says `een **onbekend** aantal battles`. The API does have the last battle in each tank, so the poll also shows in how many different tanks the player played in the last 30 and 90 days. That is not a number of battles: a player who always plays the same tank counts as one tank. The poll leaves this line out when the player played no tank in the last 90 days, or when Wargaming does not give the tanks. The link to Blitzstars is always there: the bot does not open it, so it does not know whether Blitzstars follows the player.

### The poll

The poll is an embed titled `Poll` in the polls channel, with the tag (a mention) above it, the name of the deputy who ran the command as author, and the reactions :thumbsup: (akkoord), :thinking: (neutraal) and :thumbsdown: (niet akkoord). The text depends on the subject. `<name>` is the player name in bold; `<clan>` is the clan the candidate wants to join in bold for `nieuw`, and ` van **<TAG>**` (the current clan, nothing without one) for `inactief`.

| Subject | Text |
|---|---|
| `nieuw` | `Er heeft zich een nieuwe kandidaat voor <clan> gemeld, <name>. Dit zijn zijn stats:` followed by a Blitzstars link, `Graag hieronder stemmen.` |
| `inactief` | `<name><clan> heeft zijn laatste battle gespeeld op <date> en heeft in totaal **<battles>** battles gespeeld.` `Speelde in de laatste 30 dagen in **<tanks>** verschillende tanks en in de laatste 90 dagen in **<tanks>**.` `Meer details op Blitzstars, als de speler daar gevolgd wordt.` (with a link to the player) `Deze speler sloot zich op <date> aan in de clan.` `Zullen we afscheid van hem nemen?` `Graag hieronder stemmen.` |
| `overstap` | `<name> zou graag willen overstappen van NLBE2 naar NLBE.` `Gaan jullie hiermee akkoord?` `Graag hieronder stemmen.` |

The dates are written as `d-m-yyyy`. When Wargaming has no date for the last battle or for the join date, the text says `een onbekende datum`. The bot only posts the poll: it does not count votes or act on the result. A deputy gives roles or removes the member by hand.

## Reaction tools

Two commands let the bot add or remove a reaction on any message in a channel. They are mostly used on the sign-up channel (to add a tier or to clear one) and on polls. Roles for both: `DiscordAdmin`, `Deputy`, `Administrator` and `TournamentDirectors`. They need the `ReactionTools` switch.

### React

```
nlbe react <channel name> <message number> <emoji>
```

Aliases: `reageer`, `r`, `re`, `rea`, `reag`, `reage`, `reagee`.

| Argument | Meaning |
|---|---|
| `channel name` | The exact name of the channel (without `#`; case sensitive), for example `toernooi-aanmelden`. |
| `message number` | Which message, counted from the most recent one: `1` is the latest, `4` the fourth most recent. |
| `emoji` | A standard emoji by name, for example `:two:` or `:tada:`. |

Example: `nlbe react toernooi-aanmelden 1 :two:` adds :two: to the most recent message in toernooi-aanmelden. The reaction is added by the bot. Answers:

| Answer | Cause |
|---|---|
| `**Reactie(<emoji>) van bericht(<n>) in kanaal(<channel>) is toegevoegd!**` | Done. |
| `**De emoji(<emoji>) geen bestaande emoji!**` | The emoji is not a standard emoji. |
| `**Kon geen reactie(<emoji>) toevoegen bij bericht(<n>) in kanaal(<channel>)!**` | Discord refused it, for example the bot may not react in that channel. |

When the message number is below 1, no channel has that name, or the channel has fewer messages than the number, the bot answers `**Dat getal is te klein, het moet groter dan 0 zijn!**`, `**Kanaal(<channel>) kon niet gevonden worden.**` or `**Bericht(<n>) bestaat niet in kanaal(<channel>).**`, and marks your message with :x: instead of :white_check_mark:.

### Remove reaction

```
nlbe removereaction <channel name> <message number> <emoji>
```

Aliases: `verwijderreactie`, `vr`, `v`, `ve`, `ver`, `verw`, `verwi`, `verwij`, `verwijd`, `verwijde`, `verwijder`, `verwijderr`, `verwijderre`, `verwijderrea`, `verwijderreac`, `verwijderreact`, `verwijderreacti`, `verwijdereactie`.

The arguments are the same as for `react`. The bot removes all reactions with that emoji from the message, from every user, including its own. Example: `nlbe removereaction polls 4 :tada:`. The command needs the tournament log channel to be configured; when the bot cannot find it, it answers `**Het toernooi-logkanaal kon niet gevonden worden, dus de reactie is niet verwijderd.**` and logs a warning. Answers:

| Answer | Cause |
|---|---|
| `**Reactie(<emoji>) van bericht(<n>) in kanaal(<channel>) is verwijderd!**` | Done. |
| `**Kon reactie(<emoji>) van bericht(<n>) in kanaal(<channel>) niet verwijderen!**` | The message or the permission is missing. |
| `**Kanaal kon niet gevonden worden.**` | No channel has that name. |
| `**Dat getal is geen bruikbaar getal!**` / `**Dat getal is te klein, het moet groter dan 0 zijn!**` | The message number is not a number, or below 1. |
| `**Het gegeven emoji is geen bestaande emoji!**` | The emoji is not a standard emoji. |

In the sign-up channel, on a message of the bot, the bot also removes the log lines of the users whose reaction it removed, and says `**In de log werden er ook aanpassingen gedaan om het teams commando up-to-date te houden.**`. So `teams` stays correct when you clear a tier. The tier itself is gone too, because the bot's own reaction was removed: put it back with `nlbe react` when sign-ups should stay possible.

## Related settings

| Setting | Used for |
|---|---|
| `NLBEBot:Features:Tournaments`, `Polls`, `ReactionTools` | The feature switches above. |
| `NLBEBot:ChannelIds:TournamentSignUp`, `TournamentLog` | Sign-up channel and tournament log channel. |
| `NLBEBot:ChannelIds:Deputies`, `DeputiesPolls`, `BotNotifications` | Where `deputypoll` may run and where the poll is posted. |
| `NLBEBot:RoleIds:TournamentDirectors`, `DeputyNlbe`, `DeputyNlbe2`, `Deputy`, `DiscordAdmin`, `Administrator`, `Nlbe`, `Nlbe2` | The roles behind the commands. |
| `NLBEBot:DiscordTimeOutInSeconds` | How long the bot waits for an answer in the poll flow (default 30, range 1 to 300). |
| `NLBEBot:BotUserId` | The bot's own user ID. Sign-ups are only logged on messages of this user. |
