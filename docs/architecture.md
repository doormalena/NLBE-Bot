# Architecture

This document describes the architecture of NLBE-Bot as it is built today. For coding conventions and more detail, see [CLAUDE.md](../CLAUDE.md). For the member flows (join, rules, leave, daily nickname check), see [User management](user-management.md). For the weekly event (scores, winner, choosing the next tank), see [Weekly event](weekly-event.md). For replays and the Hall of Fame, see [Replays and Hall of Fame](replays-and-hall-of-fame.md). For tournaments, polls and reaction tools, see [Tournaments, polls and reaction tools](tournaments-and-polls.md).

## System context

NLBE-Bot runs as a Windows Service. It is connected to the NLBE Discord server through the Discord gateway and REST API, and it reads player, clan and tank data from the Wargaming World of Tanks Blitz API and three community sites. Runtime flags are kept in `botstate.json` next to the application.

```mermaid
flowchart LR
    members(["Discord members<br/>and moderators"])
    discord["Discord<br/>(gateway + REST API)"]
    bot["NLBE-Bot<br/>(.NET 11 Windows Service)"]
    wg["Wargaming WotB API"]
    wi["WotInspector<br/>(replays)"]
    bs["Blitzstars<br/>(player statistics)"]
    bk["BlitzKit<br/>(tank definitions)"]
    gh["GitHub<br/>(map images)"]
    state[("botstate.json,<br/>blitzkit-tanks.pb")]
    logs[("Log files<br/>+ Windows Event Log")]

    members <--> discord
    discord <-->|events, commands,<br/>messages, roles| bot
    bot -->|players, clans, tanks,<br/>maps, tournaments| wg
    bot -->|upload replays| wi
    bot -->|statistics| bs
    bot -->|tank definitions| bk
    discord -.->|map image URLs| gh
    bot <--> state
    bot --> logs
```

## Projects

```mermaid
flowchart LR
    bot["NLBE-Bot<br/>host, handlers, jobs,<br/>commands, services"]
    api["WorldOfTanksBlitzApi<br/>connections, repositories, models"]
    bott["NLBE-Bot.Tests"]
    apit["WorldOfTanksBlitzApi.Tests"]

    bot --> api
    bott --> bot
    bott --> api
    apit --> api
```

Both libraries declare `InternalsVisibleTo` for their test projects, so most types are `internal`. `WorldOfTanksBlitzApi` also exposes its internals to `NLBE-Bot.Tests`.

## Components

The bot is a generic host. Every service is a singleton that is wired in `Program.CreateHostBuilder`. Discord events and commands go through the event handlers and the command classes. Periodic work runs as jobs. Both delegate to services, which reach Discord through the wrapper interfaces and the Wargaming and community sites through the repositories.

```mermaid
flowchart TB
    subgraph host["Host (Program)"]
        botSvc["Bot<br/>(BackgroundService)"]
        alertSvc["DiscordAlertService<br/>(hosted service)"]
        refreshSvc["BlitzKitRefreshService<br/>(BackgroundService)"]
    end

    subgraph entry["Entry points"]
        root["BotEventHandler"]
        cmdH["CommandEventHandler"]
        memberH["GuildMemberEventHandler"]
        msgH["MessageEventHandler"]
        cmds["Command classes<br/>(CommandsNext)"]
        base["EventHandlerBase<br/>ExecuteIfAllowedAsync"]
    end

    subgraph jobs["Jobs (on heartbeat)"]
        nickJob["VerifyServerNicknamesJob"]
        weeklyJob["AnnounceWeeklyWinnerJob"]
        deployJob["ReportDeploymentJob"]
        hofJob["BackUpHallOfFameJob"]
    end

    subgraph services["Services"]
        userSvc["UserService"]
        msgSvc["MessageService"]
        chanSvc["ChannelService"]
        otherSvc["HallOfFame, Replay, Map,<br/>Tournament, WeeklyEvent,<br/>Clan, Blitzstars, Attachment,<br/>PermissionCheck"]
    end

    subgraph discordLayer["Discord abstraction"]
        ifaces["IDiscordClient, IDiscordGuild,<br/>IDiscordMember, IDiscordChannel, …"]
        wrappers["DiscordClientWrapper, …<br/>(Models/DiscordWrappers.cs)"]
        dsp["DSharpPlus 4.x"]
    end

    subgraph apiLib["WorldOfTanksBlitzApi"]
        repos["Repositories<br/>Accounts, Clans, Vehicles, Maps,<br/>Battle, Achievements, Tournaments,<br/>Blitzstars, BlitzKit"]
        conns["Connections<br/>WotbConnection, WotInspectorConnection,<br/>BlitzstarsConnection, BlitzKitConnection"]
        http["HttpGetRequest"]
    end

    subgraph cross["Cross-cutting"]
        state["IBotState / BotState<br/>(botstate.json)"]
        opts["BotOptions<br/>+ FeaturesOptions"]
        logging["ILogger + logging providers"]
    end

    botSvc -->|register commands| cmds
    botSvc -->|Register| root
    root --> cmdH & memberH & msgH
    cmdH & memberH & msgH -. derive from .-> base
    root -->|heartbeat| nickJob & weeklyJob & deployJob & hofJob

    cmds --> services
    memberH & msgH --> services
    jobs --> services
    memberH & nickJob --> repos
    services --> repos
    services --> ifaces
    entry --> ifaces
    ifaces --- wrappers --> dsp

    refreshSvc -->|refresh the tank definitions| repos
    repos --> conns --> http

    entry -.-> state & opts
    jobs -.-> state
    alertSvc -.-> logging
```

| Layer | Responsibility | Location |
|---|---|---|
| Host | Configuration, dependency injection, logging and the Windows Service lifetime | `Program.cs`, `Services/Bot.cs` |
| Event handlers | Turn DSharpPlus events into calls with interfaces, then apply the guild and ignore checks | `EventHandlers/` |
| Commands | The `nlbe …` commands and their permission checks | `Commands/`, `Services/BotCommands.cs` |
| Jobs | Periodic work started from Discord heartbeats | `Jobs/` |
| Services | Domain logic behind interfaces | `Services/`, `Interfaces/` |
| Discord abstraction | Interfaces and thin wrappers over DSharpPlus types that can be mocked in tests | `Interfaces/DiscordInterfaces.cs`, `Models/DiscordWrappers.cs` |
| API client | Wargaming and community site calls, retries on rate limits, models | `WorldOfTanksBlitzApi/` |

## Startup

```mermaid
sequenceDiagram
    autonumber
    participant SCM as Windows Service / dotnet run
    participant Host as Program (generic host)
    participant Bot as Bot (BackgroundService)
    participant CN as CommandsNext
    participant EH as BotEventHandler
    participant D as Discord

    SCM->>Host: CreateHostBuilder(args).Build().Run()
    Host->>Host: Bind and validate BotOptions (data annotations, ValidateOnStart)
    Host->>Host: Load IBotState from botstate.json (content root)
    Host->>Bot: ExecuteAsync
    Host->>Host: Start DiscordAlertService (waits until connected)
    Host->>Host: Start BlitzKitRefreshService (does not wait for Discord)
    Bot->>CN: RegisterCommands (without those of disabled features:<br/>Polls, ReactionTools, Tournaments, WeeklyEvent)
    Bot->>EH: Register(client, botState)
    EH->>EH: Command, guild member and message handlers subscribe
    Bot->>D: ConnectAsync(activity, Online)
    D-->>EH: GuildDownloadCompleted (check channels, roles, permissions)
    loop every heartbeat
        D-->>EH: Heartbeated (the first one, and all while events are ignored, is skipped)
        EH->>EH: RunJobAsync(VerifyServerNicknames, AnnounceWeeklyWinner, ReportDeployment, BackUpHallOfFame)
    end
```

## Event pipeline

Every Discord event follows the same pattern, so the logic can be tested without DSharpPlus. A private `OnXxx` method wraps the DSharpPlus arguments in wrapper types and calls `internal HandleXxx`, which takes only interfaces. `ExecuteIfAllowedAsync` decides whether the event is handled at all.

```mermaid
flowchart LR
    ev["DSharpPlus event<br/>(e.g. GuildMemberAdded)"] --> on["OnXxx(DiscordClient, XxxEventArgs)<br/>wrap in *Wrapper types"]
    on --> handle["HandleXxx(IDiscordGuild, IDiscordMember, …)"]
    handle --> allowed{"ExecuteIfAllowedAsync"}
    allowed -->|"IBotState.IgnoreEvents"| drop1["Drop (Debug log)"]
    allowed -->|"guild ≠ BotOptions.ServerId"| drop2["Drop (Debug log)"]
    allowed -->|allowed| scope["Logging scope<br/>event, correlation ID,<br/>guild, channel, user, message"]
    scope --> logic["Handler logic → services"]
    logic -->|exception| err["Log Error<br/>(→ Discord alert)"]
```

Commands use CommandsNext check attributes (`Commands/CommandChecks.cs`) for the server, `IgnoreCommands` and the required roles; a failed check is handled by `CommandEventHandler`, and `BotCommandModule.RunCommandAsync` opens the scope for a command that may run. Jobs get their scope from `BotEventHandler.RunJobAsync`, so a failing job doesn't stop the other jobs.

## Tank list

The tank list comes from two sources. The Wargaming API is the base, but it lacks about 200 tanks, such as the IS-7. BlitzKit completes it. `VehiclesRepository` combines the two, so the rest of the bot sees one list. How a name that a member types is matched to a tank is described in [Weekly event](weekly-event.md#tank-names).

```mermaid
flowchart LR
    callers["Weekly event,<br/>nlbe weekly, tank card,<br/>replays, Hall of Fame"]
    vehicles["VehiclesRepository<br/>combines both sources"]
    wg["Wargaming WotB API"]
    refresh["BlitzKitRefreshService<br/>(every hour)"]
    subgraph bkRepo["BlitzKitRepository"]
        memory["Copy in memory"]
    end
    cache["BlitzKitFileCache"]
    file[("blitzkit-tanks.pb<br/>(content root)")]
    bk["BlitzKit<br/>definitions/tanks.pb"]

    callers --> vehicles
    vehicles -->|"every lookup"| wg
    vehicles -->|"every tank, or one that<br/>Wargaming does not know"| memory
    refresh -->|"RefreshAsync: download when<br/>the copy is a day old"| bkRepo
    bkRepo -->|"1. no copy in memory:<br/>read the file"| cache
    bkRepo -->|"2. no usable file, or<br/>a day old: download"| bk
    bkRepo -->|"save after a download"| cache
    cache <--> file
```

- **Wargaming** is asked on every lookup; its answer is not cached. When it fails, there is no list, also not from BlitzKit alone.
- **BlitzKit** is one file with all tanks. The bot keeps it in memory and on disk, so a lookup only waits for a download when there is no copy at all: on the first start, or when the file is missing or invalid.
- **Combining** (`GetAllAsync`) goes by tank ID. A tank that both know has the data of Wargaming and the short name of BlitzKit, which is the name in the game (`Obj. 140`). Its other names (Wargaming's `Object 140` and BlitzKit's full name) become aliases. When BlitzKit gives two tanks the same name (`Chi-Ha`), they keep Wargaming's names. Of the tanks only BlitzKit knows, test tanks and removed tanks are left out. A lookup by ID (`GetByIdAsync`) gives a tank the same names, and uses BlitzKit's data only when Wargaming does not know the tank.
- **Refreshing** happens in the background, at startup and then every hour, and downloads only when the copy is at least a day old. Lookups keep using the old copy in the meantime. The age survives a restart, because it is the time the file was written.
- **Saving** writes `blitzkit-tanks.pb.tmp` and renames it, so a crash never leaves half a file. The updater leaves both files alone.

| Problem | What the bot does |
|---|---|
| BlitzKit is down and there is a copy | Keeps using the copy, however old, and tries again every hour; one warning per outage |
| BlitzKit is down and there is no copy | Works with the Wargaming list and its names alone and logs a warning; the next lookup tries the download again |
| The download is invalid or has no tanks | Handles it like BlitzKit being down; the copy is not overwritten |
| The saved file is invalid | Logs a warning and downloads a new one |
| The file cannot be written | Logs a warning; the copy in memory still works until a restart |

## Feature switches

`NLBEBot:Features` turns optional functionality on or off. When a feature is disabled, its commands are unregistered at startup, its event handlers and jobs ignore it, and the IDs it needs are not required (`BotOptions.Validate`).

```mermaid
flowchart LR
    f["FeaturesOptions"] --> p["Polls"] & r["ReactionTools"] & t["Tournaments"] & w["WeeklyEvent"]
    p & r & t & w --> c["Commands unregistered<br/>when disabled"]
    t --> th["Tournament sign-up<br/>reactions ignored"]
    w --> wj["AnnounceWeeklyWinnerJob<br/>skips"]
```

## Logging and alerts

```mermaid
flowchart LR
    code["ILogger&lt;T&gt;<br/>(handlers, jobs, services,<br/>connections)"] --> console["Console"]
    code --> serilog["Serilog rolling files<br/>logs/nlbe-bot-yyyyMMdd.log<br/>30 days, 50 MB per file"]
    code --> evt["Windows Event Log<br/>(Warning and up)"]
    code --> alertP["DiscordAlertLoggerProvider<br/>(≥ Alerts:MinimumLevel, default Error;<br/>not NLBE_Bot.Logging, not while sending)"]
    alertP --> queue["AlertQueue"]
    queue --> alertSvc["DiscordAlertService"]
    alertSvc --> throttle{"AlertThrottle<br/>MaxAlertsPerMinute,<br/>duplicates in window"}
    throttle -->|post embed| chan["Alerts channel<br/>(default: BotNotifications)"]
    throttle -->|held back| count["Count reported<br/>in the next alert"]
```

Log levels come from `Logging:LogLevel` and reload while the bot runs.
