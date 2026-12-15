namespace NLBE_Bot.Tests.EventHandlers;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NLBE_Bot.Helpers;
using NLBE_Bot.Configuration;
using NLBE_Bot.EventHandlers;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Jobs;
using NSubstitute;
using System;

[TestClass]
public class BotEventHandlerTests
{
	private IOptions<BotOptions>? _optionsMock;
	private ICommandEventHandler? _commandHandlerMock;
	private IGuildMemberEventHandler? _guildMemberHandlerMock;
	private IMessageEventHandler? _messageHandlerMock;
	private IVerifyServerNicknamesJob? _verifyServerNicknamesJobMock;
	private IAnnounceWeeklyWinnerJob? _announceWeeklyWinnerJobMock;
	private IPermissionCheckService? _permissionCheckServiceMock;
	private IDiscordConnectionState? _connectionStateMock;
	private ILogger<BotEventHandler>? _loggerMock;
	private IBotState? _botStateMock;
	private IDiscordClient? _discordClientMock;
	private ICommandsNextExtension? _commandsNextMock;
	private IDiscordGuild? _guildMock;
	private BotEventHandler? _handler;

	[TestInitialize]
	public void Setup()
	{
		_optionsMock = Substitute.For<IOptions<BotOptions>>();
		_optionsMock.Value.Returns(new BotOptions()
		{
			ChannelIds = new()
			{
				BotTest = 1234
			},
			ServerId = 1000000
		});

		_commandHandlerMock = Substitute.For<ICommandEventHandler>();
		_guildMemberHandlerMock = Substitute.For<IGuildMemberEventHandler>();
		_messageHandlerMock = Substitute.For<IMessageEventHandler>();
		_verifyServerNicknamesJobMock = Substitute.For<IVerifyServerNicknamesJob>();
		_announceWeeklyWinnerJobMock = Substitute.For<IAnnounceWeeklyWinnerJob>();
		_permissionCheckServiceMock = Substitute.For<IPermissionCheckService>();
		_connectionStateMock = Substitute.For<IDiscordConnectionState>();
		_loggerMock = Substitute.For<ILogger<BotEventHandler>>();
		_botStateMock = Substitute.For<IBotState>();
		_discordClientMock = Substitute.For<IDiscordClient>();
		_commandsNextMock = Substitute.For<ICommandsNextExtension>();
		_guildMock = Substitute.For<IDiscordGuild>();

		_discordClientMock.GetGuildAsync(_optionsMock.Value.ServerId).Returns(_guildMock);
		_discordClientMock.GetCommandsNext().Returns(_commandsNextMock);

		_handler = new(_commandHandlerMock, _guildMemberHandlerMock, _messageHandlerMock, _verifyServerNicknamesJobMock, _announceWeeklyWinnerJobMock, _permissionCheckServiceMock, _connectionStateMock, _loggerMock, _optionsMock);
	}

	[TestMethod]
	public void Register_RegistersAllHandlersAndEvents()
	{
		// Act.
		_handler!.Register(_discordClientMock!, _botStateMock!);

		// Assert.
		_commandHandlerMock!.Received(1).Register(_commandsNextMock!);
		_guildMemberHandlerMock!.Received(1).Register(_discordClientMock!, _botStateMock!);
		_messageHandlerMock!.Received(1).Register(_discordClientMock!, _botStateMock!);
	}

	[TestMethod]
	public void HandleClientErrored_CallsErrorHandler_WithCorrectArguments()
	{
		// Arrange.
		string eventName = "TestEvent";
		Exception exception = new("Test exception");

		// Act.
		_handler!.HandleClientErrored(eventName, exception);

		// Assert.
		_loggerMock!.Received().Log(
				LogLevel.Error,
				Arg.Any<EventId>(),
				Arg.Is<object>(v => v!.ToString()!.Contains(eventName)),
				exception,
				Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task HandleReady_LeavesNonWhitelistedGuilds_AndLogs()
	{
		// Arrange.
		IDiscordGuild guild1 = Substitute.For<IDiscordGuild>();
		guild1.Id.Returns(1234UL);
		IDiscordGuild guild2 = Substitute.For<IDiscordGuild>();
		guild2.Id.Returns(1000000UL);

		Dictionary<ulong, IDiscordGuild> guilds = new()
		{
			{ 1234UL, guild1 },
			{ 1000000UL, guild2 },
		};

		_discordClientMock!.Guilds.Returns(guilds);

		// Act.
		await _handler!.HandleReady(_discordClientMock);

		// Assert.
		await guild1.Received(1).LeaveAsync();
		await guild2.DidNotReceive().LeaveAsync();
		_loggerMock!.Received(1).Log(
			LogLevel.Information,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains("Left guild 1234.")),
			null,
			Arg.Any<Func<object, Exception?, string>>()
		);
		_loggerMock!.Received(1).Log(
			LogLevel.Information,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains("is ready to process events")),
			null,
			Arg.Any<Func<object, Exception?, string>>()
		);
	}

	[TestMethod]
	public async Task HandleReady_LogsError_WhenExceptionThrown()
	{
		// Arrange.
		IDiscordClient faultyClient = Substitute.For<IDiscordClient>();
		Exception ex = new("Test exception");
		faultyClient.Guilds.Returns(x => { throw ex; });

		// Act.
		await _handler!.HandleReady(faultyClient);

		// Assert.
		_loggerMock!.Received().Log(
				LogLevel.Error,
				Arg.Any<EventId>(),
				Arg.Is<object>(v => v!.ToString()!.Contains("Could not leave non-whitelisted guilds.")),
				ex,
				Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task HandleReady_LeavesNoGuild_WhenTheConfiguredServerIsMissing()
	{
		// Arrange.
		IDiscordGuild guild = Substitute.For<IDiscordGuild>();
		_discordClientMock!.Guilds.Returns(new Dictionary<ulong, IDiscordGuild>() { { 1234UL, guild } });

		// Act.
		await _handler!.HandleReady(_discordClientMock);

		// Assert.
		await guild.DidNotReceive().LeaveAsync();
		_loggerMock!.Received(1).Log(
				LogLevel.Error,
				Arg.Any<EventId>(),
				Arg.Is<object>(v => v!.ToString()!.Contains("is not one of the 1 guild(s)")),
				null,
				Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task HandleReady_LogsError_WhenBotUserIdDiffersFromTheCurrentUser()
	{
		// Arrange.
		IDiscordUser currentUser = Substitute.For<IDiscordUser>();
		currentUser.Id.Returns(42UL);
		_discordClientMock!.CurrentUser.Returns(currentUser);
		_discordClientMock.Guilds.Returns(new Dictionary<ulong, IDiscordGuild>());

		// Act.
		await _handler!.HandleReady(_discordClientMock);

		// Assert.
		_loggerMock!.Received(1).Log(
				LogLevel.Error,
				Arg.Any<EventId>(),
				Arg.Is<object>(v => v!.ToString()!.Contains("logged in as user 42")),
				null,
				Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task HandleReady_DoesNotLogBotUserIdError_WhenBotUserIdMatches()
	{
		// Arrange.
		IDiscordUser currentUser = Substitute.For<IDiscordUser>();
		currentUser.Id.Returns(0UL); // BotUserId is not set in the options.
		_discordClientMock!.CurrentUser.Returns(currentUser);
		_discordClientMock.Guilds.Returns(new Dictionary<ulong, IDiscordGuild>() { { 1000000UL, _guildMock! } });

		// Act.
		await _handler!.HandleReady(_discordClientMock);

		// Assert.
		_loggerMock!.DidNotReceive().Log(
				LogLevel.Error,
				Arg.Any<EventId>(),
				Arg.Any<object>(),
				Arg.Any<Exception?>(),
				Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public void HandleGuildDownloadCompleted_ChecksPermissions_OfTheConfiguredServer()
	{
		// Arrange.
		_discordClientMock!.Guilds.Returns(new Dictionary<ulong, IDiscordGuild>() { { 1000000UL, _guildMock! } });

		// Act.
		_handler!.HandleGuildDownloadCompleted(_discordClientMock);

		// Assert.
		_permissionCheckServiceMock!.Received(1).Check(_guildMock!);
	}

	[TestMethod]
	public void HandleGuildDownloadCompleted_SkipsTheCheck_WhenTheConfiguredServerIsMissing()
	{
		// Arrange.
		_discordClientMock!.Guilds.Returns(new Dictionary<ulong, IDiscordGuild>());

		// Act.
		_handler!.HandleGuildDownloadCompleted(_discordClientMock);

		// Assert.
		_permissionCheckServiceMock!.DidNotReceiveWithAnyArgs().Check(default!);
	}

	[TestMethod]
	public void HandleGuildDownloadCompleted_LogsError_WhenTheCheckFails()
	{
		// Arrange.
		_discordClientMock!.Guilds.Returns(new Dictionary<ulong, IDiscordGuild>() { { 1000000UL, _guildMock! } });
		InvalidOperationException exception = new("Test exception");
		_permissionCheckServiceMock!.Check(_guildMock!).Returns(_ => throw exception);

		// Act.
		_handler!.HandleGuildDownloadCompleted(_discordClientMock);

		// Assert.
		_loggerMock!.Received(1).Log(LogLevel.Error, Arg.Any<EventId>(), Arg.Any<object>(), exception, Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task HandleHeartbeated_SkipsFirstHeartbeat()
	{
		// Arrange.
		int ping = 123;
		DateTimeOffset timestamp = DateTimeOffset.Now;
		DateTime now = DateTime.Now;

		// Act.
		await _handler!.HandleHeartbeated(_discordClientMock!, ping, timestamp, now);

		// Assert.
		await _verifyServerNicknamesJobMock!.DidNotReceive().Execute(_guildMock!, Arg.Any<DateTime>());
		await _announceWeeklyWinnerJobMock!.DidNotReceive().Execute(_guildMock!, Arg.Any<DateTime>());
	}

	[TestMethod]
	public async Task HandleHeartbeated_ExecutesJobs_AfterFirstHeartbeat()
	{
		// Arrange.		
		int ping = 123;
		DateTimeOffset timestamp = DateTimeOffset.Now;
		DateTime now = DateTime.Now;

		// Act.
		await _handler!.HandleHeartbeated(_discordClientMock!, ping, timestamp, now); // First call (should skip).
		await _handler!.HandleHeartbeated(_discordClientMock!, ping, timestamp, now); // Second call (should execute jobs).

		// Assert.
		await _verifyServerNicknamesJobMock!.Received(1).Execute(_guildMock!, now);
		await _announceWeeklyWinnerJobMock!.Received(1).Execute(_guildMock!, now);
	}

	[TestMethod]
	public async Task HandleHeartbeated_RunsNextJob_WhenAJobThrows()
	{
		// Arrange.
		DateTime now = DateTime.Now;
		Exception exception = new("job failed");
		_verifyServerNicknamesJobMock!.Execute(_guildMock!, now).Returns(Task.FromException(exception));

		// Act.
		await _handler!.HandleHeartbeated(_discordClientMock!, 1, DateTimeOffset.Now, now); // First call (should skip).
		await _handler!.HandleHeartbeated(_discordClientMock!, 1, DateTimeOffset.Now, now);

		// Assert.
		await _announceWeeklyWinnerJobMock!.Received(1).Execute(_guildMock!, now);
		_loggerMock!.Received(1).Log(
			LogLevel.Error,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains("Job:VerifyServerNicknames failed.")),
			exception,
			Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task HandleHeartbeated_SkipsJobsAndLogsError_WhenGuildCannotBeLoaded()
	{
		// Arrange.
		DateTime now = DateTime.Now;
		Exception exception = new("guild failed");
		_discordClientMock!.GetGuildAsync(_optionsMock!.Value.ServerId).Returns(Task.FromException<IDiscordGuild>(exception));

		// Act.
		await _handler!.HandleHeartbeated(_discordClientMock!, 1, DateTimeOffset.Now, now); // First call (should skip).
		await _handler!.HandleHeartbeated(_discordClientMock!, 1, DateTimeOffset.Now, now);

		// Assert.
		await _verifyServerNicknamesJobMock!.DidNotReceive().Execute(Arg.Any<IDiscordGuild>(), Arg.Any<DateTime>());
		await _announceWeeklyWinnerJobMock!.DidNotReceive().Execute(Arg.Any<IDiscordGuild>(), Arg.Any<DateTime>());
		_loggerMock!.Received(1).Log(
			LogLevel.Error,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains("Could not load guild 1000000; jobs skipped for this heartbeat.")),
			exception,
			Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task HandleHeartbeated_RunsJobsInScope()
	{
		// Arrange.
		DateTime now = DateTime.Now;

		// Act.
		await _handler!.HandleHeartbeated(_discordClientMock!, 1, DateTimeOffset.Now, now); // First call (should skip).
		await _handler!.HandleHeartbeated(_discordClientMock!, 1, DateTimeOffset.Now, now);

		// Assert.
		_loggerMock!.Received(1).BeginScope(Arg.Is<Dictionary<string, object>>(s => (string) s![LoggingScopes.EventKey] == "Job:VerifyServerNicknames"));
		_loggerMock!.Received(1).BeginScope(Arg.Is<Dictionary<string, object>>(s => (string) s![LoggingScopes.EventKey] == "Job:AnnounceWeeklyWinner"));
	}

	[TestMethod]
	public async Task HandleGuildAvailable_CatchesUpOnMissedEvents_OfTheConfiguredServer()
	{
		// Arrange.
		DateTimeOffset now = new(2026, 12, 13, 20, 0, 0, TimeSpan.Zero);
		_guildMock!.Id.Returns(1000000UL); // The configured server.

		// Act.
		await _handler!.HandleGuildAvailable(_discordClientMock!, _guildMock, now);

		// Assert.
		Received.InOrder(() =>
		{
			_guildMemberHandlerMock!.CatchUpRegistrations(_discordClientMock!, _guildMock);
			_messageHandlerMock!.CatchUpRulesAcceptances(_guildMock);
			_messageHandlerMock!.CatchUpUploads(_guildMock, now);
			_messageHandlerMock!.CatchUpTournamentSignUps(_guildMock);
		});
		_loggerMock!.Received(1).Log(
			LogLevel.Information,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains("Catch-up of missed events finished")),
			null,
			Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task HandleGuildAvailable_LogsErrorAndReleasesTheCatchUp_WhenAPartThrows()
	{
		// Arrange.
		_guildMock!.Id.Returns(1000000UL); // The configured server.
		InvalidOperationException exception = new("catch-up failed");
		_messageHandlerMock!.CatchUpRulesAcceptances(_guildMock).Returns(Task.FromException(exception), Task.CompletedTask);

		// Act.
		await _handler!.HandleGuildAvailable(_discordClientMock!, _guildMock, DateTimeOffset.UtcNow);
		await _handler.HandleGuildAvailable(_discordClientMock!, _guildMock, DateTimeOffset.UtcNow);

		// Assert.
		_loggerMock!.Received(1).Log(
			LogLevel.Error,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains("Catch-up of missed events failed")),
			exception,
			Arg.Any<Func<object, Exception?, string>>());
		await _guildMemberHandlerMock!.Received(2).CatchUpRegistrations(_discordClientMock!, _guildMock);
		await _messageHandlerMock.Received(1).CatchUpUploads(_guildMock, Arg.Any<DateTimeOffset>());
	}

	[TestMethod]
	public async Task HandleGuildAvailable_DoesNothing_ForAnotherGuild()
	{
		// Arrange.
		_guildMock!.Id.Returns(1UL);

		// Act.
		await _handler!.HandleGuildAvailable(_discordClientMock!, _guildMock, DateTimeOffset.UtcNow);

		// Assert.
		await _guildMemberHandlerMock!.DidNotReceiveWithAnyArgs().CatchUpRegistrations(default!, default!);
		await _messageHandlerMock!.DidNotReceiveWithAnyArgs().CatchUpUploads(default!, default);
		_loggerMock!.Received(1).Log(
			LogLevel.Debug,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains("Catch-up of missed events skipped for guild 1")),
			null,
			Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task HandleGuildAvailable_SkipsTheCatchUp_WhileTheLastOneIsRunning()
	{
		// Arrange.
		_guildMock!.Id.Returns(1000000UL); // The configured server.
		TaskCompletionSource registrations = new();
		_guildMemberHandlerMock!.CatchUpRegistrations(_discordClientMock!, _guildMock).Returns(registrations.Task);
		Task running = _handler!.HandleGuildAvailable(_discordClientMock!, _guildMock, DateTimeOffset.UtcNow);

		// Act.
		await _handler.HandleGuildAvailable(_discordClientMock!, _guildMock, DateTimeOffset.UtcNow);
		registrations.SetResult();
		await running;
		await _handler.HandleGuildAvailable(_discordClientMock!, _guildMock, DateTimeOffset.UtcNow);

		// Assert.
		await _guildMemberHandlerMock.Received(2).CatchUpRegistrations(_discordClientMock!, _guildMock);
		await _messageHandlerMock!.Received(2).CatchUpUploads(_guildMock, Arg.Any<DateTimeOffset>());
	}

	[TestMethod]
	public void HandleSocketErrored_LogsWarning_WhenTheSocketFails()
	{
		// Arrange.
		Exception exception = new("socket failed");

		// Act.
		_handler!.HandleSocketErrored(exception);

		// Assert.
		_loggerMock!.Received(1).Log(
			LogLevel.Warning,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains("Gateway connection error")),
			exception,
			Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	[DataRow(4000)]
	[DataRow(1001)]
	[DataRow(5000)]
	public async Task HandleSocketClosed_LogsWarning_WhenDSharpPlusReconnects(int closeCode)
	{
		// Act.
		await _handler!.HandleSocketClosed(closeCode, "Closed by test", DateTimeOffset.Now);

		// Assert.
		_loggerMock!.Received(1).Log(
			LogLevel.Warning,
			Arg.Any<EventId>(),
			Arg.Is<object>(v => v!.ToString()!.Contains("DSharpPlus reconnects.")),
			null,
			Arg.Any<Func<object, Exception?, string>>());
		_loggerMock!.DidNotReceive().Log(
			LogLevel.Error,
			Arg.Any<EventId>(),
			Arg.Any<object>(),
			Arg.Any<Exception?>(),
			Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	[DataRow(4004)]
	[DataRow(4014)]
	public async Task HandleSocketClosed_LogsError_WhenDSharpPlusDoesNotReconnect(int closeCode)
	{
		// Act.
		await _handler!.HandleSocketClosed(closeCode, "Closed by test", DateTimeOffset.Now);

		// Assert.
		_loggerMock!.Received(1).Log(
			LogLevel.Error,
			Arg.Any<EventId>(),
			Arg.Is<object>(v => v!.ToString()!.Contains("DSharpPlus does not reconnect")),
			null,
			Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task HandleSocketClosed_MarksTheConnectionAsLost()
	{
		// Arrange.
		DateTimeOffset now = new(2026, 12, 14, 7, 51, 20, TimeSpan.FromHours(1));

		// Act.
		await _handler!.HandleSocketClosed(4000, string.Empty, now);

		// Assert.
		_connectionStateMock!.Received(1).SetDisconnected(now);
	}

	[TestMethod]
	public void HandleConnected_MarksTheConnectionAsUp()
	{
		// Arrange.
		DateTimeOffset now = new(2026, 12, 14, 7, 51, 50, TimeSpan.FromHours(1));

		// Act.
		_handler!.HandleConnected(now);

		// Assert.
		_connectionStateMock!.Received(1).SetConnected(now);
	}

	[TestMethod]
	public async Task HandleSocketClosed_NormalClosure()
	{
		// Act.
		await _handler!.HandleSocketClosed(1000, "Closed by test", DateTimeOffset.Now);

		// Assert.
		_loggerMock!.Received(1).Log(
			LogLevel.Information,
			Arg.Any<EventId>(),
			Arg.Is<object>(v => v!.ToString()!.Contains("Socket closed normally.")),
			null,
			Arg.Any<Func<object, Exception?, string>>()
		);
	}

	[TestMethod]
	public void Register_ThrowsArgumentNullException_WhenAnyParameterIsNull()
	{
		// Act & Assert.
		Assert.ThrowsExactly<ArgumentNullException>(() => _handler!.Register(null!, _botStateMock!));
		Assert.ThrowsExactly<ArgumentNullException>(() => _handler!.Register(_discordClientMock!, null!));
	}

	[TestMethod]
	public void Constructor_ThrowsArgumentNullException_WhenAnyDependencyIsNull()
	{
		// Act & Assert.
		Assert.ThrowsExactly<ArgumentNullException>(() =>
			  new BotEventHandler(null!, _guildMemberHandlerMock!, _messageHandlerMock!, _verifyServerNicknamesJobMock!, _announceWeeklyWinnerJobMock!, _permissionCheckServiceMock!, _connectionStateMock!, _loggerMock!, _optionsMock!));
		Assert.ThrowsExactly<ArgumentNullException>(() =>
			new BotEventHandler(_commandHandlerMock!, null!, _messageHandlerMock!, _verifyServerNicknamesJobMock!, _announceWeeklyWinnerJobMock!, _permissionCheckServiceMock!, _connectionStateMock!, _loggerMock!, _optionsMock!));
		Assert.ThrowsExactly<ArgumentNullException>(() =>
			new BotEventHandler(_commandHandlerMock!, _guildMemberHandlerMock!, null!, _verifyServerNicknamesJobMock!, _announceWeeklyWinnerJobMock!, _permissionCheckServiceMock!, _connectionStateMock!, _loggerMock!, _optionsMock!));
		Assert.ThrowsExactly<ArgumentNullException>(() =>
			new BotEventHandler(_commandHandlerMock!, _guildMemberHandlerMock!, _messageHandlerMock!, null!, _announceWeeklyWinnerJobMock!, _permissionCheckServiceMock!, _connectionStateMock!, _loggerMock!, _optionsMock!));
		Assert.ThrowsExactly<ArgumentNullException>(() =>
			new BotEventHandler(_commandHandlerMock!, _guildMemberHandlerMock!, _messageHandlerMock!, _verifyServerNicknamesJobMock!, null!, _permissionCheckServiceMock!, _connectionStateMock!, _loggerMock!, _optionsMock!));
		Assert.ThrowsExactly<ArgumentNullException>(() =>
			new BotEventHandler(_commandHandlerMock!, _guildMemberHandlerMock!, _messageHandlerMock!, _verifyServerNicknamesJobMock!, _announceWeeklyWinnerJobMock!, _permissionCheckServiceMock!, null!, _loggerMock!, _optionsMock!));
		Assert.ThrowsExactly<ArgumentNullException>(() =>
			new BotEventHandler(_commandHandlerMock!, _guildMemberHandlerMock!, _messageHandlerMock!, _verifyServerNicknamesJobMock!, _announceWeeklyWinnerJobMock!, _permissionCheckServiceMock!, _connectionStateMock!, null!, _optionsMock!));
		Assert.ThrowsExactly<ArgumentNullException>(() =>
			new BotEventHandler(_commandHandlerMock!, _guildMemberHandlerMock!, _messageHandlerMock!, _verifyServerNicknamesJobMock!, _announceWeeklyWinnerJobMock!, _permissionCheckServiceMock!, _connectionStateMock!, _loggerMock!, null!));
	}
}
