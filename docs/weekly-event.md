# Weekly event

This guide is for moderators and members who want to know how the weekly event works: what the event message looks like, how replays change the scores, when an event ends, and how the next tank is chosen. It describes the behavior as built today. For the overall structure, see [Architecture](architecture.md).

The weekly event is an optional feature. It is only active when `NLBEBot:Features:WeeklyEvent` is `true` and the weekly event channel (`NLBEBot:ChannelIds:WeeklyEvent`) is configured. When it is off, the replay scores, the winner announcement, the direct-message conversation and the `nlbe weekly` command are all unavailable.

## In short

Every week the server plays with one tank. Members post replays of that tank and compete for the most damage in one battle (a top 10), and for the honour in six other categories. The winner (number 1 of the top 10) chooses the tank of the next week by private message. If nobody chooses, or nobody took part, the bot picks a random tier VIII, IX or X tech tree tank.

```mermaid
flowchart TD
    start(["Monday 12:00 UTC<br/>weekly reset of Wargaming"]) --> ended["The job finds the event that ended"]
    ended --> any{"Did anyone<br/>take part?"}
    any -->|no| rnd["Random tank<br/>(reason: no participants)"]
    any -->|yes| announce["Congratulate the winner in General<br/>and ask them by private message"]
    announce --> dm{"Could the bot<br/>send the message?"}
    dm -->|"no (not on the server,<br/>direct messages closed)"| rnd2["Random tank<br/>(reason: winner not reachable)"]
    dm -->|yes| wait["Winner has time until<br/>the first 08:00 at least 8 hours later"]
    wait -->|"winner sends a valid tank name"| chosen["New event with the chosen tank"]
    wait -->|"deadline passes"| rnd3["Random tank<br/>(reason: winner did not choose)"]
    chosen --> running["The new event runs<br/>until the next reset"]
    rnd --> running
    rnd2 --> running
    rnd3 --> running
    running -->|"members post replays<br/>and set best scores"| running
    running --> start
```

| Part | Code |
|---|---|
| End of an event, announcement, random pick when nobody chooses | `AnnounceWeeklyWinnerJob.Execute` (on every Discord heartbeat) |
| Event message, replay scores, winner, random tank | `WeeklyEventService` |
| The winner's answers by private message | `MessageEventHandler.HandleDirectMessage` |
| Starting an event by hand | `WeeklyEventCommands.HandleWeekly` (`nlbe weekly`) |

## The tank card

Both messages of an event (the one in General and the one in the weekly event channel) start with the same tank card, so members see at once what they have to play (in General the name is part of the headline):

| Part | Content | Source |
|---|---|---|
| Title | The name of the tank, linking to its BlitzKit page (`https://blitzkit.app/tanks/<slug>`, e.g. `wz-120`) | `WotbVehicle.Name`; the slug comes from the BlitzKit tank definitions |
| Thumbnail | The picture of the tank (`<BlitzKitApi:BaseUri>/tanks/<tank ID>/icons/big.webp`) | BlitzKit, for every tank |
| Details line | `🇨🇳 China · Medium Tank · Tier IX · Tech tree` | `nation`, `type`, `tier` and `is_premium` of the tank, and the tank type of the BlitzKit tank definitions (which also tells collector tanks apart) |

Nation, class and type are not translated; they are shown in English, as in the game:

| Part | Values |
|---|---|
| Nation | China, USSR, Germany, USA, UK, France, Japan, European, Other |
| Class | Light Tank, Medium Tank, Heavy Tank, Tank Destroyer |
| Tier | A Roman numeral, `Tier I` to `Tier X` |
| Type | Tech tree, Premium or Collector |

The icon before the nation is the round nation icon of [BlitzKit](https://blitzkit.app/tanks/wz-120/) (`https://api.blitzkit.app/flags/circle/<nation>.webp`). Discord cannot show an image inside a line of text, so the icons are uploaded once as application emojis of the bot (a bot can use its own application emojis on every server) and their IDs are configured; see [Application emojis for the nations](#application-emojis-for-the-nations). A nation without a configured ID gets a flag emoji instead (🇨🇳 China, 🇷🇺 USSR, 🇩🇪 Germany, 🇺🇸 USA, 🇬🇧 UK, 🇫🇷 France, 🇯🇵 Japan, 🇪🇺 European; Other has no flag and shows only its name).

A tank that is not known (not in the [list of tanks](#tank-names)), without a picture or without a BlitzKit page never blocks an event: the card shows what is known and the bot logs a warning.

## The announcement in General

When a new event starts, the bot posts one message in the General channel: one embed (gold) with the headline, the tank card and a short text. The headline links to the BlitzKit page of the tank. The text depends on who chose the tank, and always says what wins and where to go. The channel names are clickable links (`<#id>`, from `ChannelIds:ReplayResults` and `ChannelIds:WeeklyEvent`); a link is left out when its channel is not configured.

> **🎲 Nieuw wekelijks event: de WZ-120!** (the title, with the picture of the tank on the right)
> 🇨🇳 China · Medium Tank · Tier IX · Tech tree
> De winnaar heeft niet op tijd een tank gekozen. Daarom heb ik zelf een tank gekozen.
> De speler met de meeste damage in één battle wint en mag de tank van volgende week kiezen.
> Stuur je replays in via #replay-results en volg de stand in #wekelijks-event. Veel succes! 💪

| Chosen by | Emoji | Line after the details line |
|---|---|---|
| The bot (random tank) | 🎲 | The reason from the table in [Nobody chooses](#nobody-chooses-the-random-tank), followed by `Daarom heb ik zelf een tank gekozen.` |
| The winner (by private message) | 🎉 | `**[NLBE] <PlayerName>** heeft deze tank gekozen als winnaar van vorige week.` (the in-game name and the clan tag, if any, kept with the winner in `botstate.json` as `WeeklyEventWinner.PlayerName` and `ClanTag`); `De winnaar van vorige week heeft deze tank gekozen.` when it is unknown (the winner was asked by an older version) |
| A moderator (`nlbe weekly <tank>`, or `nlbe weekly` and a choice by private message) | 🎉 | `Een moderator heeft deze tank gekozen.` |

## The event message

An event is one embed (gold) in the weekly event channel. The title is the name of the tank. The bot edits this message every time a replay changes the scores; the running event is the last message in the channel. When someone posts another message there, the bot looks back through the last 20 messages for the latest embed it posted itself (and logs a warning), so a remark does not stop the event. Still, keep the channel for the event.

The message has the tank card at the top (title, picture and details line), then the description (the dates are formatted in Dutch, in the server's local time) that says what wins:

> 🇨🇳 China · Medium Tank · Tier IX · Tech tree
> Van maandag 14 december 13:00 tot maandag 21 december 13:00.
> De speler met de meeste damage in één battle wint en mag de tank van volgende week kiezen. 🏆

Only the damage in one battle decides the winner. Below the description are the top 10 and the records:

> **🏆 Top 10 meeste damage**
> 1. [[NLBE] Player1](https://...) `3456` damage
> 2. [[NLBE2] Player2](https://...) `3120` damage
> 3. [Player3](https://...) `2988` damage
> 4. [Player4](https://...) `2765` damage
> 5. [Player5](https://...) `2540` damage
>
> **🏆 Top 10 (vervolg)**
> 6. [Player6](https://...) `2310` damage
> 7. [Player7](https://...) `2105` damage
>
> **🎖️ Records (voor de eer)**
> XP: [[NLBE2] Player2](https://...) `1520` · Credits: [[NLBE] Player1](https://...) `98000` · Geblokkeerd: [Player3](https://...) `2100` · Assist: [[NLBE2] Player2](https://...) `1800` · Vernietigd: [[NLBE] Player1](https://...) `5` · Penetraties: [Player4](https://...) `14`

- **Top 10:** one line per player, with the best replay of that player (the player name links to the replay on WotInspector). A player appears once, with their highest damage. A field value holds at most 1024 characters, so the top 10 is shown in two fields (places 1 to 5, and 6 to 10), and the links leave out the query WotInspector adds to them.
- **Records:** the best score of each other category (XP, credits, damage blocked by armor, assisted damage, enemies destroyed, penetrating shots), with the player and the replay. A category without a score is left out. If they ever do not fit in one field, the rest continues in a field without a heading. These records are for the honour; they do not decide the winner.
- **Clan tag:** a player in a clan has the clan tag in front of the name, as it was in the replay of that score; a player without a clan has no brackets. The tag is only shown: a score belongs to the player name, so a player who changes clans keeps one place in the top 10. Scores posted by a version without tags stay as they are until the player improves them. A version without tags (after a rollback) reads the tag as part of the name: it does not recognise a tagged winner (and picks a random tank), and lists a tagged player a second time after a better replay.
- **No replays yet:** a new event shows, instead of the top 10 and the records, one line in the description: `Nog geen replays ingestuurd. Wees de eerste! 💪`

The event has no other state: the top 10, the records and the card are read back from the embed when the bot needs them. The winner is the number 1 of the top 10. An event that is running in the format before the top 10 (one field per category, `Meeste damage:`, with only the best player per category; older ones in English) is still read, with its best damage score as the number 1. The first replay that counts edits the message into the current format.

The week starts and ends at the Wargaming weekly reset, Monday 12:00 UTC (13:00 in winter, 14:00 in summer, Dutch time). The start date is that reset, not the moment the message was posted: an event that is started on a Wednesday still runs from the Monday before.

## Replays and scores

Members post a `.wotbreplay`, or a [WotInspector link](replays-and-hall-of-fame.md#a-link-instead-of-a-file), in the replay results channel (or in the mastery replays channel, where clan members' replays go through the Hall of Fame). The bot reads the replay and posts the result; see the replay handling in [Architecture](architecture.md). When the weekly event is enabled, the bot also checks the replay against the running event, and every time it counts, the event message is edited. A replay is scored once, in the same step that builds the result message (also when the Hall of Fame or the catch-up of missed uploads builds it). When the feature is off, no score is calculated at all (the check is in `WeeklyEventService.GetStringForWeeklyEvent`).

A replay counts for the event when all of these are true:

1. The tank in the replay is the tank of the event (name compared case-insensitively).
2. The room type is a normal battle, rating or tournament battle. Training rooms and special modes (Mad Games, Realistic, Uprising, Gravity Force, Skirmish, Burning, Boss Fight) don't count.
3. The battle started after the start of the event and before its end (one week later).
4. The event message could be read from the weekly event channel.

Anyone who is a member of the server (the "Leden" role) can take part, also members who are not in the NLBE or NLBE2 clan. This is intended: the bot does not check clan membership, and the name shown is the player name in the replay, not the Discord member. (The Hall of Fame is different: it only takes NLBE clan members.)

For each category, a score replaces the current best only when it is strictly higher. A replay that ties a score changes nothing. A replay can set several records at once.

The top 10 for most damage works per player (the name in the replay, case ignored): a replay puts the player in the top 10 when its damage is higher than their own place in it, or, for a player who is not in it yet, higher than the number 10 (or when there are fewer than 10 players). The player then takes the place of their earlier score. A replay with the same damage as another player goes behind that player. A replay with no damage is never listed.

The replay card says what the replay did in the event. Only the damage decides the place in the top 10, and so the winner:

> 🎉 Gefeliciteerd, je staat nu op **plek 1** in de top 10 van het wekelijkse event!

From place 2, the line has no congratulation: `Je staat nu op **plek 3** in de top 10 van het wekelijkse event!`. The other best scores the replay beat are on a line of their own, because they are for the honour:

> 🎖️ Records (voor de eer): XP · Assist

A replay that did neither gets no line.

A replay of another tank, an old replay or a replay from an excluded mode is shown as usual, without a weekly event line. If the replay has no player details, only damage, XP and credits are checked. If the weekly event cannot be checked, the replay result is still shown; the problem is logged.

## End of an event and the winner

The job `AnnounceWeeklyWinnerJob` runs on every Discord heartbeat and decides itself whether it is time. It announces once per week: when the last announcement is older than the last weekly reset.

```mermaid
flowchart TD
    hb(["Heartbeat"]) --> due{"Announced since the<br/>last weekly reset?"}
    due -->|yes| choice{"Winner's choice time<br/>over?"}
    choice -->|no| stop(["Nothing to do"])
    choice -->|yes| rndLate["Random tank<br/>(winner did not choose)"]
    due -->|no| feature{"WeeklyEvent<br/>enabled?"}
    feature -->|no| skip(["Skipped"])
    feature -->|yes| bt{"Bot Notifications channel<br/>found?"}
    bt -->|no| warn(["Warning in the log;<br/>not retried this week"])
    bt -->|yes| read["Read the last message<br/>of the weekly event channel"]
    read --> exists{"Event found?"}
    exists -->|no| rndNone["Random tank<br/>(no running event)"]
    exists -->|yes| started{"Started at the<br/>last reset?"}
    started -->|yes| running(["Still running: nothing to do"])
    started -->|no| week{"Started exactly one<br/>week before the reset?"}
    week -->|no| stale["Stale event"]
    stale --> pending{"Is someone still<br/>choosing a tank?"}
    pending -->|yes| wait(["Wait for the choice"])
    pending -->|no| rndStale["Random tank<br/>(no running event)"]
    week -->|yes| part{"Anyone with a<br/>damage score?"}
    part -->|no| rndNoOne["Random tank<br/>(no participants)"]
    part -->|yes| win["Announce the winner,<br/>ask them to choose"]
    win -->|could not ask| rndNr["Random tank<br/>(winner not reachable)"]
    win -->|asked| done(["Bot Notifications: the event is over,<br/>the winner was asked;<br/>wait for the choice"])
```

The winner is the number 1 of the top 10: the player with the most damage in one battle. When an event ends, the bot:

1. Looks for the winner on the server by comparing the player name in the replay with the WoTB name in each member's nickname (`[CLAN] PlayerName`), ignoring case and escaping. Bots are skipped.
2. Sends the winner a private message (see below).
3. Congratulates the winner in the General channel, whether or not the private message could be sent:

> 🏆 **[NLBE] PlayerName** heeft het wekelijkse event met de **<tank>** gewonnen met maar liefst `2345` damage. Gefeliciteerd! 🎉

When the private message was sent, this is added: `De winnaar mag nu de tank voor volgende week kiezen. Spannend!`

The Bot Notifications channel gets one report per finished event: an embed in the information colour (grey), like the other Bot Notifications reports. Players are named by their in-game name with the clan tag of their nickname (none without a clan), never by their Discord username. When the winner was asked:

> **Wekelijks event afgelopen: <tank>**
> Winnaar: **[NLBE] PlayerName** (@member) met `2345` damage.
> Ik heb de winnaar gevraagd de tank voor volgende week te kiezen, uiterlijk dinsdag 22 december 08:00.

The mention in an embed does not notify the member. When nobody took part, or the winner could not be reached, the report has the same title, with the reason and the random tank (see [the random tank](#nobody-chooses-the-random-tank)).

If the winner is not on the server (or the General channel is missing), nothing is announced and the bot picks a tank itself. If the winner is found but the private message fails (typically because the member does not allow direct messages), the congratulation is posted without the last sentence and the bot picks a tank itself.

### Stale events

An event only ends at a reset when it started exactly one week before that reset. When the last event is older (for example, nobody started a new one for weeks), it is not announced again. The bot starts a new event with a random tank (reason: no running event), unless a winner is still being asked; then it waits for that choice. The same happens when the weekly event channel has no messages. A last message that is not an event embed (a moderator's remark, for instance) is skipped: the bot logs a warning and uses the latest event message of the bot among the last 20 messages. Only when none of them is an event, the error is logged and replays are not scored until an event message is posted.

### Catching up when the bot was offline

The job compares the last announcement with the last reset, so a bot that was off on Monday announces the winner as soon as it runs again, on the first heartbeat (the first heartbeat after a start is skipped). The announcement itself is only saved after it ran; when it fails with an error, it is retried on the next heartbeat. When the Bot Notifications channel is missing, it is not retried until the next reset.

The choice deadline is also kept in `botstate.json`, so a winner who was asked before a restart still gets the original deadline. If it passed while the bot was offline, the random tank is picked on the first heartbeat after the start, unless the winner chose a tank meanwhile.

Replays and private messages that arrived while the bot was offline are handled by the [catch-up after downtime](user-management.md#catching-up-after-downtime):

- **The tank choice:** the bot answers every message of the winner, so the messages after its own last message were missed. They are handled in order, as if they just came in, until a tank is chosen. This also works when the deadline passed while the bot was offline.
- **Replays:** missed replays get their result and count for the event; see [Catching up on missed replay results](replays-and-hall-of-fame.md#catching-up-on-missed-replay-results).

The job waits while the catch-up is running, so a missed replay or choice counts before the winner is announced or a random tank is picked.

## The winner chooses the next tank

### The deadline

The time the winner was asked is saved in UTC (`WeeklyEventWinner.LastEventDate`; a `botstate.json` from an older version holds local time without a kind, which is read as local time and converted). The winner gets the first 08:00 (server local time) that is at least 8 hours after they were asked (`WeeklyEventService.GetChoiceDeadline`). Asked on Monday at 14:00, the deadline is Tuesday 08:00. Asked at 01:00 (for example after the bot was offline), 08:00 the same day is only 7 hours away, so the deadline is the next day at 08:00. The private message names the deadline (day of the week and time).

### The private message

The bot sends the winner, greeting them by their in-game name (the name in the event with the clan tag of their nickname, not the Discord username):

> Hoi [NLBE] PlayerName! 🎉
>
> Gefeliciteerd, je hebt het wekelijkse event met de **<tank>** gewonnen met maar liefst **2345** damage!
> Als winnaar mag jij de tank voor het volgende wekelijkse event kiezen. Stuur me gewoon de naam van de tank. Kan ik hem niet vinden, dan help ik je op weg.
> Kies wel een tank die de afgelopen weken nog niet aan de beurt was.
>
> Je hebt tot dinsdag 08:00 de tijd; daarna kies ik zelf een willekeurige tier VIII-, IX- of X-tank. Succes met kiezen!

Only the winner who was asked is answered; messages from others, and messages sent before the question, are ignored. Bots are ignored too, including the bot's own replies. The conversation works like this:

```mermaid
sequenceDiagram
    participant J as Job
    participant W as Winner
    participant B as Bot
    participant C as Weekly event channel
    participant G as General and Bot Notifications
    J->>W: Private message with the question and the deadline
    W->>B: "Tiger"
    Note over B: Not the name of one tank:<br/>search all tank names containing the text
    alt more than 20 matches
        B->>W: "Dat zijn te veel tanks! Kun je iets specifieker zijn?"
    else no matches
        B->>W: "Ik kan geen tank vinden met `Tiger`. Probeer een ander stukje van de naam!"
    else 1 to 20 matches
        B->>W: "Ik heb deze tanks gevonden. **Kopieer** de naam van de juiste tank en stuur hem naar me terug:"
        B->>W: code block with the matching names, one per line
    end
    W->>B: "Tiger I" (its name, or another name for it)
    alt the tank was one of the last 4 events
        B->>W: "De **Tiger I** was de afgelopen weken al aan de beurt. Kies je een andere tank? 🙂"
    else
        B->>W: "Top keuze! 🎉 De **Tiger I** wordt de tank van het nieuwe wekelijkse event. Ik zet hem meteen klaar!"
        B->>C: New event message with the chosen tank
        B->>G: Announcement of the chosen tank, and a report in Bot Notifications
    end
```

Things to know:

- The whole name of the tank, or another name for it, must be given to be accepted (see [Tank names](#tank-names)). Otherwise the bot searches for tanks containing the text in one of their names. A name of more than one tank, such as `Chi-Ha`, gives a list too.
- The bot only refuses a tank that was one of the last 4 weekly events (the same check as for the random pick, read from the event messages in the weekly event channel): `De **<tank>** was de afgelopen weken al aan de beurt. Kies je een andere tank? 🙂` The winner stays in the conversation and can choose again. Tier and premium status are not checked: the winner is free to choose. The random pick does skip premium and collector tanks.
- When the vehicle list cannot be loaded: `Oeps, ik kan de lijst met tanks nu niet ophalen. Probeer het over een paar minuten nog eens!`
- After a valid choice, the winner can no longer change it by private message; the winner is cleared so the conversation cannot start a second event.
- When the event message cannot be posted, the winner gets `Oeps, het is me niet gelukt om het event met de **<tank>** te plaatsen. Geen zorgen, een moderator zet het voor je klaar!`, the Bot Notifications channel gets a report in the warning colour (orange), ``Ik kon het wekelijkse event met de **<tank>**, gekozen door **[NLBE] <PlayerName>**, niet plaatsen. Start het met `nlbe weekly <tank>`.`` (the name from their server nickname when the in-game name was not saved), and the error is logged (and alerted). The winner is cleared in that case too, so the deadline job does not start a random event on top of the one a moderator starts.
- The event message is posted at once and the new event is announced in General (see [The announcement in General](#the-announcement-in-general)). A choice of the winner also gets an information report in Bot Notifications: `**[NLBE] <PlayerName>** heeft de **<tank>** gekozen. Het nieuwe wekelijkse event is gestart.` (`De winnaar` when the in-game name is unknown); a moderator's choice gets none. A failed post in General is logged as an error; the event is started anyway. The new event starts at the last weekly reset, so replays since that Monday already count.

### Tank names

The list of tanks is the Wargaming tank list, completed with the tanks that only [BlitzKit](https://blitzkit.app) knows, such as the IS-7 and the Lion. Test tanks and tanks removed from the game are not added. A tank has the name the game shows, which is its short name on BlitzKit; Wargaming's API often has a longer one. Two tanks with the same short name keep Wargaming's names.

The winner and `nlbe weekly <tank>` can use any of these names; the event always gets the name in the list:

| Given | Tank | Why |
|---|---|---|
| `Obj. 140` | Obj. 140 | Its name in the game |
| `Object 140` | Obj. 140 | The name in Wargaming's API |
| `Object 777 Version II` | Obj. 777 II | The full name on BlitzKit |
| `obj 140`, `is7` | Obj. 140, IS-7 | Capitals, accents, spaces and punctuation do not matter, unless they tell tanks apart (`T-34` and `T34`) |
| `Chi-Ha` | (none) | Two tanks have this name; the bot lists both |

The bot checks every hour whether its copy of BlitzKit's list is a day old, and then downloads a new one in the background. The last copy is kept in `blitzkit-tanks.pb` next to the bot, so the list is also complete after a restart while BlitzKit is down. Only when there has never been a copy does the bot work with the Wargaming list alone (and logs a warning).

Older messages of the bot have Wargaming's names. The bot recognises those too: replays count for an event with the old name, and the tank of a recent event is not picked again under its new name.

### Nobody chooses: the random tank

When the deadline passes without a choice, or when there is nobody to ask, the bot picks a tank at random (`StartRandomWeeklyEvent`):

- tier VIII, IX or X, from the tech tree (premium tanks are excluded);
- not one of the tanks of the last 4 messages in the weekly event channel (the last 4 events).

The bot posts the new event message in the weekly event channel and announces it in the General channel, with the tank card (see [The announcement in General](#the-announcement-in-general)):

> **🎲 Nieuw wekelijks event: de <tank>!**
> <details line>
> <reason> Daarom heb ik zelf een tank gekozen.
> De speler met de meeste damage in één battle wint en mag de tank van volgende week kiezen.
> Stuur je replays in via #replay-results en volg de stand in #wekelijks-event. Veel succes! 💪

The Bot Notifications channel gets an information report: `<reason>` and `Nieuw wekelijks event gestart met een willekeurige tank: **<tank>**.`. Its title is `Wekelijks event afgelopen: <ended tank>` when an event just ended (no participants, winner not reachable), so that finished event gets one report; otherwise it is `Nieuw wekelijks event`. A report that cannot be posted is logged as a warning. When the reason is that the winner did not choose, the winner also gets a private message, with their in-game name: `Hoi [NLBE] PlayerName! Je hebt niet op tijd een tank gekozen, dus heb ik er zelf een uitgekozen: de **<tank>**. Geen zorgen, volgende keer beter! Veel plezier met het nieuwe event. 🎉`

| Reason | When | Text shown |
|---|---|---|
| Winner did not choose | The deadline passed | De winnaar heeft niet op tijd een tank gekozen. |
| No participants | Nobody scored in the event that ended | Vorige week heeft helaas niemand meegedaan aan het wekelijkse event. |
| Winner not reachable | Winner not on the server, or the private message failed | De winnaar van vorige week kon ik helaas niet bereiken. |
| No running event | No event message, or the last event is stale | Het wekelijkse event lag een tijdje stil, maar het is terug! |

A random pick is tried once. Whatever the outcome, the winner who was being asked is cleared, so a failure is reported and not retried on every heartbeat. When the vehicle list cannot be loaded, no tank is available, or the event message cannot be posted, the Bot Notifications channel gets this report in the warning colour (orange), after the reason, and the error is logged (and alerted, see Discord alerts in [CLAUDE.md](../CLAUDE.md)):

> Ik kon geen nieuw wekelijks event met een willekeurige tank starten. Start er een met `nlbe weekly <tank>`.

## Starting an event by hand: `nlbe weekly`

Moderators with the `Administrator` or `DiscordAdmin` role can use `nlbe weekly`. Others get the standard "not allowed" answer. In Discord, the command only exists when the weekly event feature is enabled.

| Command | What happens |
|---|---|
| `nlbe weekly Tiger I` | The tank is looked up in the WoTB vehicle list (case ignored; an unknown name gets an answer and nothing is started). A new event with that tank (all words after `weekly` are the name) is posted in the weekly event channel at once, and a winner who was still being asked is cleared, so the deadline job does not start a random event on top of it. |
| `nlbe weekly` | The bot asks the moderator by private message, with their in-game name: `Hoi [NLBE] PlayerName! Welke tank wordt het voor het volgende wekelijkse event? Stuur me de naam van de tank. 🚀` The moderator then chooses like a winner (same conversation, same deadline rules: the random tank if no valid name is sent in time). This is how a moderator takes over the choice. It is refused while another member is still choosing: the bot then names that member (in-game name) and the deadline. |

The command message gets the usual reactions (in progress, then done). Use it to start the first event, to start an event after a failed random pick, or to correct a tank.

Mind these points:

- The new event is announced in General like any other (`Een moderator heeft deze tank gekozen.`). A new event message becomes the running event immediately, and starts at the last reset. It does not remove an earlier message: the old event simply is no longer the latest event message.
- When the event message cannot be posted, the error is logged (and posted as an alert) and the moderator gets an answer saying so; the command message does not get the "done" reaction. A pending winner is then kept.
- `nlbe weekly` without a tank does not replace another member who is still choosing; wait for that choice or the deadline, or start the event with a tank name.

## What moderators see

| Where | What |
|---|---|
| Bot Notifications | One report per event as an embed: the event that ended with the winner (in-game name) who was asked, or with the reason and the random tank; the tank the winner chose; in the warning colour, that no random event could be started or the winner's choice could not be posted, with the `nlbe weekly <tank>` hint |
| General | The winner congratulation; the announcement of every new event, with the tank card |
| Winner (private) | The question; the answers in the conversation; the notice of a random pick |
| Logs and alerts | Every step in `logs\`; errors (the event message cannot be read or posted, an error in the job) also appear as alerts in the alerts channel |

## Configuration

| Setting | Meaning |
|---|---|
| `NLBEBot:Features:WeeklyEvent` | Turns the whole feature on (default `false`) |
| `NLBEBot:ChannelIds:WeeklyEvent` | The channel with the event messages (the bot needs View, Send, Embed Links and Read Message History) |
| `NLBEBot:ChannelIds:General` | The winner congratulation and the announcement of every new event |
| `NLBEBot:ChannelIds:BotNotifications` | Messages for moderators |
| `NLBEBot:ChannelIds:ReplayResults` / `MasteryReplays` | Where replays are posted; `ReplayResults` is also linked in the announcement in General |
| `NLBEBot:WeeklyEvent:NationEmojis` | The IDs of the application emojis of the nations, by nation (optional, see below); without an ID a nation shows a flag emoji |
| `NLBEBot:BlitzKitApi:BaseUri` | Where the tank pictures are loaded from (`<BaseUri>/tanks/<tank ID>/icons/big.webp`) |
| `NLBEBot:BlitzKitApi:TankPageBaseUri` | The address of the BlitzKit tank pages the title of the tank card links to (default `https://blitzkit.app/tanks`) |

Winners can only get a private message when they allow direct messages from server members; see the [Discord application setup guide](discord-application-setup-guide.md).

### Application emojis for the nations

The nation icon in the details line of the tank card is an application emoji. Uploading them is a one-time job for the owner of the bot:

1. Open the [Discord Developer Portal](https://discord.com/developers/applications), the application of the bot, and the page **Emojis**.
2. Upload one image per nation, with exactly these names. BlitzKit's round nation icons (`https://api.blitzkit.app/flags/circle/<nation>.webp`, for example `.../china.webp`) can be used; convert them to PNG first when the portal does not accept WebP. Use one consistent set for all nine nations.

| Nation | Name of the emoji |
|---|---|
| China | `nation_china` |
| USSR | `nation_ussr` |
| Germany | `nation_germany` |
| USA | `nation_usa` |
| UK | `nation_uk` |
| France | `nation_france` |
| Japan | `nation_japan` |
| European | `nation_european` |
| Other | `nation_other` |

3. Copy the ID of each emoji (the portal shows it in the list of emojis) and put it, by nation, in `NLBEBot:WeeklyEvent:NationEmojis` of the environment's settings file in the repository: `NLBE-Bot/appsettings.Production.json` for the production bot, `NLBE-Bot/appsettings.Development.json` for the development bot (each bot is its own application, with its own emojis and IDs). The IDs are not secret, like the channel and role IDs next to them. Don't edit the file on the server: it is part of the release package, so the updater replaces it with the version in the repository at the next update.

```json
"WeeklyEvent": {
	"NationEmojis": {
		"china": 123456789012345678,
		"ussr": 123456789012345679
	}
}
```

The bot writes the emoji as `<:nation_china:123456789012345678>`; the name is only for readability, Discord uses the ID. A nation without an ID (or with ID `0`) shows its flag emoji, so the icons can be added one at a time. The settings reload while the bot runs.
