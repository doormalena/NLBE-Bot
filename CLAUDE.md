# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Overview

NLBE-Bot is a Discord bot for the NLBE World of Tanks Blitz community server. It is a .NET 10 generic host (`Microsoft.Extensions.Hosting`) that runs as a Windows Service, built on DSharpPlus 4.x (CommandsNext + Interactivity). User-facing bot text (messages, descriptions) is in Dutch; command names are in English, with the former Dutch names kept as aliases (e.g. `nlbe tournament` / `nlbe toernooi`). Permission checks in `BotCommands.HasPermission` and the feature command lists in `Bot` use the English primary name. The command prefix is `Constants.Prefix` (`"nlbe "`).

## Commands

```pwsh
dotnet restore
dotnet build                                   # whole solution (NLBE-Bot.sln)
dotnet test                                    # all test projects
dotnet test NLBE-Bot.Tests                     # one test project
dotnet test --filter "FullyQualifiedName~GuildMemberEventHandlerTests"            # one class
dotnet test --filter "FullyQualifiedName~GuildMemberEventHandlerTests.Register_RegistersAllHandlersAndEvents"  # one test
dotnet run --project NLBE-Bot                  # uses launchSettings -> DOTNET_ENVIRONMENT=Development
```

- `NLBE-Bot.Tests` targets `net10.0-windows7.0`; the other projects target `net10.0`.
- CI (`.github/workflows/dotnet.yml`) builds with `--no-incremental`, runs tests under `dotnet-coverage`, and reports to SonarCloud (project key `NLBE-Bot`).
- The SonarCloud quality gate blocks a PR. Changed code must have test coverage above 80%, at most 3% duplicated lines, and an A rating for security and reliability (no new vulnerabilities or bugs, however minor). Test projects and the scripts in `tools/` are excluded from coverage. Third-party GitHub Actions must be pinned to a full commit SHA (with the tag in a comment), or they count as a vulnerability. Check a PR's gate with `curl -s "https://sonarcloud.io/api/qualitygates/project_status?projectKey=NLBE-Bot&pullRequest=<n>"` and its issues with `.../api/issues/search?componentKeys=NLBE-Bot&pullRequest=<n>&resolved=false`.
- Versioning: GitVersion (`GitVersion.yml`) calculates the version in CI from the latest tag (e.g. `v2.12`) and Conventional Commit messages (`feat!:`/`BREAKING CHANGE:` → major, `feat:` → minor, `fix:`/`perf:` → patch) and passes it to `dotnet build`. Don't put a `<Version>` in the csproj; local builds report `1.0.0`. `.github/workflows/release.yml` builds the win-x64 package on every push to `main` (and on PRs, as a check); it tags every push to `main` `v<MajorMinorPatch>` (so every merge gets its own version), and after approval in the `release` environment it creates the GitHub release for that tag. `Constants.Version` shows the informational version.
- Configuration secrets (`NLBEBot:DiscordToken`, `NLBEBot:WotbApi:ApplicationId`, `NLBEBot:ServerId`, channel/role IDs) come from user secrets or `appsettings.{Environment}.json`. Environment variables (`NLBEBot__ServerId`) and command-line arguments (`--NLBEBot:ServerId=...`) override all of them. `BotOptions` is validated with data annotations on startup, so missing required values fail fast.

## Solution layout

- **NLBE-Bot** – the bot (host, services, event handlers, jobs, commands).
- **WorldOfTanksBlitzApi** – client library for the Wargaming WotB API (`WotbConnection`), WotInspector (`WotInspectorConnection`), Blitzstars (`BlitzstarsConnection`) and BlitzKit (`BlitzKitConnection`), exposed through repositories (`AccountsRepository`, `ClansRepository`, `VehiclesRepository`, `MapsRepository`, `BattleRepository`, `AchievementsRepository`, `TournamentsRepository`, `BlitzstarsRepository`, `BlitzKitRepository`). `VehiclesRepository.GetByIdAsync` falls back to the BlitzKit tank definitions (a protobuf file read by `Tools/BlitzKitTankDefinitionsReader`, cached for a day) for tanks the Wargaming encyclopedia returns null for, such as the Lion. Responses are parsed with `System.Text.Json` into the models in `Models/` (`[JsonPropertyName]`, Unix timestamps as UTC `DateTime` via `UnixTimestampConverter`). Map and achievement mapping data are embedded resources under `Resources/`. The map images are in `Resources/MapImages` (256 px, named after the map key; `Maps.json` links each map to its image in `image`) but are not embedded: Discord needs a URL for a thumbnail, so `MapService` links to them on GitHub (`NLBEBot:MapImages:BaseUri`). All Wargaming calls go through `IWotbConnection`, which adds the application ID and retries on rate limits; calls to the other sites go through their connection too, which share `Tools/HttpGetRequest` for logging and errors. Don't create an `HttpClient` or build API URLs in the bot.
- **NLBE-Bot.Tests**, **WorldOfTanksBlitzApi.Tests** – MSTest (`MSTest.Sdk`) + NSubstitute + RichardSzalay.MockHttp. Tests run in parallel at method level (`MSTestSettings.cs`).

Both library projects declare `InternalsVisibleTo` for their test projects (WorldOfTanksBlitzApi also exposes internals to `NLBE-Bot.Tests`), so most types are `internal`.

## Architecture

Diagrams of this architecture are in [docs/architecture.md](docs/architecture.md); the member flows (join, rules, leave, daily nickname check) are in [docs/user-management.md](docs/user-management.md).

**Startup** – `Program.CreateHostBuilder` wires everything via DI (all services are singletons; HTTP-using services are registered with `AddHttpClient`). `IBotState` is loaded synchronously from `botstate.json` in the content root (next to the app, not the working directory, which is System32 for a Windows Service). `Bot` is the `BackgroundService`: it registers `BotCommands` with CommandsNext, calls `IBotEventHandlers.Register(client, botState)`, then connects to Discord.

**Discord abstraction layer** – DSharpPlus concrete types are hard to mock, so the code depends on interfaces in `Interfaces/DiscordInterfaces.cs` (`IDiscordClient`, `IDiscordGuild`, `IDiscordMember`, `IDiscordChannel`, `IDiscordMessage`, …) implemented by thin wrappers in `Models/DiscordWrappers.cs` (`DiscordClientWrapper`, `DiscordGuildWrapper`, …). New code should take/return these interfaces, not raw DSharpPlus entities; extend the interface + wrapper when a new Discord member is needed.

**Event handlers** (`EventHandlers/`) – `BotEventHandler` is the root; its `Register` delegates to `CommandEventHandler`, `GuildMemberEventHandler` and `MessageEventHandler`. All derive from `EventHandlerBase`, whose `ExecuteIfAllowedAsync` drops events when `IBotState.IgnoreEvents` is set or the guild is not `BotOptions.ServerId`. Pattern used throughout: a private `OnXxx(DiscordClient, XxxEventArgs)` subscribed to the client wraps the DSharpPlus args into wrapper types and calls an `internal HandleXxx(...)` method taking interfaces — tests call `HandleXxx` directly.

**Jobs** – periodic work (`Jobs/VerifyServerNicknamesJob`, `Jobs/AnnounceWeeklyWinnerJob`) implements `IJob<T>.Execute(guild, now)` and is triggered from `BotEventHandler.HandleHeartbeated` on Discord heartbeats (the first heartbeat is skipped). `now` is passed in for testability; jobs decide themselves whether it is time to run.

**Catching up** – Discord does not keep events while the bot is offline. `BotEventHandler.HandleGuildAvailable` (on startup and after a reconnect with a new session) runs `GuildMemberEventHandler.CatchUpRegistrations`, `MessageEventHandler.CatchUpRulesAcceptances` and `CatchUpUploads` in the background. Registrations it resumes are not awaited (they wait days for an answer); `IBotState` keeps the members waiting for a moderator and the last upload check.

**Feature switches** – `NLBEBot:Features` (`FeaturesOptions`) turns optional functionality on or off; `Polls`, `ReactionTools`, `Tournaments` and `WeeklyEvent` all default to `false`. A disabled feature is checked in its event handlers and jobs, and its commands are unregistered at startup (`Bot.PollCommands`, `Bot.ReactionToolCommands`, `Bot.TournamentCommands`, `Bot.WeeklyEventCommands`). Rules acceptance must never depend on the tournament channel.

**Configuration validation** – Discord IDs use `[RequiredId]` (not `[Required]`, which always passes for a `ulong` bound to 0), and nested option objects need `[ValidateObjectMembers]` to be validated at all. IDs only needed by a feature are optional and checked in `BotOptions.Validate` (`IValidatableObject`) when that feature is enabled. Role IDs and the bot's own user ID (`BotUserId`) come from configuration — don't hard-code Discord IDs in `Constants`.

**Services** (`Services/`) – domain logic behind interfaces in `Interfaces/` (channels, users, messages, maps, replays, hall of fame, tournaments, weekly events, clans, Blitzstars). `BotCommands` holds the CommandsNext commands and delegates to these services. `BotState` persists runtime flags (`IgnoreCommands`, `IgnoreEvents`, weekly event winner, etc.) to JSON with auto-save.

**Replays** – a posted replay is untrusted input. `AttachmentService` refuses it (`ReplayRefusedException`, with a Dutch message the caller posts) when it is larger than `NLBEBot:Replays:MaxSizeInBytes`, not a zip archive, or when the member posted too many (`MaxPerMemberPerMinute`) or too many wait to be read (`MaxConcurrentReads`); the download is limited in size and time, the WotInspector upload in time. Text from a replay (player name, title) is shown through `EscapeUserText` (markdown escaped, no mentions) and logged through `ReplayFile.CleanText`; file names through `ReplayFile.CleanFileName`.

**Logging** – Microsoft.Extensions.Logging, with three providers set up in `Program.ConfigureLogging`: the console, Serilog rolling files (`logs\nlbe-bot-yyyyMMdd.log` in the content root, kept for 30 days, a new file every 50 MB) and the Windows Event Log (Warning and up). Levels come from `Logging:LogLevel` and reload while the bot runs, so a single area (e.g. `NLBE_Bot.Services.HallOfFameService`) can be switched to `Debug` without a restart. Every event, command and job runs inside a scope from `LoggingScopes.BeginInteractionScope` (event name, correlation ID, guild/channel/user/message IDs). Its keys start with `Scope.` (`Scope.MessageId`, `Scope.Username`, …): Serilog writes a scope value over a message value with the same name, and a placeholder cannot contain a dot, so `{MessageId}` in a message always shows the message's own value. For events the scope comes from `EventHandlerBase.ExecuteIfAllowedAsync`, for commands from `BotCommands.ExecuteIfAllowedAsync`, and for jobs from `BotEventHandler.RunJobAsync`. Those scopes also log why something was ignored or denied, and catch unhandled errors. `WotbConnection`, `WotInspectorConnection` and `BlitzstarsConnection` log each call at `Debug` (endpoint and timing, never the application ID), server errors and rejected requests at `Warning`, and a refused application ID or IP address at `Error`.

**Discord alerts** – `Logging/DiscordAlertLoggerProvider` is a fourth logging provider. It queues log entries at or above `NLBEBot:Alerts:MinimumLevel` (default `Error`) into `AlertQueue`, never calling Discord itself. `DiscordAlertService` (a hosted service) waits until the bot is connected and then posts them as embeds in `Alerts:ChannelId` (0 = the BotTest channel). Each embed includes the event and correlation ID from the scope. `AlertThrottle` limits posting to `MaxAlertsPerMinute` and drops duplicates within `DuplicateWindowInMinutes`, reporting how many were held back. Loop protection: nothing is alerted from the `NLBE_Bot.Logging` namespace or while an alert is being posted (`AlertQueue.IsSending`). DSharpPlus rate-limit hits (`LoggerEvents.RatelimitHit`) and closed connections (`LoggerEvents.ConnectionClose`) are logged as errors but recovered by DSharpPlus itself (retry, reconnect), so they are not alerted. `BotEventHandler.HandleSocketClosed` logs a close at `Warning` when DSharpPlus reconnects (codes below 4001 or from 5000) and at `Error` when it does not (e.g. 4004, 4014). The settings reload while the bot runs.

## Conventions

- Logging: log the outcome of every user-visible flow at `Information` (what happened and to whom); disabled features, ignored events and intermediate steps go at `Debug`; problems the bot recovers from at `Warning`; failures at `Error`, always with the exception. Never swallow an exception without logging it. Use message templates with named placeholders, never interpolated strings or `ex.Message` as the template. Write log text in English, even though the bot's messages are Dutch. Don't log secrets: strip query strings (the application ID) from URLs.

- `.editorconfig` is strict and many IDE rules are set to `error`: tabs for indentation (spaces for md/yml), LF line endings, explicit accessibility modifiers, no `this.` qualification, predefined type keywords, readonly fields, file-scoped namespaces with `using` directives placed *inside/after* the namespace declaration.
- Constructors use primary-constructor syntax with `?? throw new ArgumentNullException(nameof(x))` guards assigned to `_camelCase` readonly fields; nullable reference types are enabled.
- Tests follow `Method_ExpectedBehavior_WhenCondition` naming with `// Arrange.` / `// Act.` / `// Assert.` comments, and verify logging through NSubstitute logger mocks.
- Commit messages use Conventional Commit prefixes (`feat:`, `fix:`, `test:`, `refactor:`, `chore:`, `docs:`).
