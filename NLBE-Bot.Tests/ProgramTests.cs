namespace NLBE_Bot.Tests;

using DSharpPlus.Net.WebSocket;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NLBE_Bot.Commands;
using NLBE_Bot.Configuration;
using NLBE_Bot.Helpers;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Logging;
using NLBE_Bot.Models;
using NLBE_Bot.Services;
using NSubstitute;
using Serilog.Extensions.Logging;
using WorldOfTanksBlitzApi.Interfaces;
using WorldOfTanksBlitzApi.Repositories;

[TestClass]
public class ProgramTests
{
	[TestMethod]
	public void CreateDiscordConfiguration_ReconnectsIndefinitely()
	{
		// Arrange.
		BotOptions options = new()
		{
			DiscordToken = "dummy-token"
		};
		ILoggerFactory loggerFactory = Substitute.For<ILoggerFactory>();

		// Act.
		DSharpPlus.DiscordConfiguration config = Program.CreateDiscordConfiguration(options, loggerFactory, Substitute.For<IDiscordConnectionState>());

		// Assert.
		Assert.IsTrue((bool?) GetConfigurationValue(config, nameof(config.AutoReconnect)));
		Assert.IsTrue((bool?) GetConfigurationValue(config, nameof(config.ReconnectIndefinitely)));
		Assert.AreEqual("dummy-token", GetConfigurationValue(config, nameof(config.Token)));
		Assert.AreSame(loggerFactory, GetConfigurationValue(config, nameof(config.LoggerFactory)));
	}

	[TestMethod]
	public void CreateDiscordConfiguration_RecordsTheClosesOfEveryConnection()
	{
		// Arrange.
		BotOptions options = new()
		{
			DiscordToken = "dummy-token"
		};

		// Act.
		DSharpPlus.DiscordConfiguration config = Program.CreateDiscordConfiguration(options, Substitute.For<ILoggerFactory>(), Substitute.For<IDiscordConnectionState>());
		WebSocketClientFactoryDelegate factory = (WebSocketClientFactoryDelegate) GetConfigurationValue(config, nameof(config.WebSocketClientFactory))!;
		using IWebSocketClient first = factory(null!);
		using IWebSocketClient second = factory(null!);

		// Assert.
		Assert.IsInstanceOfType<CloseRecordingWebSocketClient>(first);
		Assert.IsInstanceOfType<CloseRecordingWebSocketClient>(second);
		Assert.AreNotSame(first, second);
	}

	// DSharpPlus only exposes the setters of its configuration.
	private static object? GetConfigurationValue(DSharpPlus.DiscordConfiguration config, string name)
	{
		return typeof(DSharpPlus.DiscordConfiguration).GetProperty(name)!.GetValue(config);
	}

	[TestMethod]
	public void Host_Builds_Services()
	{
		// Arrange.
		IHost host = Program.CreateHostBuilder([])
							.ConfigureServices(services =>
							{
								// Remove the real BotOptions registration.
								ServiceDescriptor? descriptor = services.FirstOrDefault(d => d.ServiceType == typeof(IOptions<BotOptions>));
								if (descriptor != null)
								{
									services.Remove(descriptor);
								}

								// Add a valid BotOptions instance usable during tests.
								services.AddSingleton(Options.Create(new BotOptions
								{
									DiscordToken = "dummy-token",
									RoleIds = new() { Members = 1234567890 },
									WotbApi = new() { ApplicationId = "dummy-appid", BaseUri = "https://apitest.something.test" },
									WotInspectorApi = new() { BaseUri = "https://api.wotinspector.test" },
									BlitzKitApi = new() { BaseUri = "https://api.blitzkit.test" },
									MapImages = new() { BaseUri = "https://raw.githubusercontent.test/maps" }
								}));
							})
							.Build();
		IServiceProvider services = host.Services;

		// Act & Assert.
		IEnumerable<IHostedService> hostedServices = services.GetServices<IHostedService>();
		IHostedService? botHostedService = hostedServices.OfType<Bot>().FirstOrDefault();

		Assert.IsNotNull(services.GetService<IOptions<BotOptions>>());
		Assert.IsNotNull(services.GetService<IDiscordClient>());
		Assert.IsNotNull(services.GetService<IBotState>());
		Assert.IsNotNull(services.GetService<IWotbConnection>());
		Assert.IsNotNull(services.GetService<IWotInspectorConnection>());
		Assert.IsNotNull(botHostedService);
		Assert.IsNotNull(hostedServices.OfType<DiscordAlertService>().FirstOrDefault());
		Assert.IsTrue(services.GetServices<ILoggerProvider>().OfType<DiscordAlertLoggerProvider>().Any());
		Assert.IsNotNull(services.GetService<AlertQueue>());
		Assert.IsNotNull(services.GetService<GeneralCommands>());
		Assert.IsNotNull(services.GetService<HallOfFameCommands>());
		Assert.IsNotNull(services.GetService<UserCommands>());
		Assert.IsNotNull(services.GetService<ClanCommands>());
		Assert.IsNotNull(services.GetService<DeputyPollCommands>());
		Assert.IsNotNull(services.GetService<ReactionCommands>());
		Assert.IsNotNull(services.GetService<TournamentCommands>());
		Assert.IsNotNull(services.GetService<WeeklyEventCommands>());
		Assert.IsNotNull(services.GetService<IBotEventHandlers>());
		Assert.IsNotNull(services.GetService<IWeeklyEventService>());
		Assert.IsNotNull(services.GetService<ICommandEventHandler>());
		Assert.IsNotNull(services.GetService<IGuildMemberEventHandler>());
		Assert.IsNotNull(services.GetService<IMessageEventHandler>());
		Assert.IsNotNull(services.GetService<IUserService>());
		Assert.IsNotNull(services.GetService<IChannelService>());
		Assert.IsNotNull(services.GetService<IMessageService>());
		Assert.IsNotNull(services.GetService<IMapService>());
		Assert.IsNotNull(services.GetService<IReplayService>());
		Assert.IsNotNull(services.GetService<IHallOfFameService>());
		Assert.IsInstanceOfType<HofBackupStore>(services.GetService<IHofBackupStore>());
		Assert.IsNotNull(services.GetService<ITournamentService>());
		Assert.AreSame(TimeProvider.System, services.GetService<TimeProvider>());
		Assert.IsNotNull(services.GetService<IClanService>());
		Assert.IsNotNull(services.GetService<IAnnounceWeeklyWinnerJob>());
		Assert.IsNotNull(services.GetService<IMoveHallOfFameTanksJob>());
		Assert.IsNotNull(services.GetService<IVerifyServerNicknamesJob>());
		Assert.IsNotNull(services.GetService<IDiscordMessageUtils>());
		Assert.IsNotNull(services.GetService<IPublicIpAddress>());
		Assert.IsNotNull(services.GetService<IAttachmentService>());
		Assert.IsNotNull(services.GetService<IAccountsRepository>());
		Assert.IsNotNull(services.GetService<IClansRepository>());
		Assert.IsNotNull(services.GetService<IBattleRepository>());
		Assert.IsNotNull(services.GetService<IBlitzKitRepository>());
		Assert.IsNotNull(services.GetService<IBlitzKitConnection>());
		Assert.IsInstanceOfType<BlitzKitFileCache>(services.GetService<IBlitzKitCache>());
		Assert.IsTrue(services.GetServices<IHostedService>().OfType<BlitzKitRefreshService>().Any());
		Assert.IsNotNull(services.GetService<IAchievementsRepository>());
		Assert.IsNotNull(services.GetService<IMapsRepository>());
		Assert.IsNotNull(services.GetService<IVehiclesRepository>());
		Assert.IsNotNull(services.GetService<ITournamentsRepository>());
		Assert.IsNotNull(services.GetService<IWotInspectorAchievementMappingProvider>());
	}

	[TestMethod]
	public void CreateHostBuilder_LetsTheCommandLineOverrideAppSettings()
	{
		// Act.
		using IHost host = Program.CreateHostBuilder(["--NLBEBot:MapImages:BaseUri=https://command-line.test"]).Build();

		// Assert.
		Assert.AreEqual("https://command-line.test", host.Services.GetRequiredService<IConfiguration>()["NLBEBot:MapImages:BaseUri"]);
	}

	[TestMethod]
	[DoNotParallelize]
	public void CreateHostBuilder_LetsEnvironmentVariablesOverrideAppSettings()
	{
		// Arrange.
		const string variable = "NLBEBot__MapImages__BaseUri";
		Environment.SetEnvironmentVariable(variable, "https://environment.test");

		try
		{
			// Act.
			using IHost host = Program.CreateHostBuilder([]).Build();

			// Assert.
			Assert.AreEqual("https://environment.test", host.Services.GetRequiredService<IConfiguration>()["NLBEBot:MapImages:BaseUri"]);
		}
		finally
		{
			Environment.SetEnvironmentVariable(variable, null);
		}
	}

	[TestMethod]
	public void CreateHostBuilder_AppliesTheLogLevelsToTheLogFiles()
	{
		// Act.
		using IHost host = Program.CreateHostBuilder([]).Build();
		ILoggerFactory loggerFactory = host.Services.GetRequiredService<ILoggerFactory>();
		ILogger discordLogger = loggerFactory.CreateLogger("DSharpPlus.BaseDiscordClient");
		ILogger httpClientLogger = loggerFactory.CreateLogger("System.Net.Http.HttpClient.IWotbConnection.ClientHandler");

		// Assert.
		Assert.IsTrue(host.Services.GetServices<ILoggerProvider>().OfType<SerilogLoggerProvider>().Any());
		Assert.IsFalse(discordLogger.IsEnabled(LogLevel.Trace), "DSharpPlus Trace logs the gateway login, including the bot token.");
		Assert.IsTrue(discordLogger.IsEnabled(LogLevel.Information));
		Assert.IsFalse(httpClientLogger.IsEnabled(LogLevel.Information));
	}

	[TestMethod]
	public void CreateHostBuilder_AddsTheEventLogThroughTheSafeWrapper_OnWindows()
	{
		if (!OperatingSystem.IsWindows())
		{
			Assert.Inconclusive("The Windows Event Log is only added on Windows.");
		}

		// Act.
		using IHost host = Program.CreateHostBuilder([]).Build();
		ILoggerProvider[] providers = [.. host.Services.GetServices<ILoggerProvider>()];

		// Assert.
		Assert.HasCount(1, providers.OfType<SafeEventLogLoggerProvider>());
		Assert.IsFalse(providers.Any(p => p.GetType().Name == "EventLogLoggerProvider"), "A failing Event Log write must not reach the caller.");
	}
	[TestMethod]
	public void Run_LogsFatalErrorToTheLogFileAndReturnsOne_WhenTheHostFails()
	{
		// Arrange.
		string logRoot = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
		InvalidOperationException exception = new("Host could not be built.");

		try
		{
			// Act.
			int exitCode = Program.Run(() => throw exception, logRoot);

			// Assert.
			Assert.AreEqual(1, exitCode);
			string logFile = Directory.GetFiles(Path.Combine(logRoot, Program.LogDirectory), "nlbe-bot-*.log").Single();
			string content = File.ReadAllText(logFile);
			Assert.Contains("[FTL]", content);
			Assert.Contains("NLBE Bot stopped because of an unrecoverable error.", content);
			Assert.Contains("Host could not be built.", content);
		}
		finally
		{
			Directory.Delete(logRoot, true);
		}
	}

	[TestMethod]
	[DataRow("\n")]
	[DataRow("\r")]
	[DataRow("\r\n")]
	public void CreateFileLogger_IndentsFurtherLines_WhenAValueOrExceptionHasLineBreaks(string lineBreak)
	{
		// Arrange.
		string logRoot = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));

		try
		{
			using (SerilogLoggerProvider provider = new(Program.CreateFileLogger(logRoot), dispose: true))
			{
				ILogger logger = provider.CreateLogger("Test");

				// Act.
				logger.LogError(new InvalidOperationException("third" + lineBreak + "fourth"), "Value: {Value}", "first" + lineBreak + "second");
				logger.LogInformation("Next entry.");
			}

			// Assert.
			string logFile = Directory.GetFiles(Path.Combine(logRoot, Program.LogDirectory), "nlbe-bot-*.log").Single();
			string[] lines = File.ReadAllLines(logFile);
			Assert.HasCount(5, lines);
			Assert.EndsWith("[ERR] Test: Value: first", lines[0]);
			Assert.StartsWith("    second", lines[1]);
			Assert.AreEqual("    System.InvalidOperationException: third", lines[2]);
			Assert.AreEqual("    fourth", lines[3]);
			Assert.Contains("[INF] Test: Next entry.", lines[4]);
		}
		finally
		{
			Directory.Delete(logRoot, true);
		}
	}

	[TestMethod]
	public void CreateFileLogger_WritesTheMessageValues_WhenTheScopeHasPropertiesWithTheSameName()
	{
		// Arrange.
		string logRoot = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
		InteractionContext context = new(GuildId: 1, ChannelId: 2, UserId: 3, Username: "commander", MessageId: 4);

		try
		{
			using (SerilogLoggerProvider provider = new(Program.CreateFileLogger(logRoot), dispose: true))
			using (ILoggerFactory loggerFactory = LoggerFactory.Create(builder => builder.AddProvider(provider)))
			{
				ILogger logger = loggerFactory.CreateLogger("Test");

				// Act.
				using (logger.BeginInteractionScope("Command", context, "migratehof"))
				{
					logger.LogInformation("Upload {MessageId} of {Username} by {UserId} in {ChannelId} of {GuildId} for {Command} at {Event} with {CorrelationId}.",
						40UL, "uploader", 30UL, 20UL, 10UL, "check", "restore", "id");
				}
			}

			// Assert.
			string logFile = Directory.GetFiles(Path.Combine(logRoot, Program.LogDirectory), "nlbe-bot-*.log").Single();
			string content = File.ReadAllText(logFile);
			Assert.Contains("Upload 40 of uploader by 30 in 20 of 10 for check at restore with id.", content);
			Assert.Contains("\"Scope.Event\":\"Command\"", content);
			Assert.Contains("\"Scope.MessageId\":4", content);
			Assert.Contains("\"Scope.Username\":\"commander\"", content);
		}
		finally
		{
			Directory.Delete(logRoot, true);
		}
	}
}
