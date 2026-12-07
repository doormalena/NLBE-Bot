namespace NLBE_Bot.Tests.Services;

using DSharpPlus.CommandsNext;
using DSharpPlus.Entities;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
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
	private IDiscordClient? _discordClientMock;
	private IBotEventHandlers? _eventHandlersMock;
	private ILogger<Bot>? _loggerMock;
	private IPublicIpAddress? _publicIpMock;
	private IServiceProvider? _serviceProviderMock;
	private IBotState? _botStateMock;
	private IOptions<BotOptions>? _options;
	private ICommandsNextExtension? _commandsNextMock;
	private Bot? _bot;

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

		using CancellationTokenSource cts = new();
		cts.CancelAfter(50); // Cancel quickly to complete task.

		// Act.
		await _bot!.StartAsync(cts.Token);
		await _bot.StartedSignal!.Task;
		await _bot!.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(10)); // Completes when ExecuteAsync, including its finally block, has finished.

		// Assert.
		_loggerMock!.Received().Log(
			LogLevel.Information,
			Arg.Any<EventId>(),
			Arg.Is<object>(v => v!.ToString()!.Contains("NLBE Bot is starting.")),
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
		await _bot.StartedSignal!.Task;
		await _bot!.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(10)); // Completes when ExecuteAsync, including its finally block, has finished.

		// Assert.
		_loggerMock!.Received().Log(
			LogLevel.Information,
			Arg.Any<EventId>(),
			Arg.Is<object>(v => v!.ToString()!.Contains("NLBE Bot was cancelled gracefully.")),
			Arg.Any<OperationCanceledException>(),
			Arg.Any<Func<object, Exception?, string>>());

		await _discordClientMock.Received(1).DisconnectAsync();
	}

	[TestMethod]
	public async Task ExecuteAsync_HandlesDisconnectException()
	{
		// Arrange.
		_discordClientMock!.ConnectAsync(Arg.Any<DiscordActivity>(), Arg.Any<UserStatus>())
						.Returns(x => throw new Exception());
		_discordClientMock!.DisconnectAsync()
						.Returns(x => throw new InvalidOperationException());

		// Act.
		await _bot!.StartAsync(CancellationToken.None);
		await _bot.StartedSignal!.Task;
		await _bot!.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(10)); // Completes when ExecuteAsync, including its finally block, has finished.

		// Assert.
		_loggerMock!.Received().Log(
			LogLevel.Error,
			Arg.Any<EventId>(),
			Arg.Is<object>(v => v!.ToString()!.Contains("NLBE Bot experienced an unrecoverable exception.")),
			Arg.Any<Exception>(),
			Arg.Any<Func<object, Exception?, string>>());

		_loggerMock!.Received().Log(
			LogLevel.Error,
			Arg.Any<EventId>(),
			Arg.Is<object>(v => v!.ToString()!.Contains("An error occurred while disconnecting the Discord client gracefully.")),
			Arg.Any<InvalidOperationException>(),
			Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task ExecuteAsync_UnregistersCommandsOfDisabledFeatures()
	{
		// Arrange.
		using CancellationTokenSource cts = new();
		cts.CancelAfter(50);

		// Act.
		await _bot!.StartAsync(cts.Token);
		await _bot.StartedSignal!.Task;
		await _bot!.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(10)); // Completes when ExecuteAsync, including its finally block, has finished.

		// Assert.
		_commandsNextMock!.Received(1).UnregisterCommands(Arg.Is<string[]>(names =>
			names!.SequenceEqual(Bot.PollCommands.Concat(Bot.ReactionToolCommands).Concat(Bot.TournamentCommands).Concat(Bot.WeeklyEventCommands))));
	}

	[TestMethod]
	public async Task ExecuteAsync_KeepsAllCommands_WhenAllFeaturesEnabled()
	{
		// Arrange.
		_options!.Value.Features.Polls = true;
		_options.Value.Features.ReactionTools = true;
		_options.Value.Features.Tournaments = true;
		_options.Value.Features.WeeklyEvent = true;
		using CancellationTokenSource cts = new();
		cts.CancelAfter(50);

		// Act.
		await _bot!.StartAsync(cts.Token);
		await _bot.StartedSignal!.Task;
		await _bot!.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(10)); // Completes when ExecuteAsync, including its finally block, has finished.

		// Assert.
		_commandsNextMock!.Received(1).RegisterCommands<BotCommands>();
		_commandsNextMock!.DidNotReceiveWithAnyArgs().UnregisterCommands(default!);
	}

	[TestMethod]
	public void Constructor_ThrowsArgumentNullException_WhenAnyDependencyIsNull()
	{
		// Act & Assert.
		Assert.ThrowsException<ArgumentNullException>(() => new Bot(null!, _eventHandlersMock!, _loggerMock!, _publicIpMock!, _serviceProviderMock!, _botStateMock!, _options!));
		Assert.ThrowsException<ArgumentNullException>(() => new Bot(_discordClientMock!, null!, _loggerMock!, _publicIpMock!, _serviceProviderMock!, _botStateMock!, _options!));
		Assert.ThrowsException<ArgumentNullException>(() => new Bot(_discordClientMock!, _eventHandlersMock!, null!, _publicIpMock!, _serviceProviderMock!, _botStateMock!, _options!));
		Assert.ThrowsException<ArgumentNullException>(() => new Bot(_discordClientMock!, _eventHandlersMock!, _loggerMock!, null!, _serviceProviderMock!, _botStateMock!, _options!));
		Assert.ThrowsException<ArgumentNullException>(() => new Bot(_discordClientMock!, _eventHandlersMock!, _loggerMock!, _publicIpMock!, null!, _botStateMock!, _options!));
		Assert.ThrowsException<ArgumentNullException>(() => new Bot(_discordClientMock!, _eventHandlersMock!, _loggerMock!, _publicIpMock!, _serviceProviderMock!, null!, _options!));
		Assert.ThrowsException<ArgumentNullException>(() => new Bot(_discordClientMock!, _eventHandlersMock!, _loggerMock!, _publicIpMock!, _serviceProviderMock!, _botStateMock!, null!));
	}
}
