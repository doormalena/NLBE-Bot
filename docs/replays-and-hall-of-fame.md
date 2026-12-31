# Replays and Hall of Fame

This document describes what the bot does with replays that members post (a file or a WotInspector link), how a replay gets a place in the Hall of Fame, why a replay is refused, the Hall of Fame commands, and how the bot catches up on uploads it missed. It describes the behavior as built today and is written for moderators and members. For the overall structure, see [Architecture](architecture.md); for the member flows, see [User management](user-management.md).

| Topic | Code |
|---|---|
| [Posting a replay](#posting-a-replay) | `MessageEventHandler.HandleMessageCreated` |
| [Why a replay is refused](#why-a-replay-is-refused) | `AttachmentService.ReadReplayAsync` |
| [The Hall of Fame](#the-hall-of-fame) | `HallOfFameService` |
| [Hall of Fame commands](#hall-of-fame-commands) | `HallOfFameCommands` |
| [Catching up on missed uploads](#catching-up-on-missed-uploads) | `MessageEventHandler.CatchUpUploads`, `HallOfFameService.ProcessMissedUploads` |
| [Catching up on missed replay results](#catching-up-on-missed-replay-results) | `MessageEventHandler.CatchUpReplayResults` |
| [Replacing the bot application](#replacing-the-bot-application) | `nlbe migratehof` |

Like all events, a posted replay is dropped when `nlbe ignore events` is active or when it comes from another server than `NLBEBot:ServerId`.

## Posting a replay

A replay is a `.wotbreplay` file (the extension is checked in any letter case) attached to a message, or a link in the message to a replay that is already on WotInspector (see [A link instead of a file](#a-link-instead-of-a-file)). The bot only looks at messages of members (never of bots) in two channels:

| Channel (`NLBEBot:ChannelIds`) | What the bot does |
|---|---|
| `MasteryReplays`, posted by a member with the `Nlbe` or `Nlbe2` role | Reads the replay and checks it for the [Hall of Fame](#the-hall-of-fame). |
| `MasteryReplays`, posted by anyone else | Only posts the result. The replay never gets a Hall of Fame position. |
| `ReplayResults` | Only posts the result. |

Messages in other channels, including Bot Notifications (test replays in a dev/test environment instead), or from someone who is no longer a member of the server, are ignored. Only the first replay of a message is read; other attachments and links are ignored. A message with both a file and a link uses the file.

```mermaid
flowchart TD
    start(["Message with a .wotbreplay<br/>or a WotInspector link"]) --> chan{"Channel: MasteryReplays<br/>or ReplayResults,<br/>author a member, not a bot?"}
    chan -->|no| ignore(["Ignored"])
    chan -->|yes| clan{"MasteryReplays and<br/>role Nlbe or Nlbe2?"}
    clan -->|yes| hof["Hall of Fame check<br/>(see the Hall of Fame flow)"]
    clan -->|no| react1["Reaction: hourglass"]
    react1 --> read["Read the replay<br/>(size, rate and queue limits,<br/>zip check, WotInspector upload;<br/>a link: get it from WotInspector)"]
    read -->|refused| refused["Answer with the reason<br/>(see Why a replay is refused)<br/>Reaction: X"]
    read -->|"no result<br/>(timeout, outage, WotInspector has no battle)"| nothing["Warning or error in the log<br/>Reaction: X, plain message"]
    read -->|battle| result["Reply with the replay card:<br/>tank, player, scores, battle<br/>(weekly event line when it counts)"]
    result --> done["Reaction: check mark"]
```

### A link instead of a file

A link works the same as a file, in both channels: `https://replays.wotinspector.com/en/blitz/view/<replay id>/`, with or without the query behind it, in any language, and in the older form `/en/view/<replay id>`. The replay is not downloaded or uploaded: the bot gets the battle from WotInspector by the replay ID.

A link is untrusted input. Only `https` links on `replays.wotinspector.com` with a valid replay ID (32 hexadecimal characters) count; any other link is ignored, like a message without a replay. The bot never opens the posted link itself, it only uses the ID.

### The result message

The result is a replay card, posted as a reply to the replay. It looks like the message of the [weekly event](weekly-event.md#the-event-message), in blue:

> **WZ-120** (the title, linking to its BlitzKit page, with the picture of the tank on the right)
> 🇨🇳 China · Medium Tank · Tier IX · Tech tree
> Hoera! Je replay staat op **plaats 1** in de Hall Of Fame. 🏆
> [[NLBE] Player1](https://...) `4342` damage · [Bekijk de replay op WotInspector](https://...)
>
> **🎖️ Scores**
> XP: `1450` · Assist: `863` · Geblokkeerd: `400` · Vernietigd: `4` · Penetraties: `11`
>
> **⚔️ Battle**
> Map: [Himmelsdorf](https://...) · Type: Supremacy · Mode: Normal · Resultaat: Victory · Gestart: 27-12-2026 10:15
>
> **🏅 Achievements**
> Mastery badge: Ace Tanker · High Caliber

| Part | Content |
|---|---|
| Title, picture and details line | The [tank card](weekly-event.md#the-tank-card). When it cannot be loaded, the card shows the name and the tier; a tank that is not in the vehicle list is an `Onbekende tank` (both are logged as a warning). |
| Hall of Fame line | Only when the replay was checked for the [Hall of Fame](#the-hall-of-fame): the position, or why it did not get one. |
| Weekly event line | Only when the replay counts for it; see [below](#the-weekly-event-line). |
| Player line | The player name and the clan tag from the replay, linking to the statistics of the player on Blitzstars, the damage, and the link to the replay on WotInspector. |
| Scores | Base XP, assisted damage, blocked damage, destroyed tanks and penetrating shots, with the labels of the weekly event. |
| Battle | The map (linking to its page on [BlitzInfo](https://blitzinfo.app/en/wg/maps/), a 3D view with the bases and spawns; `NLBEBot:MapImages:PageBaseUri`), the battle type, the room type, victory, defeat or draw, and when the battle started (in the server's local time). What is not known is left out. |
| Achievements | The achievements the player earned. When they do not all fit, the last one is followed by `en 5 meer`. |

The player name is shown with markdown and mentions escaped, so a replay cannot ping anyone. The bot reads the title, the details line, the Hall of Fame line and the player line back when it [restores the Hall of Fame](#replacing-the-bot-application); results in the older formats, with a line per value, are still read too.

### The weekly event line

When the `WeeklyEvent` [feature](../README.md#feature-switches) is on and the replay counts for the running weekly event (the tank of the event, a normal, rating or tournament room, played during the week of the event), the card has, above the player, the place in the top 10 when the replay got one (`🎉 Gefeliciteerd, je staat nu op **plek 1** in de top 10 van het wekelijkse event!`), and a line with the other best scores it beat (`🎖️ Records (voor de eer): XP · Assist`). See [the weekly event](weekly-event.md). If checking the weekly event fails, the result is shown without the line.

### Reactions on the upload

The bot reacts on the member's message so everybody can see where it is.

| Reaction | Meaning |
|---|---|
| ⏳ | The bot is reading the replay. |
| ✅ | The result was posted (replays that are not checked for the Hall of Fame). |
| 👍 | The replay was added to the Hall of Fame. |
| 👎 | The replay was read, but did not get into the Hall of Fame (not good enough, or already in it). |
| ❌ | The replay was refused, could not be read, or was rejected for the Hall of Fame. The bot's answer (when it has one) says why. |
| 🔁 | The Hall of Fame could not be changed, so the replay is not added (yet). The next catch-up or `nlbe migratehof` checks the upload once more. If that fails too, the 🔁 is replaced by ❌ and the replay is not checked again. |

An upload that still has no 👍, 👎 or ❌ (🔁 does not count) was never finished by the bot (for example because it was offline); see [Catching up on missed uploads](#catching-up-on-missed-uploads).

## Why a replay is refused

A replay is untrusted input: it is downloaded by the bot and uploaded to WotInspector, or it is a link that is looked up there. So it is checked first. The limits per member and for waiting replays count files and links together; the size and the zip archive are only checked for a file. These limits are set under `NLBEBot:Replays` (see the [README](../README.md#other-settings)). The bot answers with a plain message in the channel and puts ❌ on the upload. Every refusal is logged at `Information`.

| Reason | Limit | Answer of the bot |
|---|---|---|
| The attachment is too large (checked before it is downloaded) | `MaxSizeInBytes`, 5 MB | `Deze replay is te groot (6,2 MB; het maximum is 5 MB). Een replay is meestal kleiner dan 1 MB.` |
| The attachment turns out to be larger while downloading (Discord reported a smaller size) | `MaxSizeInBytes` | `Deze replay is te groot; het maximum is 5 MB.` |
| The member sent too many replays | `MaxPerMemberPerMinute`, 5 per minute | `Je hebt de afgelopen minuut al 5 replay(s) gestuurd. Wacht even en stuur de replay dan opnieuw.` |
| Too many replays wait to be read | `MaxConcurrentReads`, 2 at the same time; the bot waits at most 2 minutes for a turn | `De bot is druk bezig met andere replays. Stuur de replay over een paar minuten opnieuw.` |
| The file is not a zip archive (a replay is one) | | `Dit bestand is geen geldige replay van World of Tanks Blitz.` |
| WotInspector cannot read the replay (it answers `Can't parse replay file`) | | `WotInspector kan deze replay niet lezen, dus ik kan er geen resultaat van tonen. Opnieuw posten helpt niet; probeer een andere replay.` |
| The linked replay is unknown to WotInspector or was deleted | | `Deze replay staat niet (meer) op WotInspector. Controleer de link, of stuur het bestand van de replay.` |

The numbers in the answers follow the configured values (the size in megabytes with a decimal comma). The check on the zip archive looks at the first bytes of the file, so a renamed picture or document is refused.

When the download, or the upload to (or, for a link, the answer of) WotInspector takes longer than `DownloadTimeoutInSeconds` or `UploadTimeoutInSeconds`, Discord or WotInspector cannot be reached or gives a server error, or WotInspector returns no battle, the bot puts ❌ on the upload, logs a warning (WotInspector is usually back after a while) and answers in the channel: `Ik kon de replay niet lezen: WotInspector reageerde niet of gaf geen resultaat. Dit is meestal tijdelijk. Probeer het later opnieuw door de replay nog een keer te posten.` The member posts the replay again later. Any other failure, such as an answer the bot does not understand, gets the same answer, but is logged as an error, so it reaches Bot Notifications.

An upload with ❌ is finished, so the [catch-up](#catching-up-on-missed-uploads) does not read it again.

## The Hall of Fame

The Hall of Fame (HOF) lists the best replays per tank. It lives in the `HallOfFame` channel as one embed message per tier, titled with the tier as a Roman numeral, `Tier I` to `Tier X` (messages are ordered from tier 10 at the top to tier 1 at the bottom). Every tank is a field, with a line per entry:

```text
1. [PlayerName](link to the replay) `2345 dmg`
```

A tier message holds at most 15 tanks and 6,000 characters; when a tier has more, the bot adds another message for it (see [When a message is full](#when-a-message-is-full)). A tier without replays says `Nog geen replays aan deze tier toegevoegd.`. When a tier message is missing, the bot creates it and moves the lower tiers down, from the bottom up, so a failure halfway loses nothing. The bot reads the latest 100 messages of the channel.

Older tier messages have the tier as a number emoji in the title (`Tier :nine:`). The bot still reads those, so nothing has to be migrated: such a message gets the Roman numeral the next time the bot changes it.

### The post with the rules

Above the tiers is a post of the bot with the rules, titled `Welkom in de Hall of Fame van NLBE`. An admin places it and changes its text with [`nlbe hofrules`](#hofrules). The bot recognizes it by its title and by being the author. All other commands and new scores leave it alone and on top. The backups do not have it, because they only have the tiers.

**The text does not follow the rules in the code.** When a rule changes, such as the number of replays per tank or which battles count, change the post with `nlbe hofrules` as well, and the default text in `HofRulesText.Default`.

### When a message is full

[Discord refuses a message](https://docs.discord.com/developers/resources/message#embed-object-embed-limits) with more than 6,000 characters in its title, description, field names and field values together. The links to the replays count in full. The bot checks the length before it changes a message:

- **A new tank** goes to the first message of the tier with room for it, and otherwise to a new message below them.
- **A tank that gets longer**, by a new score, a longer player name (`nlbe renameplayerhof`) or a longer tank name (`nlbe updatehof`), can make its message too long. Then the last tanks of that message move to another message of the tier, or to a new one.
- **Older scores** have a link of about 163 characters, because WotInspector added details of the battle to it. The bot leaves those details out when it reads a score, so the link becomes about 80 characters the next time the message changes. A backup keeps the links as they were, and `nlbe restorehof` puts them back like that.

The bot adds a tank to its new message before it removes it from the old one, so no score is lost when a step fails. The tank can be in both messages then. `nlbe hof` and `nlbe hofplayer` count its scores once, and the next replay that is checked for the tier removes the double tank. `nlbe updatehof` does that right away. When creating a message fails halfway, a lower tier can have the same tanks in two messages; the next new score in that tier empties one of them.

The log has the tier, the length and the limit when tanks move, when a message is almost full (from 5,400 characters; both `Information`), and when Discord refuses a change (`Error`, so it reaches Bot Notifications).

### When a replay gets a position

Only a replay that a member with the `Nlbe` or `Nlbe2` role posts in the `MasteryReplays` channel is checked. The checks run in this order; the first that fails ends the check.

```mermaid
flowchart TD
    start(["Replay of an NLBE member<br/>in MasteryReplays"]) --> read["Read the replay<br/>(refused: see above, reaction X)"]
    read --> typ{"Battle type<br/>encounter or supremacy?"}
    typ -->|no| rej1["'Je mag enkel de standaardbattles gebruiken!'<br/>Result without position, reaction X"]
    typ -->|yes| room{"Room type normal,<br/>tournament or rating?"}
    room -->|no| rej2["'De battle mag niet in een ... room gespeeld zijn!'<br/>Result without position, reaction X"]
    room -->|yes| clan{"Clan of the player in the replay<br/>in NLBEBot:ClanIds?"}
    clan -->|no| rej3["'Enkel replays van NLBE-clanleden mogen gebruikt worden!'<br/>Reaction X"]
    clan -->|yes| badge{"Tournament battle, mastery badge,<br/>or the most damage of all players?"}
    badge -->|no| rej5["'Deze replay telt niet mee voor de Hall Of Fame.'<br/>Result without position, reaction X"]
    badge -->|"yes, or badge not known"| tank{"Tank found?"}
    tank -->|no| rej4["'De tank van de replay kon niet gevonden worden!'<br/>Reaction X"]
    tank -->|yes| present{"Replay already<br/>in the Hall of Fame?"}
    present -->|yes| already["'Helaas... Deze replay staat al in de Hall Of Fame.'<br/>Reaction thumbs down"]
    present -->|no| full{"Tank has 3 entries?"}
    full -->|no| add["Add the entry"]
    full -->|yes| better{"More damage than<br/>the lowest entry?"}
    better -->|no| notgood["'Helaas...' not good enough<br/>Reaction thumbs down"]
    better -->|yes| replace["Add the entry,<br/>remove the lowest one"]
    add --> sort["Sort on damage, number the entries,<br/>edit the tier message"]
    replace --> sort
    sort -->|edited| worthy["'Hoera!' with the position<br/>Reaction thumbs up"]
    sort -->|"edit failed"| failed["'De Hall Of Fame kon niet aangepast worden!'<br/>Reaction X"]
```

The rules in short:

- **Who:** the player in the replay must be in one of the NLBE clans (`NLBEBot:ClanIds`, by default 865 and 48814). This is the clan the replay says the player is in at the time of the battle, not the Discord role of the poster: a clan member posting a replay of someone outside the clan is refused.
- **Which battles:** standard battles only (encounter and supremacy), in a normal, tournament or rating room. Special game modes and training rooms are refused with the answers above. For these rejections, the bot still posts the replay card (without a Hall of Fame line) after its answer.
- **Mastery badge or most damage:** the player must have earned at least a 3rd class mastery badge in that battle, or have done the most damage of all players, in both teams. It does not matter who won. Tournament battles are exempt: players don't get a mastery badge there, so a tournament replay always counts and only its damage decides. 3rd, 2nd and 1st class and Ace Tanker all count, also when the player already had the badge for that tank; a shared first place in damage counts too. A better badge gives no advantage: only the damage decides the place. A badge depends on the experience earned, which is lower after a defeat, so a defeat mostly gets in through the damage. Other replays are refused, but the bot still posts the replay card (without a Hall of Fame line), so the score counts for the weekly event. When WotInspector does not say which badge was earned, the replay is not refused and the bot logs a warning. Scores from before this rule stay in the Hall of Fame, also with `nlbe migratehof`, `nlbe updatehof` and `nlbe restorehof`.
- **Per tier and tank:** the entries are kept per tank, under the tier of the tank. A tank has at most 3 positions.
- **Order:** by damage, highest first. With equal damage, the entry that was added last comes first. A player can hold more than one position in the same tank.
- **Tank names:** as in the game (see [Weekly event](weekly-event.md#tank-names)). When a tank is still listed under its older name, such as `Object 140`, a new replay of it is added there, so the tank is not listed twice. [`nlbe updatehof`](#updatehof-and-restorehof) gives those tanks their current name (`Obj. 140`).
- **A tank that the game moved to another tier** is moved by the bot, [once a day](#automatic-moves), or by a moderator with [`nlbe updatehof`](#updatehof-and-restorehof). Until then, a new replay of it is added to the list under the old tier, so the tank keeps one list. When both tiers list the tank, the replay is compared with the scores of both, and added under the current tier. A tank in another tier is only recognized by its current name.
- **Replacing a result:** when a tank has 3 entries, a new replay only gets in with more damage than the lowest entry (equal damage is not enough). It then replaces the lowest entry, whoever that belongs to. The entries below move up or down accordingly.
- **Duplicates:** a replay is recognized by its WotInspector ID, so posting the same replay again changes nothing, also when it is listed under another tier.
- **At the same time:** changes are applied one at a time, also those of the commands below, so replays that come in together don't overwrite each other.

The result of a replay that got a position is a [replay card](#the-result-message) posted as a reply to the upload, with the line `Hoera! Je replay staat op **plaats 2** in de Hall Of Fame. 🏆`. A replay that was not good enough gets the line `Helaas... De statistieken van deze replay waren onvoldoende om in de Hall Of Fame te komen.`.

Other answers the bot can give while checking a replay:

| Answer | When |
|---|---|
| `**Deze replay telt niet mee voor de Hall Of Fame. Je hebt in de battle minstens een mastery badge van de 3e klasse nodig, of de meeste damage van alle spelers. Plaats een replay die daaraan voldoet.**` | In a normal or rating battle, the player earned no mastery badge and another player did more damage (or the player did none). The replay card follows. |
| `**Er ging iets mis bij het controleren van de HOF!**` followed by `**Dit is een speciale replay waardoor de gegevens niet fatsoenlijk ingelezen konden worden!**` | An unexpected error while checking the replay (logged at `Error`). |
| `**De Hall Of Fame kon niet aangepast worden! De bot probeert het later nog een keer.**` (first failure) or `**De Hall Of Fame kon niet aangepast worden! Vraag een moderator om hulp of plaats de replay later opnieuw.**` (the upload already has 🔁) | The tier message could not be edited. The upload gets 🔁 and is checked once more by the next catch-up or `nlbe migratehof`. The message gets the tool reaction as a maintenance mark. See [Replacing the bot application](#replacing-the-bot-application). |
| `**Het bericht van de tier van de replay kon niet gevonden worden! De bot probeert het later nog een keer.**` (or, when the upload already has 🔁, `... Vraag een moderator om hulp of plaats de replay later opnieuw.**`) | The upload gets 🔁, like above. No tier message was found or created, for example when the `HallOfFame` channel is missing, or when the channel holds tier messages of another bot (see below). |

A replay that lacks the player data gets no answer in Discord, only a warning in the log and ❌.

## Hall of Fame commands

All commands start with `nlbe ` and show ⏳ while running and ✅ when done (❌ when it fails). A member without the required role gets the embed `Geen toegang` with `:raised_back_of_hand: Je hebt onvoldoende rechten om dit commando uit te voeren!`. The roles are the ones configured under `NLBEBot:RoleIds`. A name with a space must be put between quotes, for example `nlbe hofplayer "Some Player"`.

| Command | Aliases | Who may use it | What it does |
|---|---|---|---|
| `nlbe hof` | `hf` | `Nlbe`, `Nlbe2` | Lists every player in the Hall of Fame with their number of positions, highest first. |
| `nlbe hofplayer <name>` | `hofp`, `hp`, `hofplaye`, `hofplay`, `hofpla`, `hofpl`, `hfplayer` | `Nlbe`, `Nlbe2` | Shows the positions of one player. |
| `nlbe removeplayerhof <name>` | `verwijderspelerhof` | `DiscordAdmin`, `Deputy` | Removes a player from the Hall of Fame. |
| `nlbe renameplayerhof <old name> <new name>` | `hernoemspelerhof` | `DiscordAdmin`, `Deputy` | Changes the name of a player in the Hall of Fame. |
| `nlbe resethof` | | `Administrator`, `DiscordAdmin` | Empties the Hall of Fame. |
| `nlbe migratehof` | `migreerhof` | `Administrator`, `DiscordAdmin` | Reposts the Hall of Fame as this bot and restores missed entries. |
| `nlbe updatehof` | `bijwerkenhof` | `Administrator`, `DiscordAdmin` | Replaces old tank names and tier titles, moves tanks to their current tier and removes double tanks, after a backup. |
| `nlbe restorehof` | `herstelhof` | `Administrator`, `DiscordAdmin` | Puts back a backup. |
| `nlbe hofrules [text]` | `hofregels` | `Administrator`, `DiscordAdmin` | Places the post with the rules, or shows or changes its text. |

### hof and hofplayer

`nlbe hof` posts an embed titled `Hall Of Fame plekken per speler`, with a code block that lists each player and their number of positions, the player with the most positions first (players with the same number are listed alphabetically). It reads the tier messages in the `HallOfFame` channel.

`nlbe hofplayer <name>` posts `Hall Of Fame plekken van <name>` with a field per tier, listing the player's positions per tank. The name is not case sensitive. For a player without positions, the description says `Deze speler heeft nog geen plekken in de Hall Of Fame gehaald.`

Underscores in names are shown as a look-alike character in the Hall of Fame (otherwise Discord would read them as markdown). The commands handle that for you: type the name with a normal underscore.

### removeplayerhof and renameplayerhof

Both change the tier messages without confirmation, after saving a [backup](#updatehof-and-restorehof). The name must match the name in the Hall of Fame exactly, including capitals. The player is changed in every tier where they appear; the bot answers per tier:

| Command | Answer per tier | When the name is not found |
|---|---|---|
| `removeplayerhof` | `**<name> werd verwijderd uit tier <Roman numeral>**` | `**Persoon met `<name>` als naam komt niet voor in de HOF.**` |
| `renameplayerhof` | `**<old name> werd veranderd naar <new name> in tier <Roman numeral>**` | `**Persoon met `<old name>` als naam komt niet voor in de HOF.**` |

When a message of a tier could not be changed, the bot answers for that tier `**Tier <Roman numeral> kon niet (helemaal) aangepast worden, dus <name> kan daar nog in staan.** Zie het log en voer het commando later nog eens uit.` and puts ❌ on the command. The other tiers are still changed, and running the command again does the rest.

After removing a player, the places in that tank move up (the remaining entries are numbered again). A tier message that loses its last entry keeps its title. Use `renameplayerhof` when a player changed their in-game name, so their positions stay together. The commands answer `**Hall Of Fame kanaal kon niet gevonden worden!**` when the `HallOfFame` channel is missing. Like every edit of a tier message, they only work on messages that this bot posted (see [Replacing the bot application](#replacing-the-bot-application)).

### resethof

`nlbe resethof` removes all replays from the Hall of Fame: every tier message is reset to `Nog geen replays aan deze tier toegevoegd.`, missing tier messages are created and extra ones are deleted, so there is one message for each tier 1 to 10 afterwards. Pinned messages in the channel are left alone. When it is done, the bot answers `**De Hall Of Fame is gereset!**`.

**The command asks for confirmation.** It first shows how many tier messages will be reset and waits for `ja` from the same user within 5 minutes; any other answer, or no answer, cancels it with `**Geannuleerd: er is niets aangepast.**`. It only runs for someone with the `Administrator` or `DiscordAdmin` role. Before the reset, the bot saves a [backup](#updatehof-and-restorehof), which `nlbe restorehof` puts back.

### migratehof

`nlbe migratehof` repairs the Hall of Fame after the bot application was replaced, and also restores entries that never reached it. It first shows a preview and changes nothing until the caller confirms.

```mermaid
flowchart TD
    start(["nlbe migratehof"]) --> preview["Preview: tier messages to repost,<br/>results to add, missed uploads to check"]
    preview --> any{"Anything to do?"}
    any -->|no| nothing["'Er is niets te migreren of te herstellen:<br/>de Hall Of Fame is bijgewerkt.'"]
    any -->|yes| ask["Show the preview<br/>'Typ ja binnen 5 minuten om dit uit te voeren.'"]
    ask --> answer{"Caller answers 'ja'<br/>within 5 minutes?"}
    answer -->|"no, other answer or none"| cancel["'Geannuleerd: er is niets aangepast.'"]
    answer -->|yes| repost["Repost all tier messages as this bot<br/>(same order), then delete the old ones"]
    repost --> restore["Restore from the MasteryReplays channel,<br/>since the bot joined the server, oldest first"]
    restore --> summary["Summary: 'Hall Of Fame hersteld!'"]
```

The preview (`Voorbeeld van nlbe migratehof: er is nog niets aangepast.`) shows how many tier messages are reposted (and how many of them are from another bot), the results that would be added (up to 10 listed, with player, tank, tier, damage and position), and the missed uploads that would be checked (up to 10 listed, with the in-game name and clan tag of the member, the date and the file, or the replay ID of a link). The caller must answer `ja` (capitals do not matter) in the same channel, within 5 minutes; anything else cancels.

After the confirmation, the bot saves a [backup](#updatehof-and-restorehof). Then:

1. **Repost.** Every tier message is posted again by this bot, in the same order (after the [post with the rules](#the-post-with-the-rules), when there is one), and only then are the old messages deleted, so a failure never loses entries. Answer: `**<n> Hall Of Fame bericht(en) opnieuw geplaatst!**` (or `**Alle Hall Of Fame berichten zijn al van deze bot.**`).
2. **Restore.** The bot reads the `MasteryReplays` channel from the moment it joined the server and:
   - adds results of the bot that report a Hall of Fame position (the `Hoera!` line, in older messages `Hall of Fame position` or `Positie in HOF`) but are not in the Hall of Fame;
   - checks replay uploads of NLBE members that the bot never finished, as if they were just uploaded (the result is posted as a reply to the upload). This includes messages with a WotInspector link, also from before the bot could read links.
3. The usual rules apply, so running the command again is safe: a replay that is in the Hall of Fame is skipped, and a tank with 3 entries only takes a replay with more damage than its lowest entry. A result of a tank that the game moved since then goes to the tier the tank has now.

The final answer is `**Hall Of Fame hersteld!**` with the number of results added, already present and no longer good enough, the number of missed uploads checked and skipped (the author is no longer an NLBE member) and the number of failures (`Mislukt: <n> (zie het log).`).

### updatehof and restorehof

`nlbe updatehof` replaces what is out of date in the tier messages: tanks under an older name get the name in the game, and titles with a number emoji (`Tier 9️⃣`) get a Roman numeral (`Tier IX`). It also removes a tank from a message when another message of the tier has it with the same or better scores, and moves a tank to its current tier when the game changed that (see [below](#a-tank-in-another-tier)). The preview lists:

- the number of messages and titles that change, and the tanks that are renamed (up to 10 listed);
- the double tanks that are removed from one of their two messages (up to 10 listed);
- all tanks that move, with their old and new tier;
- all scores that are dropped, when a tank was listed twice (in two messages, in two tiers, or under both names in one message): the best 3 are kept;
- the tanks that keep their old name, because another message of the tier already has the current name.

A long preview takes more than one message; the last one asks for the confirmation.

A tank in two messages that each have a score the other one needs, a name of two tanks (`Chi-Ha`) and a name the bot does not know stay as they are. The command changes nothing when the tank list or the other names are not available, or when another bot posted some of the messages (run `nlbe migratehof` first).

#### A tank in another tier

Now and then the game moves a tank to another tier. `nlbe updatehof` then moves its scores to the messages of the current tier. When the tank is already listed there, the two lists become one: each replay once, with the best 3 scores. A tank stays where it is when the bot does not know it, when its name is also a name of another tank, or when the Hall of Fame has no messages for its tier (above X).

The bot first writes the tank to its new tier. Then it reads the messages again, and only removes the tank from the old tier when the new one really has its scores. When a step fails, the tank can be in both tiers, but no score is lost: `nlbe hof` and `nlbe hofplayer` count its scores once, and running `nlbe updatehof` again finishes the move.

#### Automatic moves

The bot also looks for these tanks itself: at the start of every day (the first heartbeat after midnight, server time) and when it starts, right after the daily backup (`MoveHallOfFameTanksJob`). It moves them in the same way, after a backup of its own, and reports every move and every score that drops out of the best 3 in Bot Notifications. When there is nothing to move, there is no message. It does nothing else that `nlbe updatehof` does: other tanks keep their name and double tanks in one tier stay. Only a message it has to edit also gets the current title (`Tier IX`), and a tank that moves gets its current name.

Nobody confirms these moves, so the bot is careful:

| Situation | What the bot does |
|---|---|
| Wargaming and BlitzKit give a tank the same tier, and it is listed under another one | Moves it. |
| Both have the tank with a different tier, or only one of them has it and it is listed under another tier | Leaves the tank where it is and reports it, with the tier of each source. Other tanks can still move. |
| More than 5 tanks are not in their tier (a tank without a certain tier counts too) | Moves nothing and lists them for `nlbe updatehof`. The game changes a few tanks at a time, so more can also mean that the data is wrong. |
| The tank data is missing or incomplete (fewer than half of the tanks are in both sources), or the BlitzKit data is more than 2 days old | Checks nothing, logs one warning, and tries again every hour. |
| Another bot posted some of the tier messages, or one cannot be read | Moves nothing and reports it. |
| The backup fails | Moves nothing and reports it. It tries again the next day. |
| An edit fails halfway | Reports which moves are not complete, and finishes them the next day. The scores are still in the old tier. |

A problem is reported once, also when the bot restarts (`IBotState.ReportedHofTierProblems`), and again when it changes: for example when another tank is added. All changes of the Hall of Fame wait for each other, so the check never runs in the middle of a command or an upload.

After `nlbe restorehof` puts back a backup from before a move, the tank is under its old tier again, so the bot moves it again at the next check.

**Backup.** Every command that changes the Hall of Fame (`updatehof`, `restorehof`, `resethof`, `migratehof`, `removeplayerhof`, `renameplayerhof`, and `hofrules` when it places the post) makes a backup before its first edit, after `ja` when it asks for it. The bot saves all tier messages as they are in Discord to `hof-backups\hof-<date>-<time>.json` in its own folder (UTC time). When that fails, nothing is changed: `**De back-up kon niet gemaakt worden, dus er is niets aangepast.** Zie het log.` There is no backup when the command has nothing to change. The bot makes a backup before an [automatic move](#automatic-moves) too. New replays are covered by a daily backup: the bot saves one at the start of every day, and when it starts, if the Hall of Fame differs from the newest backup (`BackUpHallOfFameJob`; a failure is tried again after an hour). Backups are never deleted by the bot, and the updater leaves the folder alone.

**Restore.** `nlbe restorehof` puts back the newest backup that differs from the Hall of Fame as it is now, so a daily backup of after a mistake is skipped: titles, tank names and scores. Its preview lists the last 10 backups with their number, and `nlbe restorehof <number>` chooses another one. The preview also lists the scores that were added after the backup, because they disappear; `nlbe migratehof` can add them again from their results. It saves a backup of the current Hall of Fame first, so running it again undoes the restore. To put back a backup that is not among the last 10, move the newer files out of `hof-backups\` first.

### hofrules

`nlbe hofrules <text>` changes the text of the [post with the rules](#the-post-with-the-rules). The bot shows a preview of the post and waits for `ja` from the same user within 5 minutes; any other answer, or no answer, cancels it with `**Geannuleerd: er is niets aangepast.**`. Everything after the command is the text, with its line breaks, markdown and channel links.

| Situation | What the bot does |
|---|---|
| There is a post, and a text is given | Changes the text of the post. The tiers are not touched. |
| There is no post yet | Places it above the highest tier, after a [backup](#updatehof-and-restorehof). Discord can only add a message at the end, so the content of every tier moves one message down, from the lowest tier up, and the rules are written last. |
| No text, and there is a post | Shows the current text in a code block, to copy and change. |
| No text, and there is no post | Offers the default text. |
| The text has a code block (three backticks) or more than 4,088 characters | Refuses it and says why. |
| Another bot posted some of the tier messages | Changes nothing: run `nlbe migratehof` first. |

When placing the post fails halfway, no score is lost, but a tier can be in the channel twice. Run the same command again: the bot sees the double tier and finishes the move. `nlbe restorehof` can put the tiers back as they were instead.

The bot never touches a post of a person. An older opening post stays above the post of the bot until an admin deletes it by hand.

## Catching up on missed uploads

Discord does not keep events while the bot is offline, so a replay posted during downtime would be forgotten. On startup, and after a reconnect that starts a new session, `HandleGuildAvailable` runs `CatchUpUploads` as part of the [catch-up after downtime](user-management.md#catching-up-after-downtime).

```mermaid
flowchart TD
    start(["CatchUpUploads"]) --> since["Since: the last successful check<br/>(IBotState.LastMissedUploadsCheck),<br/>the first time since the bot joined the server"]
    since --> foreign{"Tier messages in the Hall of Fame<br/>posted by another bot?"}
    foreign -->|yes| warn["Warning in the log, nothing checked,<br/>the moment is not saved"]
    foreign -->|no| read["Read the MasteryReplays channel since then"]
    read --> pick["Uploads by members with a .wotbreplay<br/>or a WotInspector link<br/>and none of the reactions thumbs up, thumbs down or X<br/>(older than the start of this check)"]
    pick --> author{"Author still has<br/>the Nlbe or Nlbe2 role?"}
    author -->|no| skip["Skipped (Information log)"]
    author -->|yes| normal["Normal Hall of Fame check<br/>(result as a reply, reaction)"]
    normal --> save["Save the moment of this check"]
    skip --> save
```

- Only the `MasteryReplays` channel is checked, and only uploads that the bot never finished: those without 👍, 👎 or ❌. An upload with only ⏳ counts too (the bot was stopped while reading it), and so does an upload with 🔁 (the Hall of Fame could not be changed the first time). A second failure replaces the 🔁 by ❌, so a replay is retried only once.
- Uploads posted after the check started are handled as they come in, and an upload that is already being checked is not checked twice.
- The moment of the check is saved only when it completed. Otherwise the same period is checked again on the next start or reconnect.
- The check is skipped while `nlbe ignore events` is active.

### Catching up on missed replay results

`CatchUpReplayResults` does the same for the replays that do not go into the Hall of Fame, just before `CatchUpUploads`: all replays in the `ReplayResults` channel, and those in the `MasteryReplays` channel of members without the `Nlbe` or `Nlbe2` role. Each missed replay gets the normal result as a reply, and counts for the weekly event when it meets the conditions.

- A replay was missed when it has none of the reactions ✅, ❌, 👍, 👎 or 🔁. One with only ⏳ counts too (the bot was stopped while reading it).
- It reads the channels from the last check (`IBotState.LastMissedReplayResultsCheck`). The first time, it starts from the last check of the uploads; when there is none either, nothing older is read.
- Replays posted after the check started are handled as they come in, and a replay that is already being read is not read twice. Replays of members who left the server are skipped.
- The [limits for replays](#why-a-replay-is-refused) apply here too: a member who posted more than `MaxPerMemberPerMinute` replays while the bot was offline can get a refusal for the rest, with the request to post them again.

### Warning: tier messages posted by another bot

Discord only lets a bot edit its own messages. When the `HallOfFame` channel still holds tier messages that an earlier bot application posted, this bot cannot add replays to them. The bot then logs (and, as it is a warning, writes to the Windows Event Log):

```text
Missed replay uploads not checked: <n> Hall of Fame tier message(s) were posted by another bot. Run nlbe migratehof first.
```

What to do:

1. Check that `NLBEBot:BotUserId` is the user ID of the bot application in use (the bot logs an error on startup when it differs). The bot compares this ID with the author of each tier message.
2. Run `nlbe migratehof` and answer `ja` to the preview (needs the `Administrator` or `DiscordAdmin` role). It reposts the tier messages as this bot and then restores the missed uploads itself.
3. From then on, the check for missed uploads works by itself again.

Until then, a replay of a clan member in the `MasteryReplays` channel gets `**De Hall Of Fame kon niet aangepast worden!**` or `**Het bericht van de tier van de replay kon niet gevonden worden!**` (the bot logs an error that the channel contains tier messages posted by another bot). Those uploads get 🔁, so `nlbe migratehof` (which restores the missed uploads after reposting) and the next catch-up check them again, once. Only an upload that fails a second time keeps ❌; ask that member to post the replay again.

## Replacing the bot application

The steps to take when a new bot application replaces the old one are in the [Discord application setup guide](discord-application-setup-guide.md#replacing-the-bot-application): set `NLBEBot:BotUserId` and run `nlbe migratehof` once. The bot needs these permissions in the channels involved (see [Required Discord permissions](discord-application-setup-guide.md#6-required-discord-permissions)):

| Channel | Why |
|---|---|
| `MasteryReplays` | Read the uploads, reply with the result, react, and read the history for `nlbe migratehof` and the catch-up. |
| `ReplayResults` | Reply with the result and react. |
| `HallOfFame` | Edit its own tier messages, read the history, and delete the old messages in `nlbe migratehof`. |

## Settings

| Setting | Default | Effect |
|---|---|---|
| `NLBEBot:ClanIds` | `[ 865, 48814 ]` | The clans whose members' replays get into the Hall of Fame. |
| `NLBEBot:Replays:MaxSizeInBytes` | 5 MB | Larger attachments are refused. |
| `NLBEBot:Replays:MaxConcurrentReads` | 2 | Replays read at the same time. |
| `NLBEBot:Replays:MaxPerMemberPerMinute` | 5 | Replays one member can have read per minute. |
| `NLBEBot:Replays:DownloadTimeoutInSeconds`, `UploadTimeoutInSeconds` | 30, 60 | Timeouts of the download from Discord and the request to WotInspector (an upload, or getting a linked replay). |
| `NLBEBot:ChannelIds:MasteryReplays`, `ReplayResults`, `HallOfFame` | | The channels described above. |
| `NLBEBot:RoleIds:Nlbe`, `Nlbe2`, `Administrator`, `DiscordAdmin`, `Deputy` | | The roles that decide who is checked for the Hall of Fame and who may use the commands. |
