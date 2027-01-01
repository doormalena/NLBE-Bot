namespace NLBE_Bot;

using DSharpPlus;
using DSharpPlus.Interactivity;
using DSharpPlus.Interactivity.Extensions;
using DSharpPlus.Net.WebSocket;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.EventLog;
using Microsoft.Extensions.Options;
using NLBE_Bot.Commands;
using NLBE_Bot.Configuration;
using NLBE_Bot.EventHandlers;
using NLBE_Bot.Helpers;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Jobs;
using NLBE_Bot.Logging;
using NLBE_Bot.Models;
using NLBE_Bot.Services;
using Serilog;
using Serilog.Extensions.Logging;
using Serilog.Formatting.Display;
using System;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Runtime.Versioning;
using System.Threading.Tasks;
using WorldOfTanksBlitzApi;
using WorldOfTanksBlitzApi.Interfaces;
using WorldOfTanksBlitzApi.Repositories;
using WorldOfTanksBlitzApi.Tools;

public static class Program
{
	internal const string LogDirectory = "logs";

	[ExcludeFromCodeCoverage(Justification = "Entry point; Run is tested.")]
	public static int Main(string[] args)
	{
		return Run(() => CreateHostBuilder(args).Build(), AppContext.BaseDirectory);
	}

	/// <summary>
	/// Builds and runs the host. A failure to build or start it is written to the log file, because the host's own logging
	/// may not exist yet.
	/// </summary>
	/// <returns>The exit code: 0 when the host stopped normally, 1 after a failure (so a Windows service stop counts as failed).</returns>
	internal static int Run(Func<IHost> buildHost, string logRootPath)
	{
		try
		{
			using IHost host = buildHost();
			host.Run();
			return 0;
		}
		catch (Exception ex)
		{
			using Serilog.Core.Logger fileLogger = CreateFileLogger(logRootPath);
			fileLogger.Fatal(ex, "NLBE Bot stopped because of an unrecoverable error.");
			return 1;
		}
	}

	[SupportedOSPlatform("windows")]
	private static void AddSafeEventLog(ILoggingBuilder logging)
	{
		logging.Services.AddSingleton<ILoggerProvider>(provider =>
		{
			Serilog.Core.Logger fileLogger = provider.GetRequiredService<Serilog.Core.Logger>();
			return new SafeEventLogLoggerProvider(new EventLogLoggerProvider(provider.GetRequiredService<IOptions<EventLogSettings>>()),
				ex => fileLogger.Warning(ex, "Could not write to the Windows Event Log; its entries are dropped until it is available again."));
		});
	}

	internal static IHostBuilder CreateHostBuilder(string[] args)
	{
		return Host.CreateDefaultBuilder(args)
			.UseWindowsService()
			.ConfigureAppConfiguration((hostContext, config) =>
			{
				config.Sources.Clear();
				config.AddJsonFile("appsettings.json", optional: false, reloadOnChange: true);
				config.AddJsonFile($"appsettings.{hostContext.HostingEnvironment.EnvironmentName}.json", optional: true, reloadOnChange: true);
				config.AddUserSecrets(Assembly.GetExecutingAssembly());
				// Last, so they override the files, e.g. NLBEBot__MapImages__BaseUri or --NLBEBot:MapImages:BaseUri=...
				config.AddEnvironmentVariables();
				config.AddCommandLine(args);
			})
			.ConfigureLogging((hostContext, logging) =>
			{
				logging.ClearProviders();
				logging.AddSimpleConsole(options =>
				{
					options.SingleLine = true;
					options.IncludeScopes = true;
					options.TimestampFormat = "HH:mm:ss ";
				});
				// Not AddSerilog: it adds a Trace filter for this provider that overrides every Logging:LogLevel rule, so
				// DSharpPlus Trace (including the gateway login with the bot token) would reach the log files.
				string contentRootPath = hostContext.HostingEnvironment.ContentRootPath;
				// One file logger, also used by the Event Log provider to note that the Event Log is unavailable; the container disposes it.
				logging.Services.AddSingleton(_ => CreateFileLogger(contentRootPath));
				logging.Services.AddSingleton<ILoggerProvider>(provider => new SerilogLoggerProvider(provider.GetRequiredService<Serilog.Core.Logger>()));

				if (OperatingSystem.IsWindows())
				{
					// Not AddEventLog: a failing write (the Event Log service stops before the bot when Windows shuts down) would throw
					// to the code that logged. The wrapper drops the entry and notes the first failure in the log files.
					AddSafeEventLog(logging);
				}

				// Errors are also posted in Discord (see NLBEBot:Alerts); DiscordAlertService does the posting.
				logging.Services.Configure<AlertsOptions>(hostContext.Configuration.GetSection(AlertsOptions.SectionName));
				logging.Services.AddSingleton<AlertQueue>();
				logging.Services.AddSingleton<ILoggerProvider, DiscordAlertLoggerProvider>();
			})
			.ConfigureServices((hostContext, services) =>
			{
				services.AddOptions<BotOptions>().
					Bind(hostContext.Configuration.GetSection("NLBEBot")).
					ValidateDataAnnotations().
					ValidateOnStart();
				services.AddSingleton(provider =>
				{
					return CreateDiscordClient(provider) as IDiscordClient;
				});
				services.AddHttpClient<IWotbConnection, WotbConnection>((client, provider) =>
				{
					return CreateWotbConnection(provider, client);
				});
				services.AddHttpClient<IWotInspectorConnection, WotInspectorConnection>((client, provider) =>
				{
					return CreateWotInspectorConnection(provider, client);
				});
				services.AddHttpClient<IBlitzKitConnection, BlitzKitConnection>((client, provider) =>
				{
					return CreateBlitzKitConnection(provider, client);
				});
				services.AddSingleton<IBotState>(provider =>
				{
					// Store the state next to the application: a Windows service runs with C:\Windows\System32 as working directory.
					string stateFile = Path.Combine(hostContext.HostingEnvironment.ContentRootPath, "botstate.json");
					BotState botState = new(provider.GetRequiredService<ILogger<BotState>>(), stateFile);
					Task.Run(() => botState.LoadAsync()).GetAwaiter().GetResult(); // Synchronously load state at startup.
					return botState;
				});
				services.AddHostedService<Bot>();
				services.AddSingleton<IDiscordConnectionState, DiscordConnectionState>();
				services.AddHostedService<DiscordAlertService>();
				services.AddHostedService<BlitzKitRefreshService>();
				services.AddSingleton<BotServices>();
				services.AddSingleton<WotbLookups>();
				services.AddSingleton<BotRuntime>();
				services.AddSingleton<GeneralCommands>();
				services.AddSingleton<HallOfFameCommands>();
				services.AddSingleton<UserCommands>();
				services.AddSingleton<ClanCommands>();
				services.AddSingleton<DeputyPollCommands>();
				services.AddSingleton<ReactionCommands>();
				services.AddSingleton<TournamentCommands>();
				services.AddSingleton<WeeklyEventCommands>();
				services.AddSingleton<BotJobs>();
				services.AddSingleton<IBotEventHandlers, BotEventHandler>();
				services.AddSingleton<ICatchUpService, CatchUpService>();
				services.AddSingleton<IWeeklyEventService, WeeklyEventService>();
				services.AddSingleton<ITankCardService, TankCardService>();
				services.AddSingleton<ICommandEventHandler, CommandEventHandler>();
				services.AddSingleton<IGuildMemberEventHandler, GuildMemberEventHandler>();
				services.AddSingleton<IMessageEventHandler, MessageEventHandler>();
				services.AddSingleton<IUserService, UserService>();
				services.AddSingleton<IChannelService, ChannelService>();
				services.AddSingleton<IMessageService, MessageService>();
				services.AddSingleton<IMapService, MapService>();
				services.AddSingleton<IReplayService, ReplayService>();
				services.AddSingleton<IHofBackupStore>(provider =>
				{
					// The updater keeps this folder (see tools/deploy).
					string backupFolder = Path.Combine(hostContext.HostingEnvironment.ContentRootPath, "hof-backups");
					return new HofBackupStore(backupFolder, provider.GetRequiredService<ILogger<HofBackupStore>>());
				});
				services.AddSingleton<IHallOfFameService, HallOfFameService>();
				services.AddSingleton<ITournamentService, TournamentService>();
				services.AddSingleton(TimeProvider.System);
				services.AddSingleton<IClanService, ClanService>();
				services.AddSingleton<IClanRoleRequestService, ClanRoleRequestService>();
				services.AddSingleton<IPermissionCheckService, PermissionCheckService>();
				services.AddSingleton<IAnnounceWeeklyWinnerJob, AnnounceWeeklyWinnerJob>();
				services.AddSingleton<IVerifyServerNicknamesJob, VerifyServerNicknamesJob>();
				services.AddSingleton<IReportDeploymentJob, ReportDeploymentJob>();
				services.AddSingleton<IBackUpHallOfFameJob, BackUpHallOfFameJob>();
				services.AddSingleton<IMoveHallOfFameTanksJob, MoveHallOfFameTanksJob>();
				services.AddSingleton<IDeploymentStatusReader>(provider =>
				{
					// Written by the updater next to the application (see tools/deploy), never by the bot.
					string statusFile = Path.Combine(hostContext.HostingEnvironment.ContentRootPath, "deploy-status.json");
					return new DeploymentStatusReader(provider.GetRequiredService<ILogger<DeploymentStatusReader>>(), statusFile);
				});
				services.AddSingleton<IDeployScriptsCheck>(provider =>
				{
					// The scripts of the release package, only to compare them: never run them from here (see the README).
					string scriptsFolder = Path.Combine(hostContext.HostingEnvironment.ContentRootPath, "tools", "deploy");
					return new DeployScriptsCheck(provider.GetRequiredService<ILogger<DeployScriptsCheck>>(), scriptsFolder);
				});
				services.AddSingleton<IDiscordMessageUtils, DiscordMessageUtils>();
				services.AddHttpClient<IPublicIpAddress, PublicIpAddress>();
				services.AddHttpClient<IAttachmentService, AttachmentService>();
				services.AddSingleton<IAccountsRepository, AccountsRepository>();
				services.AddSingleton<IClansRepository, ClansRepository>();
				services.AddSingleton<IBattleRepository, BattleRepository>();
				services.AddSingleton<IBlitzKitCache>(provider =>
				{
					// Next to the state, so a restart does not depend on BlitzKit. The updater keeps the file (see tools/deploy).
					string cacheFile = Path.Combine(hostContext.HostingEnvironment.ContentRootPath, "blitzkit-tanks.pb");
					return new BlitzKitFileCache(cacheFile, provider.GetRequiredService<ILogger<BlitzKitFileCache>>());
				});
				services.AddSingleton<IBlitzKitRepository, BlitzKitRepository>();
				services.AddSingleton<IAchievementsRepository, AchievementsRepository>();
				services.AddSingleton<IMapsRepository, MapsRepository>();
				services.AddSingleton<IVehiclesRepository, VehiclesRepository>();
				services.AddSingleton<ITournamentsRepository, TournamentsRepository>();
				services.AddSingleton<IWotInspectorAchievementMappingProvider, WotInspectorAchievementMappingProvider>();
			});
	}

	/// <summary>
	/// Daily rolling log files next to the app. Which levels are written is decided by the <c>Logging:LogLevel</c>
	/// configuration (reloaded without restart), so the Serilog minimum level is left at its lowest.
	/// </summary>
	internal static Serilog.Core.Logger CreateFileLogger(string contentRootPath)
	{
		return new LoggerConfiguration()
			.MinimumLevel.Verbose()
			.WriteTo.File(
				new IndentedEntryFormatter(new MessageTemplateTextFormatter("{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] {SourceContext}: {Message:lj} {Properties:j}{NewLine}{Exception}")),
				Path.Combine(contentRootPath, LogDirectory, "nlbe-bot-.log"),
				rollingInterval: RollingInterval.Day,
				retainedFileCountLimit: 30,
				fileSizeLimitBytes: 50 * 1024 * 1024,
				rollOnFileSizeLimit: true)
			.CreateLogger();
	}

	private static WotbConnection CreateWotbConnection(IServiceProvider provider, HttpClient client)
	{
		IOptions<BotOptions>? optionsWrapper = provider.GetService<IOptions<BotOptions>>() ?? throw new InvalidOperationException("IOptions<BotOptions> is not registered in the service provider.");
		BotOptions options = optionsWrapper.Value;
		ILogger<WotbConnection> logger = provider.GetRequiredService<ILogger<WotbConnection>>();

		return new WotbConnection(client, logger, options.WotbApi.BaseUri, options.WotbApi.ApplicationId);
	}

	private static WotInspectorConnection CreateWotInspectorConnection(IServiceProvider provider, HttpClient client)
	{
		IOptions<BotOptions>? optionsWrapper = provider.GetService<IOptions<BotOptions>>() ?? throw new InvalidOperationException("IOptions<BotOptions> is not registered in the service provider.");
		BotOptions options = optionsWrapper.Value;
		// WotInspector reads the replay while the upload waits; a slow upload must not hold up the replay handler.
		client.Timeout = TimeSpan.FromSeconds(options.Replays.UploadTimeoutInSeconds);
		ILogger<WotInspectorConnection> logger = provider.GetRequiredService<ILogger<WotInspectorConnection>>();

		return new WotInspectorConnection(client, logger, options.WotInspectorApi.BaseUri);
	}

	private static BlitzKitConnection CreateBlitzKitConnection(IServiceProvider provider, HttpClient client)
	{
		BotOptions options = provider.GetRequiredService<IOptions<BotOptions>>().Value;

		return new BlitzKitConnection(client, provider.GetRequiredService<ILogger<BlitzKitConnection>>(), options.BlitzKitApi.BaseUri);
	}

	private static DiscordClientWrapper CreateDiscordClient(IServiceProvider provider)
	{
		IOptions<BotOptions>? optionsWrapper = provider.GetService<IOptions<BotOptions>>() ?? throw new InvalidOperationException("IOptions<BotOptions> is not registered in the service provider.");
		BotOptions options = optionsWrapper.Value;

		DiscordClient client = new(CreateDiscordConfiguration(options, provider.GetRequiredService<ILoggerFactory>(), provider.GetRequiredService<IDiscordConnectionState>()));
		client.UseInteractivity(new InteractivityConfiguration
		{
			Timeout = TimeSpan.FromSeconds(options.DiscordTimeOutInSeconds)
		});

		return new DiscordClientWrapper(client);
	}

	/// <summary>
	/// Discord normally confirms a close within a second.
	/// </summary>
	private static readonly TimeSpan GatewayCloseTimeout = TimeSpan.FromSeconds(10);

	internal static DiscordConfiguration CreateDiscordConfiguration(BotOptions options, ILoggerFactory loggerFactory, IDiscordConnectionState connectionState)
	{
		// The longest delay keeps a connection that Discord closes again and again under 300 logins a day.
		ReconnectDelay reconnectDelay = new(firstDelay: TimeSpan.FromSeconds(10), longestDelay: TimeSpan.FromMinutes(5));

		return new DiscordConfiguration
		{
			Token = options.DiscordToken,
			TokenType = TokenType.Bot,
			AutoReconnect = true,
			// Without this DSharpPlus stops after 5 failed attempts, leaving the service running but offline after a longer outage.
			ReconnectIndefinitely = true,
			Intents = DiscordIntents.AllUnprivileged | DiscordIntents.MessageContents | DiscordIntents.GuildMembers | DiscordIntents.GuildPresences,
			LoggerFactory = loggerFactory,
			WebSocketClientFactory = proxy => new CloseRecordingWebSocketClient(WebSocketClient.CreateNew(proxy), connectionState, reconnectDelay, loggerFactory.CreateLogger<CloseRecordingWebSocketClient>(), GatewayCloseTimeout),
		};
	}
}

