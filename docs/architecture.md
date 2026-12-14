# Architecture

This document describes the architecture of NLBE-Bot as it is built today. For coding conventions and more detail, see [CLAUDE.md](../CLAUDE.md). For the member flows (join, rules, leave, daily nickname check), see [User management](user-management.md). For the weekly event (scores, winner, choosing the next tank), see [Weekly event](weekly-event.md). For replays and the Hall of Fame, see [Replays and Hall of Fame](replays-and-hall-of-fame.md). For coding conventions and more detail, see [CLAUDE.md](../CLAUDE.md). For the member flows (join, rules, leave, daily nickname check), see [User management](user-management.md). For tournaments, polls and reaction tools, see [Tournaments, polls and reaction tools](tournaments-and-polls.md).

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
    state[("botstate.json")]
    logs[("Log files<br/>+ Windows Event Log")]

    members <--> discord
    discord <-->|events, commands,<br/>messages, roles| bot
    bot -->|players, clans, tanks,<br/>maps, tournaments| wg
    bot -->|upload replays| wi
    bot -->|statistics| bs
    bot -->|tank definitions| bk
    discord -.->|map thumbnail URLs| gh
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

The bot is a generic host. Every service is a singleton that is wired in `Program.CreateHostBuilder`. Discord events and commands go through the event handlers and `BotCommands`. Periodic work runs as jobs. Both delegate to services, which reach Discord through the wrapper interfaces and the Wargaming and community sites through the repositories.

```mermaid
flowchart TB
    subgraph host["Host (Program)"]
        botSvc["Bot<br/>(BackgroundService)"]
        alertSvc["DiscordAlertService<br/>(hosted service)"]
    end

    subgraph entry["Entry points"]
        root["BotEventHandler"]
        cmdH["CommandEventHandler"]
        memberH["GuildMemberEventHandler"]
        msgH["MessageEventHandler"]
        cmds["BotCommands<br/>(CommandsNext)"]
        base["EventHandlerBase<br/>ExecuteIfAllowedAsync"]
    end

    subgraph jobs["Jobs (on heartbeat)"]
        nickJob["VerifyServerNicknamesJob"]
        weeklyJob["AnnounceWeeklyWinnerJob"]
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
    root -->|heartbeat| nickJob & weeklyJob

    cmds --> services
    memberH & msgH --> services
    jobs --> services
    memberH & nickJob --> repos
    services --> repos
    services --> ifaces
    entry --> ifaces
    ifaces --- wrappers --> dsp

    repos --> conns --> http

    entry -.-> state & opts
    jobs -.-> state
    alertSvc -.-> logging
```

| Layer | Responsibility | Location |
|---|---|---|
| Host | Configuration, dependency injection, logging and the Windows Service lifetime | `Program.cs`, `Services/Bot.cs` |
| Event handlers | Turn DSharpPlus events into calls with interfaces, then apply the guild and ignore checks | `EventHandlers/` |
| Commands | The `nlbe …` commands and their permission checks | `Services/BotCommands.cs` |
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
    Bot->>CN: RegisterCommands<BotCommands>()
    Bot->>CN: UnregisterDisabledCommands (Polls, ReactionTools,<br/>Tournaments, WeeklyEvent)
    Bot->>EH: Register(client, botState)
    EH->>EH: Command, guild member and message handlers subscribe
    Bot->>D: ConnectAsync(activity, Online)
    D-->>EH: GuildDownloadCompleted (check channels, roles, permissions)
    loop every heartbeat
        D-->>EH: Heartbeated (the first one is skipped)
        EH->>EH: RunJobAsync(VerifyServerNicknames, AnnounceWeeklyWinner)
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

Commands use CommandsNext check attributes (`Commands/CommandChecks.cs`) for the server, `IgnoreCommands` and the required roles; a failed check is handled by `CommandEventHandler`, and `BotCommands.RunCommandAsync` opens the scope for a command that may run. Jobs get their scope from `BotEventHandler.RunJobAsync`, so a failing job doesn't stop the other jobs.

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
    throttle -->|post embed| chan["Alerts channel<br/>(default: BotTest)"]
    throttle -->|held back| count["Count reported<br/>in the next alert"]
```

Log levels come from `Logging:LogLevel` and reload while the bot runs.
