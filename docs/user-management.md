# User management

This document describes how NLBE-Bot manages server members: registration when someone joins, accepting the rules, keeping nicknames in line with the WoTB player name, leaving the server, and the daily nickname check. It describes the behavior as built today. For the overall structure, see [Architecture](architecture.md).

Every nickname follows the format `[CLAN] PlayerName`, where `CLAN` is the player's WoTB clan tag (empty, `[]`, when they are not in a clan). This lets members see who is who in the game.

| Flow | Trigger | Code |
|---|---|---|
| [Join and registration](#join-and-registration) | Discord `GuildMemberAdded` | `GuildMemberEventHandler.HandleMemberAdded` |
| [Rules acceptance](#rules-acceptance) | Reaction in the rules channel | `MessageEventHandler.HandleMessageReactionAdded` |
| [Member updated](#member-updated) | Discord `GuildMemberUpdated` | `GuildMemberEventHandler.HandleMemberUpdated` |
| [Leave](#leave) | Discord `GuildMemberRemoved` | `GuildMemberEventHandler.HandleMemberRemoved` |
| [Daily nickname check](#daily-nickname-check) | Discord heartbeat, once a day | `VerifyServerNicknamesJob.Execute` |

All of these are dropped when `IBotState.IgnoreEvents` is set (`nlbe ignore events`) or when the event comes from a server other than `NLBEBot:ServerId`. The daily check is the exception: jobs run on every heartbeat, regardless of `IgnoreEvents`.

## Member lifecycle

Roles mark where a member is in the process.

```mermaid
stateDiagram-v2
    [*] --> Noob: joins the server<br/>(Noob role, welcome message)
    Noob --> Noob: player name not found /<br/>invalid choice (max 5 attempts)
    Noob --> Kicked: no answer within<br/>NewPlayerWaitTimeInDays
    Noob --> WaitingForModerator: 5 attempts failed<br/>or empty answer
    WaitingForModerator --> [*]: a moderator helps manually
    Noob --> MustReadRules: account found,<br/>nickname set to [TAG] Name
    MustReadRules --> Member: reacts with :ok:<br/>in the rules channel
    Member --> Member: nickname corrected<br/>(member update, daily check)
    Kicked --> [*]
    Noob --> Left: leaves
    MustReadRules --> Left: leaves
    Member --> Left: leaves
    Left --> [*]: embed in the old-members channel
```

| Role | Meaning |
|---|---|
| `Noob` | Joined and still registering. Only sees the welcome channel. |
| `MustReadRules` | Registered and must still accept the rules. |
| `Members` | Full member. Checked by the daily nickname check. |
| `Nlbe` / `Nlbe2` | Clan roles for the NLBE clans. A deputy gives them by hand. |

## Join and registration

When a member joins, the bot asks for their WoTB player name in the welcome channel, finds the matching account, sets the nickname, and moves the member on to the rules.

```mermaid
flowchart TD
    start(["GuildMemberAdded"]) --> guard{"Welcome and rules channels,<br/>Noob and MustReadRules roles<br/>and the user found?"}
    guard -->|no| stopCfg["Stop (Warning: missing configuration)"]
    guard -->|yes| noob["Give the Noob role<br/>Welcome message in the welcome channel"]
    noob --> ask["Ask: 'Wat is je WoTB-spelersnaam?'<br/>(waits NewPlayerWaitTimeInDays)"]

    ask -->|no answer in time| noAnswer["'No response' message"]
    noAnswer --> kick{"Kick the member"}
    kick -->|success| clean1["Clean the welcome channel"]
    kick -->|fails| ban["Ban, then unban<br/>(guild, then user as a fallback)"]
    ban --> clean1
    clean1 --> endKicked(["Removed from the server"])

    ask -->|empty answer| endEmpty(["Stop; the member keeps Noob"])
    ask -->|player name| search["AccountsRepository.SearchByNameAsync<br/>(StartsWith)"]
    search -->|0 accounts| retry{"Attempt < 5?"}
    retry -->|yes| ask
    retry -->|no| giveUp["Message: a moderator will help<br/>(Warning log)"]
    giveUp --> endMod(["Member keeps Noob"])

    search -->|1 account| selected["Selected account"]
    search -->|several accounts| list["Show a numbered list<br/>name + clan tag"]
    list --> choose{"Valid number<br/>(max 5 attempts)?"}
    choose -->|yes| selected
    choose -->|no| giveUp

    selected --> clan["ClansRepository.GetAccountClanInfoAsync"]
    clan --> own{"Clan in<br/>NLBEBot:ClanIds?"}
    own -->|yes| dmDeputy["Private message: ask a deputy<br/>for the clan role<br/>(tag stays empty)"]
    own -->|no, other clan| tag["Use the clan tag"]
    own -->|no clan| noTag["Empty tag"]
    dmDeputy & tag & noTag --> nick["UserService.ChangeMemberNickname<br/>'[TAG] PlayerName'"]
    nick --> dmRules["Private message: read the rules"]
    dmRules --> swap["Remove Noob, give MustReadRules"]
    swap --> clean2["Clean the welcome channel"]
    clean2 --> endOk(["Waiting for rules acceptance"])
```

The same flow as a sequence, for the case where everything goes well:

```mermaid
sequenceDiagram
    autonumber
    actor M as New member
    participant D as Discord
    participant H as GuildMemberEventHandler
    participant MS as MessageService
    participant WG as Accounts/ClansRepository
    participant US as UserService
    participant CS as ChannelService

    D->>H: GuildMemberAdded
    H->>D: Give the Noob role
    H->>D: Welcome message (welcome channel)
    H->>MS: AskQuestion("Wat is je WoTB-spelersnaam?")
    M->>D: Player name
    MS-->>H: Player name
    H->>WG: SearchByNameAsync(StartsWith, name)
    WG-->>H: Matching accounts
    opt more than one account
        H->>WG: GetByIdAsync + GetAccountClanInfoAsync (per account)
        H->>MS: WaitForReply(numbered list)
        M->>D: Number
        MS-->>H: Choice
    end
    H->>WG: GetAccountClanInfoAsync(accountId)
    H->>US: ChangeMemberNickname("[TAG] Name")
    H->>M: Private message: read the rules
    H->>D: Remove Noob, give MustReadRules
    H->>CS: CleanChannelAsync(welcome, member)
```

Notes:

- The bot can't verify that the member owns the account they name. Anyone can give any player name. That is why it never gives a clan role itself. Members of the NLBE clans are asked to request the role from a deputy.
- A member who stops after 5 attempts keeps the `Noob` role until a moderator helps them.

## Rules acceptance

The rules message in the rules channel works as a button. Only the `:ok:` reaction counts. The bot removes every other reaction, and removes the `:ok:` reaction too after handling it, so the message stays clean.

```mermaid
flowchart TD
    start(["MessageReactionAdded"]) --> bot{"Reaction from a bot?"}
    bot -->|yes| ignore(["Ignore"])
    bot -->|no| tour{"Tournament sign-up channel?"}
    tour -->|yes| tourFlow(["Tournament sign-up flow<br/>(only when Features:Tournaments is on)"])
    tour -->|no| guard{"Rules and general channels<br/>and the Members role found?"}
    guard -->|no| stopCfg(["Stop (Warning)"])
    guard -->|yes| inRules{"In the rules channel?"}
    inRules -->|no| other(["Not a rules reaction"])
    inRules -->|yes| ok{"Emoji is :ok:?"}
    ok -->|no| removeOther(["Remove these reactions"])
    ok -->|yes| each["For every user who reacted with :ok:"]
    each --> removeOk["Remove their reaction"]
    removeOk --> member{"Still a member?"}
    member -->|no| warn(["Warning: no longer a member"])
    member -->|yes| revoke["Remove MustReadRules (if they have it)"]
    revoke --> hasRoles{"Had MustReadRules,<br/>or has roles?"}
    hasRoles -->|no| noMember(["Not given the Members role"])
    hasRoles -->|yes| normalize["Normalize the nickname:<br/>• several ']' → '[] lastPart'<br/>• [NLBE] / [NLBE2] → '[] Name'<br/>• other tag → unchanged<br/>• no tag → '[] Username'"]
    normalize --> grant["Give the Members role"]
    grant --> welcome(["Welcome in the general channel"])
```

The tournament sign-up channel is checked first and on its own. A missing tournament channel never blocks accepting the rules.

## Member updated

When a member's roles or nickname change, the bot makes the clan tag in the nickname match the member's clan role (`Nlbe` or `Nlbe2`).

```mermaid
flowchart TD
    start(["GuildMemberUpdated"]) --> skip{"Has Noob, no roles,<br/>no roles after the update,<br/>or no nickname?"}
    skip -->|yes| done1(["Skip (Debug)"])
    skip -->|no| update["UserService.UpdateName(member, DisplayName)"]
    update --> rules["• Tag in front, clan role present → tag = clan role name<br/>• Missing '[' or space after the tag → fixed<br/>• [NLBE]/[NLBE2] without that clan role → '[]'"]
    rules --> diff{"Name changed?"}
    diff -->|no| done2(["Nothing to do"])
    diff -->|yes| change(["UserService.ChangeMemberNickname<br/>(Information log)"])
```

## Leave

```mermaid
flowchart TD
    start(["GuildMemberRemoved"]) --> guard{"Old-members and welcome<br/>channels found?"}
    guard -->|no| stopCfg(["Stop (Warning)"])
    guard -->|yes| roles["Build a list of the member's roles"]
    roles --> noob{"Had the Noob role?<br/>(left during registration)"}
    noob -->|yes| clean["Clean the member's messages<br/>from the welcome channel"]
    noob -->|no| embed
    clean --> embed["Embed in the old-members channel:<br/>'&lt;user&gt; heeft de server verlaten'<br/>Bijnaam, Gebruiker, GebruikersID, Rollen"]
    embed --> done(["Done (Information log)"])
```

## Daily nickname check

Once a day, the bot checks that every member's nickname still matches an existing WoTB player and their current clan tag. Players change clans and names, so nicknames go out of date.

The job starts on Discord heartbeats (about every 40 seconds). `BotEventHandler` skips the first heartbeat after startup, loads the guild and runs each job in its own logging scope. The job decides for itself whether it is time to run: once per calendar day, compared with `IBotState.LasTimeServerNicknamesWereVerified`.

```mermaid
sequenceDiagram
    autonumber
    participant D as Discord
    participant B as BotEventHandler
    participant J as VerifyServerNicknamesJob
    participant S as IBotState
    participant WG as Accounts/ClansRepository
    participant US as UserService
    participant MS as MessageService

    D->>B: Heartbeated
    alt first heartbeat
        B->>B: Skip
    else
        B->>D: GetGuildAsync(ServerId)
        B->>J: RunJobAsync → Execute(guild, now)
        J->>S: LasTimeServerNicknamesWereVerified
        alt already ran today
            J-->>B: Return
        else
            J->>S: Set to now (prevents parallel runs)
            J->>D: GetAllMembersAsync
            loop each non-bot member with the Members role
                J->>US: GetWotbPlayerNameFromDisplayName
                J->>WG: SearchByNameAsync(Exact, name, 1)
                opt account found
                    J->>WG: GetAccountClanInfoAsync
                end
            end
            J->>US: ChangeMemberNickname (tag mismatches)
            J->>MS: Private messages + report in the BotTest channel
            Note over J,S: On an exception the timestamp is restored,<br/>so the next heartbeat tries again
        end
    end
```

```mermaid
flowchart TD
    start(["Execute(guild, now)"]) --> today{"Already ran<br/>today?"}
    today -->|yes| done0(["Return"])
    today -->|no| mark["LasTimeServerNicknamesWereVerified = now"]
    mark --> guard{"BotTest channel and<br/>Members role found?"}
    guard -->|no| done1(["Return (Warning)"])
    guard -->|yes| loop["For every member"]
    loop --> eligible{"Not a bot and<br/>has the Members role?"}
    eligible -->|no| loop
    eligible -->|yes| parse["Player name from the nickname<br/>'[TAG] Name' → 'Name'"]
    parse --> exact["SearchByNameAsync(Exact)"]
    exact -->|not found| notFound["List: no matching player"]
    exact -->|found| clanInfo["Clan info → expected<br/>'[TAG] Nickname'"]
    clanInfo --> same{"Nickname =<br/>expected?"}
    same -->|yes| loop
    same -->|no| mismatch["List: expected nickname"]
    notFound & mismatch --> loop

    loop -->|all checked| any{"Any issues?"}
    any -->|no| okMsg(["BotTest: 'geen wijzigingen<br/>waren nodig'"])
    any -->|yes| fix["For each mismatch:<br/>ChangeMemberNickname"]
    fix -->|changed| reportC["BotTest: nickname changed<br/>from … to …"]
    fix -->|"failed (logged)"| countF["Count as failed"]
    fix -->|"UnauthorizedAccessException<br/>(role above the bot, owner)"| dm1["Private message:<br/>please change your nickname"]
    reportC & countF & dm1 --> nf["For each not-found member:<br/>private message"]
    nf --> reportN["BotTest: no matching WoTB player;<br/>private message sent / could not be sent"]
    reportN --> summary(["Information log: changed, failed,<br/>not allowed, not found, messages sent"])

    mark -.->|exception| restore(["Restore the previous timestamp<br/>Error log → retry on the next heartbeat"])
```

## Configuration

| Setting | Used by |
|---|---|
| `NLBEBot:ChannelIds:Welcome` | Join (questions, welcome), leave (cleanup) |
| `NLBEBot:ChannelIds:Rules` | Join (mention), rules acceptance |
| `NLBEBot:ChannelIds:General` | Rules acceptance (welcome message) |
| `NLBEBot:ChannelIds:OldMembers` | Leave (embed) |
| `NLBEBot:ChannelIds:BotTest` | Daily nickname check (report) |
| `NLBEBot:RoleIds:Noob` | Join, member updated (skip), leave (cleanup) |
| `NLBEBot:RoleIds:MustReadRules` | Join, rules acceptance |
| `NLBEBot:RoleIds:Members` | Rules acceptance, daily nickname check |
| `NLBEBot:RoleIds:Nlbe`, `Nlbe2` | Member updated (clan tag from the clan role) |
| `NLBEBot:ClanIds` | Join (own clans: ask a deputy for the role) |
| `NLBEBot:NewPlayerWaitTimeInDays` (default `1`) | Join (time to answer before the kick) |

`GuildMemberEventHandler.MaxRegistrationAttempts` (5) is a constant, not a setting.

## Observations

These are things noticed while documenting the current behavior. They have not been changed.

- `HandleMemberUpdated` has open TODOs about why it checks `rolesAfter` and `nicknameAfter`, and what `UserService.UpdateName` exactly does.
- During registration, members of the NLBE clans get an empty tag (`[] Name`) until a deputy gives the clan role. The member-updated flow then corrects the tag from the role.
- When a nickname has no tag, rules acceptance sets it to `[] Username`, using the Discord username rather than the WoTB player name. Normally registration has already set a tag. When it hasn't, the daily nickname check reports the member the next day if the username is not a WoTB player name.
- Rules acceptance strips `[NLBE]`/`[NLBE2]` even when the member already has the matching clan role. The member-updated flow then sets the tag again from the role.
