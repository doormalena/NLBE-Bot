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
| [Catching up after downtime](#catching-up-after-downtime) | Discord `GuildAvailable` (startup, reconnect) | `BotEventHandler.HandleGuildAvailable` |

All of these are dropped when `IBotState.IgnoreEvents` is set (`nlbe ignore events`) or when the event comes from a server other than `NLBEBot:ServerId`. The daily check is not an event, but it stops too: while `IgnoreEvents` is set, every heartbeat skips the jobs. They run again from the next heartbeat after events are turned back on.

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
| `Nlbe` / `Nlbe2` | Clan roles for the NLBE clans. A Discord admin gives them by hand, after a deputy checked the account. Deputies can't give roles: they have no Manage Roles permission. |

## Join and registration

When a member joins, the bot asks for their WoTB player name in the welcome channel, finds the matching account, sets the nickname, and moves the member on to the rules.

```mermaid
flowchart TD
    start(["GuildMemberAdded"]) --> guard{"Welcome and rules channels,<br/>Noob and MustReadRules roles<br/>and the user found?"}
    guard -->|no| stopCfg["Stop (Warning: missing configuration)"]
    guard -->|yes| noob["Give the Noob role<br/>Store when the registration started (IBotState)<br/>Welcome message in the welcome channel"]
    noob --> ask["Ask: 'Wat is je WoTB-spelersnaam?'<br/>(waits NewPlayerWaitTimeInDays)"]

    ask -->|no answer in time| noAnswer["'No response' message"]
    noAnswer --> kick{"Kick the member"}
    kick -->|success| clean1["Delete the member's messages and the bot's messages<br/>about them from the welcome channel<br/>(questions to others stay)"]
    kick -->|"fails (no permission or role too low)"| askMod["BotNotifications: ask a moderator to remove them<br/>Member waits for a moderator"]
    askMod --> clean1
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
    own -->|yes| ownTag["Empty tag, until a Discord admin<br/>gives the clan role"]
    own -->|no, other clan| tag["Use the clan tag"]
    own -->|no clan| noTag["Empty tag"]
    ownTag & tag & noTag --> nick["UserService.ChangeMemberNickname<br/>'[TAG] PlayerName'"]
    nick --> dmRules["Private message: read the rules"]
    dmRules --> swap["Remove Noob, give MustReadRules"]
    swap --> clean2["Delete the member's messages and the bot's messages<br/>about them from the welcome channel"]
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

- The bot can't verify that the member owns the account they name. Anyone can give any player name. That is why it never gives a clan role itself. A member whose player is in an NLBE clan gets no clan tag, and the bot [asks the deputies to check the member and the Discord admins to give the role](#clan-role-request) when the member accepts the rules.
- A member who stops after 5 attempts, or gives no player name, keeps the `Noob` role until a moderator helps them. The bot remembers them (`IBotState.MembersWaitingForModerator`), so it does not ask them again when it catches up after downtime.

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
    member -->|no| left(["Only the reaction removed: no longer a member"])
    member -->|yes| registering{"Still registering?<br/>(Noob role)"}
    registering -->|yes| notYet(["Not given the Members role yet:<br/>registration asks for the rules afterwards"])
    registering -->|no| revoke["Remove MustReadRules (if they have it)"]
    revoke --> already{"Already has the Members role<br/>and had no MustReadRules?"}
    already -->|yes| again(["Not welcomed again"])
    already -->|no| hasRoles{"Had MustReadRules,<br/>or has roles?"}
    hasRoles -->|no| noMember(["Not given the Members role"])
    hasRoles -->|yes| grant["Give the Members role"]
    grant --> request{"Player in an NLBE clan, no clan role,<br/>and the request in the deputies channel posted?"}
    request -->|yes| welcomeCheck["Welcome in the general channel,<br/>with: a deputy checks the clan role"]
    request -->|no| welcome["Welcome in the general channel"]
    welcome & welcomeCheck --> hasTag{"Nickname has a clan tag?<br/>(also '[]')"}
    hasTag -->|yes| keep(["Keep the nickname"])
    hasTag -->|no| expected["UserService.GetExpectedNicknameAsync<br/>(exact player name)"]
    expected -->|not found| leave(["Keep the nickname<br/>(the daily check reports it)"])
    expected -->|found| change["ChangeMemberNickname<br/>'[TAG] PlayerName'"]
    change -->|not allowed| notAllowed(["Warning, nickname unchanged"])
    change -->|done| changed(["Nickname set"])
```

The tournament sign-up channel is checked first and on its own. A missing tournament channel never blocks accepting the rules.

A member who reacts while still registering (with the `Noob` role) does not get the Members role: the reaction is removed, and once registration is done the bot asks them to accept the rules. This also covers a member who joined and reacted while the bot was offline, when the [catch-up](#catching-up-after-downtime) starts their registration and handles the reaction at the same time.

Rules acceptance doesn't change a nickname that has a clan tag. Registration has already set it. When the roles change, the [member-updated flow](#member-updated) corrects the tag from the clan role, so a member of an NLBE clan who already has the clan role keeps `[NLBE]`. A nickname without a tag (for example when a moderator let the member in by hand) gets the nickname of the WoTB player with that exact name. The bot never falls back to the Discord username.

### Clan role request

When the bot welcomes a member in the general channel, it looks up the clan of the WoTB player in their nickname. Is that one of the NLBE clans (`NLBEBot:ClanIds`), and does the member have neither the `Nlbe` nor the `Nlbe2` role, then `ClanRoleRequestService` posts the orange embed "Clanrol controleren" in the deputies channel (`ChannelIds:Deputies`). It mentions two roles: the deputies of that clan (`RoleIds:DeputyNlbe` or `DeputyNlbe2`, or `Deputy` when that role is not configured or does not exist), who check that the account really belongs to the member and say so in the channel, and the Discord admins (`RoleIds:DiscordAdmin`), who then give the clan role. A role that does not exist is left out. The [member-updated flow](#member-updated) then sets the tag.

- The welcome in the general channel then has the line "De clanrol van dit lid wordt nog gecontroleerd door een deputy.", without the name of the clan, because nobody checked it yet. The line is only there when the request was really posted, and it stays after the role is given.
- The request never blocks the `Members` role or the welcome. When the clan lookup fails, the deputies channel is missing or the post fails, the bot logs it and welcomes the member as usual. The request is not repeated; the [daily nickname check](#daily-nickname-check) is the safety net: it reports the member under "Clanrol wijkt af" in Bot Notifications every day until the role is right.
- A member who already accepted the rules and reacts again is not welcomed again, so there is no second request either.

## Member updated

When a member's roles or nickname change, the bot makes the clan tag in the nickname match the member's clan role (`Nlbe` or `Nlbe2`). The usual cases are a Discord admin giving or taking the clan role, and a member editing their own nickname.

When the bot takes an NLBE tag out of the nickname of a member without the clan role, it sets the tag of their real clan right away and explains the change; see [Removed clan tag](#removed-clan-tag).

Discord raises `GuildMemberUpdated` for any change to a member: roles, nickname, avatar or timeout. It raises it again after the bot changes the nickname. By then the nickname already matches, so the second event changes nothing. `e.Member` is the member after the update, so its roles are the new roles.

```mermaid
flowchart TD
    start(["GuildMemberUpdated"]) --> skip{"Has Noob, has no roles,<br/>or has no server nickname?"}
    skip -->|yes| done1(["Skip (Debug)"])
    skip -->|no| update["UserService.GetNicknameMatchingClanRole(member)"]
    update --> clanRole{"Has the Nlbe or<br/>Nlbe2 role?"}
    clanRole -->|yes| setTag["'[ROLE] PlayerName'<br/>(also when the tag is missing,<br/>different or misses a bracket)"]
    clanRole -->|no| nlbeTag{"Tag is<br/>NLBE or NLBE2?"}
    nlbeTag -->|yes| lookup{"UserService.GetExpectedNicknameAsync:<br/>player found?"}
    lookup -->|yes| realTag["'[TAG] PlayerName', the clan in the game<br/>('[] PlayerName' without a clan,<br/>or in an NLBE clan)"]
    lookup -->|"no, or the lookup fails<br/>(Warning)"| emptyTag["'[] PlayerName'"]
    nlbeTag -->|no| same["Unchanged<br/>(trailing spaces removed)"]
    setTag & same --> diff{"Name changed?"}
    diff -->|no| done2(["Nothing to do (Debug)"])
    diff -->|yes| change(["UserService.ChangeMemberNickname<br/>(Information log)"])
    realTag & emptyTag --> remove["UserService.ChangeMemberNickname"]
    remove -->|"failed or not allowed"| done3(["Error log only"])
    remove -->|changed| dm["Private message to the member"]
    dm --> report(["Bot Notifications: embed Clantag verwijderd<br/>(a warning when the private message failed)"])
```

| Skipped when | Why |
|---|---|
| The member has the `Noob` role | They are still registering, and registration sets the nickname. |
| The member has no roles | They never finished registration. |
| The member has no server nickname | Discord shows their own Discord name, which the bot doesn't tag. The daily nickname check reports it. |

Examples, for a member with the `Nlbe2` role (role name `NLBE2`): `Player`, `[] Player`, `[NLBE] Player`, `[NLBE2]Player`, `[NLBE2 Player` and `NLBE2] Player` all become `[NLBE2] Player`. Without a clan role, `[TAG] Player` stays as it is, and `[NLBE] Player` or `[NLBE2] Player` becomes:

| In the game | Nickname |
|---|---|
| In clan `TAG` | `[TAG] Player` |
| In no clan | `[] Player` |
| In an NLBE clan, but without the clan role on Discord | `[] Player` |
| Player not found, or the WoTB API fails | `[] Player`; the daily nickname check looks again |

### Removed clan tag

Only members with the matching clan role may show the tag `[NLBE]` or `[NLBE2]`. When the bot takes one of them out of a nickname, it tells why, and every text names the tag that was really removed:

- **The member** gets a private message: which tag was removed, that the rules in #regels ask for `[CLAN-NAAM] WOTB-NAAM` with the real clan (or `[] WOTB-NAAM`), that this tag is only for members with the clan role, what the nickname is now, and, when they do belong to the clan, to ask a moderator to add them to the clan in the game and give them the clan role.
- **The moderators** get the embed "Clantag verwijderd" in Bot Notifications, with the removed tag and the old and the new nickname. It is blue when the member got the private message, and orange (⚠️) when it could not be sent, for example because the member blocks private messages: explain it to them yourself.

The wording is neutral, because a member whose clan role a moderator takes away gets the same message. Other corrections (another tag for a member with a clan role, a missing bracket, trailing spaces) are only logged. When the nickname cannot be changed, nothing is sent or posted; the error log says why. A second update of the same member that comes in during the removal is skipped, so the change is explained once.

## Leave

```mermaid
flowchart TD
    start(["GuildMemberRemoved"]) --> bot{"A bot?"}
    bot -->|yes| endBot(["Done: no message (Debug log)"])
    bot -->|no| guard{"Old-members and welcome<br/>channels found?"}
    guard -->|no| stopCfg(["Stop (Warning)"])
    guard -->|yes| roles["Build a list of the member's roles"]
    roles --> noob{"Had the Noob role?<br/>(left during registration)"}
    noob -->|yes| clean["Clean the member's messages<br/>from the welcome channel"]
    noob -->|no| embed
    clean --> embed["Embed in the old-members channel:<br/>'[CLAN] &lt;in-game name&gt; heeft de server verlaten'<br/>Bijnaam, Gebruiker, GebruikersID, Rollen"]
    embed --> done(["Done (Information log)"])
    embed -->|"no access (403)"| noAccess(["Warning: give the bot's role access<br/>to the old-members channel"])
```

## Daily nickname check

Once a day, the bot checks that every member's nickname still matches an existing WoTB player and their current clan tag. Players change clans and names, so nicknames go out of date.

The clan role decides the NLBE tags, as in the [member-updated flow](#member-updated): the check applies `UserService.ApplyClanRole` to the nickname the WoTB API expects. A member in an NLBE clan in the game but without the clan role keeps `[] Player`, and a member with a clan role keeps that role's tag whatever their clan in the game. Otherwise the check and the member-updated flow would undo each other's change.

When the clan in the game differs from the clan role, the check reports it in Bot Notifications, so a moderator can give or take the role; the bot never changes roles itself. The report says, for each member, what to do with the role:

| Situation | Action in the report | Clan: spel / rol |
|---|---|---|
| Clan role, no clan in the game (`[] Player`) | `rol NLBE afnemen` | `geen / NLBE` |
| Clan role, another NLBE clan in the game | `rol NLBE vervangen door NLBE2` | `NLBE2 / NLBE` |
| Clan role, a clan outside NLBE in the game | `rol NLBE afnemen` | `TAG / NLBE` |
| No clan role, an NLBE clan in the game | `rol NLBE geven` | `NLBE / geen` |

The description above the table adds the alternative (add the player to the clan of the role in the game) and that the nickname follows the clan role until then.

### Reports in Bot Notifications

The check posts one embed per category in Bot Notifications (`ChannelIds:BotNotifications`), instead of a message per member. The title gives the category and the number of members, the description explains the situation and the action once, and a table below it has one row per member (members as mentions, which do not notify anyone inside an embed). The footer says which check ran and when, for example "Dagelijkse bijnaamcontrole · 20-12-2026 00:00". A category without findings posts nothing, so a day without findings posts nothing at all; the outcome is always logged.

| Embed | Colour | Columns | When |
|---|---|---|---|
| Clanrol wijkt af | Orange, ⚠️ | Lid · Clan: spel / rol · Actie | The clan in the game differs from the clan role. |
| Bijnamen aangepast | Blue (nothing to do) | Lid · Oude bijnaam · Nieuwe bijnaam | The bot changed the nickname. |
| Bijnamen niet aan te passen | Orange, ⚠️ | Lid · Huidige bijnaam · Verwachte bijnaam | The member's role is above the bot's, or they own the server; they got a private message. |
| Bijnamen zonder WoTB-speler | Orange, ⚠️ | Lid · Bijnaam · Dag · laatst online · lid sinds | The nickname matches no WoTB player; the bot asked them by private message. |
| Bijnamen zonder WoTB-speler, privébericht niet verstuurd | Orange, ⚠️ | Lid · Bijnaam · Dag · laatst online · lid sinds | As above, but the private message could not be sent; ask them yourself. |
| Voorstel: leden verwijderen | Orange, ⚠️ | Lid · Bijnaam · Dag · laatst online · lid sinds | The nickname has matched no WoTB player for `DaysBeforeRemovalProposal` or more checks in a row; repeated every day. |
| Registratie niet afgerond | Orange, ⚠️ | Lid · Lid sinds · Dagen | [Catching up](#catching-up-after-downtime) found members who waited too long (footer "Inhaalcontrole"). |
| Clantag verwijderd | Blue, or orange (⚠️) when the private message could not be sent | Lid · Oude bijnaam · Nieuwe bijnaam | Not from the daily check: the bot [removed an NLBE tag](#removed-clan-tag) of a member without the clan role, right after the change (footer "Clantagcontrole"). |

Discord shows at most three inline fields side by side and 1024 characters in a field, so a table has three columns, user text in a cell is cut at 40 characters, and a long table continues in a next embed with "(vervolg)" in its title; a row is never split. `Helpers/MemberReport` builds these embeds.

### Nicknames without a WoTB player

A member whose nickname matches no WoTB player is not simply asked again every day. `IBotState` keeps per member since when, and for how many daily checks in a row, the nickname has matched no player (`NicknameProblem`). A check that runs again on the same day (after a failure) does not count twice.

- **Day 1 to N−1:** the bot asks the member by private message and reports them with the day, e.g. `3/5 · 18-12-2026 · 12-03-2024` (day 3 of 5, last online on 18-12-2026, member since 12-03-2024). N is `NLBEBot:NicknameCheck:DaysBeforeRemovalProposal` (default 5).
- **From day N on:** no more private messages; every day the report "Voorstel: leden verwijderen" proposes to remove the member, with the day count (e.g. `7 · niet gezien · 12-03-2024`), until the nickname matches. The bot never removes anyone itself: a moderator decides.
- The count is forgotten when the nickname matches a WoTB player again, when the member loses the Members role, or when they leave. A member the check skipped after an API error keeps their count.

**Last online.** Discord keeps no "last seen" time that a bot can read, so the bot records it from presence updates (`GuildMemberEventHandler.HandlePresenceUpdated`, which needs the Presence intent): the last moment each member had a status other than offline (online, idle, do not disturb; going offline also counts). A member who is online during the check shows "nu". A member never seen shows "niet gezien"; the description says since when the bot records it ("Laatst online wordt bijgehouden sinds …"). A member who always appears offline (invisible) is never seen; the join date and the day count still help. Presence updates come often, so `BotState` saves them at most every 5 minutes, and once more when the bot stops; a crash loses at most those minutes. The time is forgotten when the member leaves.

A WoTB API error for one member (for example `INVALID_SEARCH` for a nickname with spaces or brackets in the player name) skips only that member, with a warning that names the nickname. When the check fails as a whole, it waits an hour (`VerifyServerNicknamesJob.RetryDelay`) before it tries again.

The job starts on Discord heartbeats (about every 40 seconds). `BotEventHandler` skips the first heartbeat after startup and every heartbeat while events are ignored (`IgnoreEvents`). Otherwise it loads the guild and runs each job in its own logging scope. The job decides for itself whether it is time to run: once per calendar day, compared with `IBotState.LasTimeServerNicknamesWereVerified`.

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
    alt first heartbeat, or events are ignored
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
                J->>US: GetExpectedNicknameAsync(name)
                US->>WG: SearchByNameAsync(Exact, name, 1)
                opt account found
                    US->>WG: GetAccountClanInfoAsync
                    J->>US: ApplyClanRole(member, expected)
                end
            end
            J->>MS: Report clan role mismatches in Bot Notifications (one embed)
            J->>US: ChangeMemberNickname (tag mismatches)
            J->>MS: Private messages + one report embed per category in Bot Notifications
            Note over J,S: On an exception the timestamp is restored,<br/>and the check waits an hour before it tries again
        end
    end
```

```mermaid
flowchart TD
    start(["Execute(guild, now)"]) --> today{"Already ran<br/>today?"}
    today -->|yes| done0(["Return"])
    today -->|no| mark["LasTimeServerNicknamesWereVerified = now"]
    mark --> guard{"Bot Notifications channel and<br/>Members role found?"}
    guard -->|no| done1(["Return (Warning)"])
    guard -->|yes| loop["For every member"]
    loop --> eligible{"Not a bot and<br/>has the Members role?"}
    eligible -->|no| loop
    eligible -->|yes| parse["Player name from the nickname<br/>'[TAG] Name' → 'Name'"]
    parse --> exact["UserService.GetExpectedNicknameAsync<br/>(exact search + clan info)"]
    exact -->|not found| notFound["List: no matching player"]
    exact -->|"API error"| skipped["Skip the member (Warning)"]
    skipped --> loop
    exact -->|found| clanInfo["In the game<br/>'[TAG] Nickname'"]
    clanInfo --> role["UserService.ApplyClanRole:<br/>the clan role decides the NLBE tags"]
    role --> roleSame{"Differs from<br/>the game?"}
    roleSame -->|yes| roleMismatch["List: clan role mismatch"]
    roleSame -->|no| same
    roleMismatch --> same{"Nickname =<br/>expected?"}
    same -->|yes| loop
    same -->|no| mismatch["List: expected nickname"]
    notFound & mismatch --> loop

    loop -->|all checked| reportR["Bot Notifications: embed Clanrol wijkt af<br/>(member, clan in the game / role, action)"]
    reportR --> any{"Any issues?"}
    any -->|no| okMsg(["Log only: no changes needed<br/>(nothing posted)"])
    any -->|yes| fix["For each mismatch:<br/>ChangeMemberNickname"]
    fix -->|changed| reportC["Row: old and new nickname"]
    fix -->|"failed (logged)"| countF["Count as failed"]
    fix -->|"UnauthorizedAccessException<br/>(role above the bot, owner)"| dm1["Private message:<br/>please change your nickname<br/>Row: current and expected nickname"]
    reportC & countF & dm1 --> nf["For each not-found member:<br/>private message"]
    nf --> days{"Day count<br/>(checks in a row)"}
    days -->|"below N"| rowN["Private message<br/>Row: nickname, day, last online, member since"]
    days -->|"N or more"| rowP["Row in Voorstel: leden verwijderen<br/>(no private message, every day)"]
    rowP --> reportN
    rowN --> reportN["Bot Notifications: one embed per category with rows:<br/>Bijnamen aangepast, Bijnamen niet aan te passen,<br/>Bijnamen zonder WoTB-speler (privébericht niet verstuurd),<br/>Voorstel: leden verwijderen"]
    reportN --> summary(["Information log: changed, failed, not allowed,<br/>not found, skipped, clan role mismatches, messages sent"])

    mark -.->|exception| restore(["Restore the previous timestamp<br/>Error log → retry after an hour"])
```

## Catching up after downtime

While the bot is offline, restarting or hung, Discord does not keep its events for it. Each time the server becomes available (`GuildAvailable`: on startup, and after a reconnect that starts a new session), the bot catches up on what it missed. After a resumed session Discord sends the missed events itself, so nothing needs catching up then. The check runs in the background, so it doesn't hold up other events, and two checks never run at the same time. It is skipped when `IgnoreEvents` is set.

```mermaid
flowchart TD
    start(["GuildAvailable for NLBEBot:ServerId"]) --> busy{"Previous check<br/>still running?"}
    busy -->|yes| skip(["Skip (Debug)"])
    busy -->|no| members["Read all members"]
    members --> forget["Forget the members waiting for a moderator, and the stored<br/>registrations, of members who registered or left"]
    forget --> pick{"For each unregistered member (no roles or Noob),<br/>not waiting for a moderator,<br/>whose registration is not running"}
    pick -->|registration stored in IBotState| posted{"Posted in the welcome<br/>channel since then?"}
    posted -->|no| wait["Wait silently for the answer<br/>until the original deadline<br/>(passed: remove right away)"]
    posted -->|yes| again["Welcome channel: answer not processed,<br/>ask the player name again"]
    pick -->|"not stored, joined within<br/>NewPlayerWaitTimeInDays"| join["Start the normal registration<br/>(Noob role, welcome, player name)"]
    pick -->|"not stored, joined earlier"| report["Bot Notifications: embed Registratie niet afgerond<br/>(member, member since, days);<br/>they wait for a moderator from now on.<br/>Their questions are deleted from the welcome channel"]
    join --> rules
    wait --> rules
    again --> rules
    report --> rules["Rules channel: :ok: reactions that are still there<br/>→ normal rules acceptance"]
    rules --> choice["Private messages of the weekly event winner<br/>after the last answer of the bot → normal tank choice"]
    choice --> results["Replay results, and mastery replays of members outside the clan:<br/>replays without a result since the last check → normal replay result"]
    results --> uploads["Mastery replays: uploads without 👍, 👎 or ❌<br/>since the last check → normal Hall of Fame check"]
    uploads --> signups["Tournament sign-up channel (Tournaments feature only):<br/>reactions on the latest announcements of the bot<br/>that are not in the log yet → written to the log"]
    signups --> done(["Information log per part"])
```

Notes:

- Registrations are started side by side and not awaited: each waits up to `NewPlayerWaitTimeInDays` for an answer, and a member who does not answer in time is removed from the server, as for a new member.
- `IBotState` stores when each registration started (`GetRegistrationStarted`), until it finishes, stops or the member leaves. That is why a restart doesn't post anything in the welcome channel, and why the deadline doesn't start over: a member who never answers is still removed on time, even when the bot restarts every day. Only when the member posted in the welcome channel during the interruption (the bot then never read the answer) is the question asked again, with a new full wait.
- A member who was never asked by a stored registration (for example from before registrations were stored, or from the old bot) and joined longer ago than the deadline is not asked in the welcome channel. They are listed once in Bot Notifications, with when they joined, so a moderator can remove them, and the bot deletes their messages and its questions to them from the welcome channel.
- Cleaning the welcome channel only deletes the messages of the members concerned and the bot's messages that mention them (`<@id>` or `<@!id>`), among the latest 100; pinned messages always stay. Questions to other new members are never deleted.
- When the bot cannot remove a member (no Kick Members permission, or the member's role is above the bot's), it asks a moderator (mentioning the `DiscordAdmin` role) in the BotNotifications channel and doesn't ask the member again.
- The bot removes the `:ok:` reaction once it has handled it, so an `:ok:` that is still on a rules message was missed.
- Missed uploads are read from `IBotState.LastMissedUploadsCheck` (the first time: since the bot joined the server), up to the moment the check started; later uploads are handled as they come in. The moment is only saved when the check succeeded. While the Hall of Fame still has tier messages of another bot, the check is skipped with a warning to run `nlbe migratehof` first, so the uploads are checked after the migration.
- Missed replays outside the Hall of Fame are read from `IBotState.LastMissedReplayResultsCheck`; see [Catching up on missed replay results](replays-and-hall-of-fame.md#catching-up-on-missed-replay-results). A missed tank choice is described in [The weekly event](weekly-event.md#catching-up-when-the-bot-was-offline).
- Uploads that are being checked right now, and registrations that are running, are not started a second time.
- Missed tournament sign-ups are only caught up when the `Tournaments` feature is on; see [Signing up](tournaments-and-polls.md#signing-up).

## Configuration

| Setting | Used by |
|---|---|
| `NLBEBot:ChannelIds:Welcome` | Join (questions, welcome), leave (cleanup) |
| `NLBEBot:ChannelIds:Rules` | Join (mention), rules acceptance |
| `NLBEBot:ChannelIds:General` | Rules acceptance (welcome message) |
| `NLBEBot:ChannelIds:Deputies` | Rules acceptance (clan role request); only required with the `Polls` feature |
| `NLBEBot:ChannelIds:OldMembers` | Leave (embed) |
| `NLBEBot:ChannelIds:BotNotifications` | Join (members the bot cannot remove, with a mention of the `DiscordAdmin` role), member updated (removed clan tag), daily nickname check (report), catching up (members who waited too long) |
| `NLBEBot:RoleIds:Noob` | Join, member updated (skip), leave (cleanup) |
| `NLBEBot:RoleIds:MustReadRules` | Join, rules acceptance |
| `NLBEBot:RoleIds:Members` | Rules acceptance, daily nickname check |
| `NLBEBot:NicknameCheck:DaysBeforeRemovalProposal` | Daily nickname check: after how many checks in a row a nickname without a WoTB player becomes a removal proposal (default 5) |
| `NLBEBot:RoleIds:Nlbe`, `Nlbe2` | Member updated (clan tag from the clan role), rules acceptance (no clan role request) |
| `NLBEBot:RoleIds:DeputyNlbe`, `DeputyNlbe2`, `Deputy`, `DiscordAdmin` | Rules acceptance (mentioned in the clan role request) |
| `NLBEBot:ClanIds` | Join (own clans: no clan tag), rules acceptance (clan role request) |
| `NLBEBot:NewPlayerWaitTimeInDays` (default `1`) | Join and catching up (time to answer before the kick) |

`GuildMemberEventHandler.MaxRegistrationAttempts` (5) is a constant, not a setting.

## Observations

These are things noticed while documenting the current behavior. They have not been changed.

- During registration, members of the NLBE clans get an empty tag (`[] Name`) until a Discord admin gives the clan role. See [Improvement: clan role approval](#improvement-clan-role-approval).

## Improvement: clan role approval

**Problem.** The bot can't verify that a new member owns the WoTB account they name, because anyone can give any player name. So registration doesn't give a clan role. For a player in one of the NLBE clans (`NLBEBot:ClanIds`), it leaves the tag empty, and [asks the deputies to check the member and a Discord admin to give the role](#clan-role-request). Until that is done, the member is shown as `[] Name`. This has two drawbacks:

- It takes two people: the deputy checks the account, and because deputies can't give roles, a Discord admin gives the role by hand.
- A request that nobody handles is not repeated in the deputies channel; only the daily report "Clanrol wijkt af" in Bot Notifications still shows it.

Both directions below end in the same place. The bot gives the clan role (`Nlbe`/`Nlbe2`), and the existing member-updated flow sets the tag from it. No new nickname code is needed. They differ in how ownership of the account is established.

### Direction A: deputy approval in Discord

The bot asks the deputies of the clan to confirm the member, and the bot gives the role after a reaction of a deputy on that request, so no Discord admin is needed. The request itself is [built](#clan-role-request); the reactions are not.

```mermaid
sequenceDiagram
    autonumber
    actor M as New member
    participant H as GuildMemberEventHandler
    participant DC as Deputies channel
    actor Dep as Deputy of the clan
    participant R as Reaction handler

    M->>H: Registration: player name of an NLBE clan
    H->>M: Nickname '[] Name', MustReadRules
    H->>DC: Clan role request<br/>with ✅ / ❌ reactions
    Dep->>DC: ✅
    DC->>R: MessageReactionAdded
    R->>R: Reactor has DeputyNlbe / DeputyNlbe2<br/>for that clan?
    R->>M: Give the clan role
    Note over M,R: GuildMemberUpdated → GetNicknameMatchingClanRole<br/>sets '[NLBE2] Name'
    R->>DC: Edit the embed: approved by deputy
```

- **Changes:** the request gets the reactions. A new branch in `MessageEventHandler.HandleMessageReactionAdded` handles ✅/❌ on those embeds. The member ID and clan are stored in the embed fields, so no extra state is needed. Only a deputy with the role that matches the clan (`DeputyNlbe`, `DeputyNlbe2`) can approve. ❌ closes the request and tells the member by private message.
- **Pros:** small, and fits the existing patterns (reaction handlers, embeds, roles from configuration). Deputies know their clan members, so this is a real check. It also gives deputies an overview of open requests.
- **Cons:** it still depends on a person. Requests can stay open, which could be handled by a reminder in the daily job. It doesn't prove ownership; it moves the trust to the deputy.

### Direction B: Wargaming OpenID verification

The member proves ownership by signing in with their Wargaming account. The bot then knows the account ID for certain and can give the clan role itself.

```mermaid
sequenceDiagram
    autonumber
    actor M as New member
    participant H as GuildMemberEventHandler
    participant W as Bot web endpoint
    participant WG as Wargaming OpenID
    participant API as WotB API

    H->>M: Private message: link to sign in (one-time token)
    M->>W: Opens the link
    W->>WG: Redirect to the Wargaming login
    M->>WG: Signs in
    WG->>W: Callback with account_id + nickname
    W->>API: GetAccountClanInfoAsync(account_id)
    W->>H: Verified: member ↔ account_id, clan
    H->>M: Nickname '[CLAN] Name', clan role if clan in ClanIds
```

- **Changes:** a small HTTP endpoint in the host for the Wargaming OpenID login and its callback, reachable from the internet (a public URL, TLS, and a firewall or reverse proxy on the server). One-time tokens that link a Discord member to a login attempt. A place to store the verified account ID per member, which also lets the daily check use the account ID instead of searching by name. Registration can then skip the player name question for verified members.
- **Pros:** real proof of ownership, no work for deputies, and no wrong-account choices or name typos. It also fixes the name-based weaknesses of the daily check.
- **Cons:** much more work and more to run: a public endpoint on the Windows Service, certificate management, security review, and an extra step for new members, which some won't complete. Wargaming's OpenID is an older protocol and needs care (validating the callback).

### Recommendation

Start with direction A. It solves the daily problem (members stuck at `[]`, the nickname switching back and forth) with little risk and within the current architecture. Consider direction B later if impersonation becomes a real problem, or if the bot needs verified account IDs for other features.
