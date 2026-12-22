# Weekly event

This guide is for moderators and members who want to know how the weekly event works: what the event message looks like, how replays change the scores, when an event ends, and how the next tank is chosen. It describes the behavior as built today. For the overall structure, see [Architecture](architecture.md).

The weekly event is an optional feature. It is only active when `NLBEBot:Features:WeeklyEvent` is `true` and the weekly event channel (`NLBEBot:ChannelIds:WeeklyEvent`) is configured. When it is off, the replay scores, the winner announcement, the direct-message conversation and the `nlbe weekly` command are all unavailable.

## In short

Every week the server plays with one tank. Members post replays of that tank and compete for the best score in seven categories. The winner (most damage) chooses the tank of the next week by private message. If nobody chooses, or nobody took part, the bot picks a random tier VIII, IX or X tech tree tank.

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
| Starting an event by hand | `BotCommands.HandleWeekly` (`nlbe weekly`) |

## The event message

An event is one embed (gold) in the weekly event channel. The title is the name of the tank. The bot edits this message every time a best score is beaten; the running event is the last message in the channel. When someone posts another message there, the bot looks back through the last 20 messages for the latest embed it posted itself (and logs a warning), so a remark does not stop the event. Still, keep the channel for the event.

The description reads (the dates are formatted in Dutch, in the server's local time):

> Van maandag 8 december 14:00 tot maandag 15 december 14:00.
> Speel met deze tank, stuur je replays in en pak de topscores! De winnaar mag de tank van volgende week kiezen. 🏆

Below that, one field per category. A new event starts with no scores:

> Nog geen topscore. Pak jij hem? 💪

A field with a score shows the player (linking to the replay on WotInspector), the score and a unit:

| Category (field name) | Unit shown | Taken from the replay |
|---|---|---|
| Meeste damage: | `damage` | damage made |
| Meeste XP: | `XP` | base experience |
| Meeste credits: | `credits` | base credits |
| Meeste geblokkeerde damage: | `geblokkeerd` | damage blocked by armor |
| Meeste assist-damage: | `assist-damage` | assisted damage (spotting and tracking combined) |
| Meeste vernietigde tanks: | `vernietigd` | enemies destroyed |
| Meeste penetraties: | `penetraties` | penetrating shots |

For example: `[PlayerName](https://...) `2345` damage`. Only the best score per category is kept, together with the player's name and the replay link. The event has no other state: the scores are read back from the embed when the bot needs them. Older messages that use the English category names are still read.

The week starts and ends at the Wargaming weekly reset, Monday 12:00 UTC (13:00 in winter, 14:00 in summer, Dutch time). The start date is that reset, not the moment the message was posted: an event that is started on a Wednesday still runs from the Monday before.

## Replays and scores

Members post a `.wotbreplay` in the replay results channel (or in the mastery replays channel, where clan members' replays go through the Hall of Fame). The bot reads the replay and posts the result; see the replay handling in [Architecture](architecture.md). When the weekly event is enabled, the bot also checks the replay against the running event, and every time it counts, the event message is edited. A replay is scored once, in the same step that builds the result message (also when the Hall of Fame or the catch-up of missed uploads builds it). When the feature is off, no score is calculated at all (the check is in `WeeklyEventService.GetStringForWeeklyEvent`).

A replay counts for the event when all of these are true:

1. The tank in the replay is the tank of the event (name compared case-insensitively).
2. The room type is a normal battle, rating or tournament battle. Training rooms and special modes (Mad Games, Realistic, Uprising, Gravity Force, Skirmish, Burning, Boss Fight) don't count.
3. The battle started after the start of the event and before its end (one week later).
4. The event message could be read from the weekly event channel.

Anyone who is a member of the server (the "Leden" role) can take part, also members who are not in the NLBE or NLBE2 clan. This is intended: the bot does not check clan membership, and the name shown is the player name in the replay, not the Discord member. (The Hall of Fame is different: it only takes NLBE clan members.)

For each category, a score replaces the current best only when it is strictly higher. A replay that ties a score changes nothing. A replay can set several records at once. The result message then starts with a congratulation. For one category:

> 🎉 Gefeliciteerd, je hebt nu de beste score voor **meeste damage** in het wekelijkse event!

For several categories:

> 🎉 Gefeliciteerd, je hebt nu de beste score voor meerdere onderdelen van het wekelijkse event:
> • Meeste damage
> • Meeste XP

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
    feature -->|yes| bt{"Bot Test channel<br/>found?"}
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
    win -->|asked| done(["Bot Test: the event is over,<br/>the winner was asked;<br/>wait for the choice"])
```

The winner is the player with the most damage. When an event ends, the bot:

1. Looks for the winner on the server by comparing the player name in the replay with the WoTB name in each member's nickname (`[CLAN] PlayerName`), ignoring case and escaping. Bots are skipped.
2. Sends the winner a private message (see below).
3. Congratulates the winner in the General channel, whether or not the private message could be sent:

> 🏆 **PlayerName** heeft het wekelijkse event met de **<tank>** gewonnen met maar liefst `2345` damage. Gefeliciteerd! 🎉

When the private message was sent, this is added: `De winnaar mag nu de tank voor volgende week kiezen. Spannend!`

The Bot Test channel gets one report per finished event: an embed in the information colour (grey), like the other Bot Test reports. Players are named by their in-game name, never by their Discord username. When the winner was asked:

> **Wekelijks event afgelopen: <tank>**
> Winnaar: **PlayerName** (@member) met `2345` damage.
> Ik heb de winnaar gevraagd de tank voor volgende week te kiezen, uiterlijk dinsdag 22 december 08:00.

The mention in an embed does not notify the member. When nobody took part, or the winner could not be reached, the report has the same title, with the reason and the random tank (see [the random tank](#nobody-chooses-the-random-tank)).

If the winner is not on the server (or the General channel is missing), nothing is announced and the bot picks a tank itself. If the winner is found but the private message fails (typically because the member does not allow direct messages), the congratulation is posted without the last sentence and the bot picks a tank itself.

### Stale events

An event only ends at a reset when it started exactly one week before that reset. When the last event is older (for example, nobody started a new one for weeks), it is not announced again. The bot starts a new event with a random tank (reason: no running event), unless a winner is still being asked; then it waits for that choice. The same happens when the weekly event channel has no messages. A last message that is not an event embed (a moderator's remark, for instance) is skipped: the bot logs a warning and uses the latest event message of the bot among the last 20 messages. Only when none of them is an event, the error is logged and replays are not scored until an event message is posted.

### Catching up when the bot was offline

The job compares the last announcement with the last reset, so a bot that was off on Monday announces the winner as soon as it runs again, on the first heartbeat (the first heartbeat after a start is skipped). The announcement itself is only saved after it ran; when it fails with an error, it is retried on the next heartbeat. When the Bot Test channel is missing, it is not retried until the next reset.

The choice deadline is also kept in `botstate.json`, so a winner who was asked before a restart still gets the original deadline. If it passed while the bot was offline, the random tank is picked on the first heartbeat after the start.

## The winner chooses the next tank

### The deadline

The time the winner was asked is saved in UTC (`WeeklyEventWinner.LastEventDate`; a `botstate.json` from an older version holds local time without a kind, which is read as local time and converted). The winner gets the first 08:00 (server local time) that is at least 8 hours after they were asked (`WeeklyEventService.GetChoiceDeadline`). Asked on Monday at 14:00, the deadline is Tuesday 08:00. Asked at 01:00 (for example after the bot was offline), 08:00 the same day is only 7 hours away, so the deadline is the next day at 08:00. The private message names the deadline (day of the week and time).

### The private message

The bot sends the winner, greeting them by their in-game name (the name in the event, not the Discord username):

> Hoi PlayerName! 🎉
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
    participant G as General and Bot Test
    J->>W: Private message with the question and the deadline
    W->>B: "Tiger"
    Note over B: Not an exact tank name:<br/>search all tank names containing the text
    alt more than 20 matches
        B->>W: "Dat zijn te veel tanks! Kun je iets specifieker zijn?"
    else no matches
        B->>W: "Ik kan geen tank vinden met `Tiger`. Probeer een ander stukje van de naam!"
    else 1 to 20 matches
        B->>W: "Ik heb deze tanks gevonden. **Kopieer** de naam van de juiste tank en stuur hem naar me terug:"
        B->>W: code block with the matching names, one per line
    end
    W->>B: "Tiger I" (the exact name, any capitals)
    alt the tank was one of the last 4 events
        B->>W: "De **Tiger I** was de afgelopen weken al aan de beurt. Kies je een andere tank? 🙂"
    else
        B->>W: "Top keuze! 🎉 De **Tiger I** wordt de tank van het nieuwe wekelijkse event. Ik zet hem meteen klaar!"
        B->>C: New event message with the chosen tank
        B->>G: Announcement of the chosen tank, and a report in Bot Test
    end
```

Things to know:

- A tank name must match the whole name to be accepted; capital letters do not matter, and spaces around the name are ignored. Otherwise the bot searches for tanks containing the text.
- The list of tanks is the complete WoTB vehicle list. The bot only refuses a tank that was one of the last 4 weekly events (the same check as for the random pick, read from the event messages in the weekly event channel): `De **<tank>** was de afgelopen weken al aan de beurt. Kies je een andere tank? 🙂` The winner stays in the conversation and can choose again. Tier and premium status are not checked: the winner is free to choose.
- When the vehicle list cannot be loaded: `Oeps, ik kan de lijst met tanks nu niet ophalen. Probeer het over een paar minuten nog eens!`
- After a valid choice, the winner can no longer change it by private message; the winner is cleared so the conversation cannot start a second event.
- When the event message cannot be posted, the winner gets `Oeps, het is me niet gelukt om het event met de **<tank>** te plaatsen. Geen zorgen, een moderator zet het voor je klaar!`, the Bot Test channel gets a report in the warning colour (orange), ``Ik kon het wekelijkse event met de **<tank>**, gekozen door **<PlayerName>**, niet plaatsen. Start het met `nlbe weekly <tank>`.`` (the Discord username when the in-game name is unknown), and the error is logged (and alerted). The winner is cleared in that case too, so the deadline job does not start a random event on top of the one a moderator starts.
- After the event message is posted, the General channel gets the announcement and Bot Test an information report (`**<PlayerName>** heeft de **<tank>** gekozen. Het nieuwe wekelijkse event is gestart.`):

  > 🎯 **Nieuw wekelijks event: de <tank>!**
  > **PlayerName** heeft deze tank gekozen als winnaar van vorige week.
  > Speel deze week met de **<tank>**, stuur je replays in en pak de topscores. De winnaar mag de tank van volgende week kiezen. Veel succes! 💪

  The in-game name is kept with the winner in `botstate.json` (`WeeklyEventWinner.PlayerName`). Without it (a moderator chose after `nlbe weekly`, or the winner was asked by an older version) the second line is left out and the report says `De **<tank>** is per privébericht gekozen.`. A failed post in General is logged as an error; the event is started anyway.
- The event message is posted at once. The new event starts at the last weekly reset, so replays since that Monday already count.

### Nobody chooses: the random tank

When the deadline passes without a choice, or when there is nobody to ask, the bot picks a tank at random (`StartRandomWeeklyEvent`):

- tier VIII, IX or X, from the tech tree (premium tanks are excluded);
- not one of the tanks of the last 4 messages in the weekly event channel (the last 4 events).

The bot posts the new event message in the weekly event channel and announces it in the General channel:

> 🎲 **Nieuw wekelijks event: de <tank>!**
> <reason> Daarom heb ik zelf een tank gekozen.
> Speel deze week met de **<tank>**, stuur je replays in en pak de topscores. De winnaar mag de tank van volgende week kiezen. Veel succes! 💪

The Bot Test channel gets an information report: `<reason>` and `Nieuw wekelijks event gestart met een willekeurige tank: **<tank>**.`. Its title is `Wekelijks event afgelopen: <ended tank>` when an event just ended (no participants, winner not reachable), so that finished event gets one report; otherwise it is `Nieuw wekelijks event`. A report that cannot be posted is logged as a warning. When the reason is that the winner did not choose, the winner also gets a private message: `Hoi! Je hebt niet op tijd een tank gekozen, dus heb ik er zelf een uitgekozen: de **<tank>**. Geen zorgen, volgende keer beter! Veel plezier met het nieuwe event. 🎉`

| Reason | When | Text shown |
|---|---|---|
| Winner did not choose | The deadline passed | De winnaar heeft niet op tijd een tank gekozen. |
| No participants | Nobody scored in the event that ended | Vorige week heeft helaas niemand meegedaan aan het wekelijkse event. |
| Winner not reachable | Winner not on the server, or the private message failed | De winnaar van vorige week kon ik helaas niet bereiken. |
| No running event | No event message, or the last event is stale | Het wekelijkse event lag een tijdje stil, maar het is terug! |

A random pick is tried once. Whatever the outcome, the winner who was being asked is cleared, so a failure is reported and not retried on every heartbeat. When the vehicle list cannot be loaded, no tank is available, or the event message cannot be posted, the Bot Test channel gets this report in the warning colour (orange), after the reason, and the error is logged (and alerted, see Discord alerts in [CLAUDE.md](../CLAUDE.md)):

> Ik kon geen nieuw wekelijks event met een willekeurige tank starten. Start er een met `nlbe weekly <tank>`.

## Starting an event by hand: `nlbe weekly`

Moderators with the `Administrator` or `DiscordAdmin` role can use `nlbe weekly`. Others get the standard "not allowed" answer. In Discord, the command only exists when the weekly event feature is enabled.

| Command | What happens |
|---|---|
| `nlbe weekly Tiger I` | The tank is looked up in the WoTB vehicle list (case ignored; an unknown name gets an answer and nothing is started). A new event with that tank (all words after `weekly` are the name) is posted in the weekly event channel at once, and a winner who was still being asked is cleared, so the deadline job does not start a random event on top of it. |
| `nlbe weekly` | The bot asks the moderator by private message: `Hoi! Welke tank wordt het voor het volgende wekelijkse event? Stuur me de naam van de tank. 🚀` The moderator then chooses like a winner (same conversation, same deadline rules: the random tank if no valid name is sent in time). This is how a moderator takes over the choice. It is refused while another member is still choosing: the bot then names that member and the deadline. |

The command message gets the usual reactions (in progress, then done). Use it to start the first event, to start an event after a failed random pick, or to correct a tank.

Mind these points:

- A new event message becomes the running event immediately, and starts at the last reset. It does not remove an earlier message: the old event simply is no longer the latest event message.
- When the event message cannot be posted, the error is logged (and posted as an alert) and the moderator gets an answer saying so; the command message does not get the "done" reaction. A pending winner is then kept.
- `nlbe weekly` without a tank does not replace another member who is still choosing; wait for that choice or the deadline, or start the event with a tank name.

## What moderators see

| Where | What |
|---|---|
| Bot Test | One report per event as an embed: the event that ended with the winner (in-game name) who was asked, or with the reason and the random tank; the tank the winner chose; in the warning colour, that no random event could be started or the winner's choice could not be posted, with the `nlbe weekly <tank>` hint |
| General | The winner congratulation; the announcement of a random tank or of the tank the winner chose |
| Winner (private) | The question; the answers in the conversation; the notice of a random pick |
| Logs and alerts | Every step in `logs\`; errors (the event message cannot be read or posted, an error in the job) also appear as alerts in the alerts channel |

## Configuration

| Setting | Meaning |
|---|---|
| `NLBEBot:Features:WeeklyEvent` | Turns the whole feature on (default `false`) |
| `NLBEBot:ChannelIds:WeeklyEvent` | The channel with the event messages (the bot needs View, Send, Embed Links and Read Message History) |
| `NLBEBot:ChannelIds:General` | The winner, random tank and chosen tank announcements |
| `NLBEBot:ChannelIds:BotTest` | Messages for moderators |
| `NLBEBot:ChannelIds:ReplayResults` / `MasteryReplays` | Where replays are posted |

Winners can only get a private message when they allow direct messages from server members; see the [Discord application setup guide](discord-application-setup-guide.md).
