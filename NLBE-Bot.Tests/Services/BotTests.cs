namespace NLBE_Bot.Tests.Services;

using DSharpPlus.CommandsNext;
using DSharpPlus.Entities;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NLBE_Bot.Commands;
using NLBE_Bot.Configuration;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Services;
using NSubstitute;
using System;
using System.Threading;
using System.Threading.Tasks;

[TestClass]
public class BotTests
{
	public TestContext TestContext { get; set; } = null!;

	private IDiscordClient? _discordClientMock;
	private IBotEventHandlers? _eventHandlersMock;
	private ILogger<Bot>? _loggerMock;
	private IPublicIpAddress? _publicIpMock;
	private IServiceProvider? _serviceProviderMock;
	private IBotState? _botStateMock;
	private IOptions<BotOptions>? _options;
	private ICommandsNextExtension? _commandsNextMock;
	private Bot? _bot;

	private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

	[TestInitialize]
	public void Setup()
	{
		_discordClientMock = Substitute.For<IDiscordClient>();
		_eventHandlersMock = Substitute.For<IBotEventHandlers>();
		_loggerMock = Substitute.For<ILogger<Bot>>();
		_publicIpMock = Substitute.For<IPublicIpAddress>();
		_serviceProviderMock = Substitute.For<IServiceProvider>();
		_botStateMock = Substitute.For<IBotState>();

		_publicIpMock!.GetPublicIpAddressAsync().Returns("1.2.3.4");

		_commandsNextMock = Substitute.For<ICommandsNextExtension>();
		_discordClientMock.UseCommandsNext(Arg.Any<CommandsNextConfiguration>()).Returns(_commandsNextMock);
		_discordClientMock.GetCommandsNext().Returns(_commandsNextMock);

		_options = Options.Create(new BotOptions());
		_bot = new(_discordClientMock, _eventHandlersMock, _loggerMock, _publicIpMock, _serviceProviderMock, _botStateMock, _options);
		_bot!.StartedSignal = new TaskCompletionSource<bool>();
	}

	[TestMethod]
	public async Task ExecuteAsync_LogsStartupAndShutdown()
	{
		// Arrange.
		_discordClientMock!.ConnectAsync(Arg.Any<DiscordActivity>(), Arg.Any<UserStatus>())
								.Returns(Task.CompletedTask);

		// Act.
		await StartAndStopBotAsync();

		// Assert.
		_loggerMock!.Received().Log(
			LogLevel.Information,
			Arg.Any<EventId>(),
			Arg.Is<object>(v => v!.ToString()! == $"NLBE Bot {Constants.Version} is starting."),
			null,
			Arg.Any<Func<object, Exception?, string>>());

		_loggerMock!.Received().Log(
			LogLevel.Information,
			Arg.Any<EventId>(),
			Arg.Is<object>(v => v!.ToString()! == "Features: Polls=False, ReactionTools=False, Tournaments=False, WeeklyEvent=False."),
			null,
			Arg.Any<Func<object, Exception?, string>>());

		_loggerMock!.Received().Log(
			LogLevel.Information,
			Arg.Any<EventId>(),
			Arg.Is<object>(v => v!.ToString()!.Contains("NLBE Bot is stopped.") ||
						v!.ToString()!.Contains("NLBE Bot was cancelled gracefully.")),
			Arg.Any<Exception?>(),
			Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task ExecuteAsync_HandlesOperationCanceledException()
	{
		// Arrange.
		_discordClientMock!.ConnectAsync(Arg.Any<DiscordActivity>(), Arg.Any<UserStatus>())
						.Returns(x => throw new OperationCanceledException());

		// Act.
		await _bot!.StartAsync(CancellationToken.None);
		await _bot.StartedSignal!.Task.WaitAsync(Timeout, TestContext.CancellationToken);
		await _bot!.ExecuteTask!.WaitAsync(Timeout, TestContext.CancellationToken); // Completes when ExecuteAsync, including its finally block, has finished.

		// Assert.
		_loggerMock!.Received().Log(
			LogLevel.Debug,
			Arg.Any<EventId>(),
			Arg.Is<object>(v => v!.ToString()!.Contains("NLBE Bot was cancelled gracefully.")),
			Arg.Any<OperationCanceledException>(),
			Arg.Any<Func<object, Exception?, string>>());
		_loggerMock!.Received().Log(
			LogLevel.Information,
			Arg.Any<EventId>(),
			Arg.Is<object>(v => v!.ToString()!.Contains("NLBE Bot is stopped.")),
			null,
			Arg.Any<Func<object, Exception?, string>>());

		await _discordClientMock.Received(1).DisconnectAsync();
		await _botStateMock!.Received(1).SaveAsync();
	}

	[TestMethod]
	public async Task ExecuteAsync_LogsCriticalAndRethrows_WhenUnrecoverableExceptionAndDisconnectFails()
	{
		// Arrange.
		Exception connectException = new("Connect failed");
		_discordClientMock!.ConnectAsync(Arg.Any<DiscordActivity>(), Arg.Any<UserStatus>())
						.Returns(x => throw connectException);
		_discordClientMock!.DisconnectAsync()
						.Returns(x => throw new InvalidOperationException());
		Exception saveException = new IOException("Disk full");
		_botStateMock!.SaveAsync().Returns(x => throw saveException);

		// Act.
		await _bot!.StartAsync(CancellationToken.None);
		await _bot.StartedSignal!.Task.WaitAsync(Timeout, TestContext.CancellationToken);
		// Completes when ExecuteAsync, including its finally block, has finished; the exception is rethrown so the host stops.
		InvalidOperationException thrown = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => _bot!.ExecuteTask!.WaitAsync(Timeout, TestContext.CancellationToken));

		// Assert.
		Assert.AreSame(connectException, thrown.InnerException);
		_loggerMock!.Received().Log(
			LogLevel.Critical,
			Arg.Any<EventId>(),
			Arg.Is<object>(v => v!.ToString()!.Contains("NLBE Bot experienced an unrecoverable exception; the bot is offline")),
			connectException,
			Arg.Any<Func<object, Exception?, string>>());
		_loggerMock!.Received().Log(
			LogLevel.Error,
			Arg.Any<EventId>(),
			Arg.Is<object>(v => v!.ToString()!.Contains("The bot state could not be saved while stopping.")),
			saveException,
			Arg.Any<Func<object, Exception?, string>>());

		_loggerMock!.Received().Log(
			LogLevel.Error,
			Arg.Any<EventId>(),
			Arg.Is<object>(v => v!.ToString()!.Contains("An error occurred while disconnecting the Discord client gracefully.")),
			Arg.Any<InvalidOperationException>(),
			Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task ExecuteAsync_LeavesOutTheCommandsOfDisabledFeatures()
	{
		// Arrange.

		// Act.
		await StartAndStopBotAsync();

		// Assert.
		_commandsNextMock!.DidNotReceive().RegisterCommands<TournamentCommands>();
		_commandsNextMock!.DidNotReceive().RegisterCommands<DeputyPollCommands>();
		_commandsNextMock!.DidNotReceive().RegisterCommands<ReactionCommands>();
		_commandsNextMock!.DidNotReceive().RegisterCommands<WeeklyEventCommands>();
	}

	[TestMethod]
	public async Task ExecuteAsync_KeepsAllCommands_WhenAllFeaturesEnabled()
	{
		// Arrange.
		_options!.Value.Features.Polls = true;
		_options.Value.Features.ReactionTools = true;
		_options.Value.Features.Tournaments = true;
		_options.Value.Features.WeeklyEvent = true;

		// Act.
		await StartAndStopBotAsync();

		// Assert.
		_commandsNextMock!.Received(1).RegisterCommands<GeneralCommands>();
		_commandsNextMock!.Received(1).RegisterCommands<HallOfFameCommands>();
		_commandsNextMock!.Received(1).RegisterCommands<UserCommands>();
		_commandsNextMock!.Received(1).RegisterCommands<ClanCommands>();
		_commandsNextMock!.Received(1).RegisterCommands<DeputyPollCommands>();
		_commandsNextMock!.Received(1).RegisterCommands<ReactionCommands>();
		_commandsNextMock!.Received(1).RegisterCommands<TournamentCommands>();
		_commandsNextMock!.Received(1).RegisterCommands<WeeklyEventCommands>();
	}

	[TestMethod]
	public void Constructor_ThrowsArgumentNullException_WhenAnyDependencyIsNull()
	{
		// Act & Assert.
		Assert.ThrowsExactly<ArgumentNullException>(() => new Bot(null!, _eventHandlersMock!, _loggerMock!, _publicIpMock!, _serviceProviderMock!, _botStateMock!, _options!));
		Assert.ThrowsExactly<ArgumentNullException>(() => new Bot(_discordClientMock!, null!, _loggerMock!, _publicIpMock!, _serviceProviderMock!, _botStateMock!, _options!));
		Assert.ThrowsExactly<ArgumentNullException>(() => new Bot(_discordClientMock!, _eventHandlersMock!, null!, _publicIpMock!, _serviceProviderMock!, _botStateMock!, _options!));
		Assert.ThrowsExactly<ArgumentNullException>(() => new Bot(_discordClientMock!, _eventHandlersMock!, _loggerMock!, null!, _serviceProviderMock!, _botStateMock!, _options!));
		Assert.ThrowsExactly<ArgumentNullException>(() => new Bot(_discordClientMock!, _eventHandlersMock!, _loggerMock!, _publicIpMock!, null!, _botStateMock!, _options!));
		Assert.ThrowsExactly<ArgumentNullException>(() => new Bot(_discordClientMock!, _eventHandlersMock!, _loggerMock!, _publicIpMock!, _serviceProviderMock!, null!, _options!));
		Assert.ThrowsExactly<ArgumentNullException>(() => new Bot(_discordClientMock!, _eventHandlersMock!, _loggerMock!, _publicIpMock!, _serviceProviderMock!, _botStateMock!, null!));
	}

	/// <summary>
	/// Starts the bot and stops it once ExecuteAsync is running, like the host does. Cancelling the token passed
	/// to StartAsync instead is racy: BackgroundService starts ExecuteAsync with Task.Run on the stopping token,
	/// so when the token is already cancelled ExecuteAsync never runs and StartedSignal is never set.
	/// </summary>
	private async Task StartAndStopBotAsync()
	{
		await _bot!.StartAsync(CancellationToken.None);
		await _bot.StartedSignal!.Task.WaitAsync(Timeout, TestContext.CancellationToken);
		await _bot.StopAsync(CancellationToken.None).WaitAsync(Timeout, TestContext.CancellationToken); // Completes when ExecuteAsync, including its finally block, has finished.
		Assert.IsTrue(_bot.ExecuteTask!.IsCompleted);
	}
}
