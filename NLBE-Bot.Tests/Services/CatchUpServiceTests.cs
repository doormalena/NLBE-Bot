namespace NLBE_Bot.Tests.Services;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NLBE_Bot.Configuration;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Services;
using NSubstitute;
using System;
using System.Threading.Tasks;

[TestClass]
public class CatchUpServiceTests
{
	private IGuildMemberEventHandler? _guildMemberHandlerMock;
	private IMessageEventHandler? _messageHandlerMock;
	private IHallOfFameService? _hallOfFameServiceMock;
	private ILogger<CatchUpService>? _loggerMock;
	private IDiscordClient? _discordClientMock;
	private IDiscordGuild? _guildMock;
	private CatchUpService? _service;

	[TestInitialize]
	public void Setup()
	{
		IOptions<BotOptions> options = Substitute.For<IOptions<BotOptions>>();
		options.Value.Returns(new BotOptions { ServerId = 1000000 });
		_guildMemberHandlerMock = Substitute.For<IGuildMemberEventHandler>();
		_messageHandlerMock = Substitute.For<IMessageEventHandler>();
		_hallOfFameServiceMock = Substitute.For<IHallOfFameService>();
		_loggerMock = Substitute.For<ILogger<CatchUpService>>();
		_discordClientMock = Substitute.For<IDiscordClient>();
		_guildMock = Substitute.For<IDiscordGuild>();
		_guildMock.Id.Returns(1000000UL); // The configured server.
		_service = new CatchUpService(_guildMemberHandlerMock, _messageHandlerMock, _hallOfFameServiceMock, _loggerMock, options);
	}

	[TestMethod]
	public async Task CatchUpAsync_CatchesUpOnMissedEvents_OfTheConfiguredServer()
	{
		// Arrange.
		DateTimeOffset now = new(2026, 12, 13, 20, 0, 0, TimeSpan.Zero);

		// Act.
		await _service!.CatchUpAsync(_discordClientMock!, _guildMock!, now);

		// Assert.
		Received.InOrder(() =>
		{
			_guildMemberHandlerMock!.CatchUpRegistrations(_discordClientMock!, _guildMock!);
			_messageHandlerMock!.CatchUpRulesAcceptances(_guildMock!);
			_messageHandlerMock!.CatchUpWeeklyEventChoice(_guildMock!, now);
			_hallOfFameServiceMock!.RenameTanks(_guildMock!);
			_messageHandlerMock!.CatchUpReplayResults(_guildMock!, now);
			_messageHandlerMock!.CatchUpUploads(_guildMock!, now);
			_messageHandlerMock!.CatchUpTournamentSignUps(_guildMock!);
		});
		_loggerMock!.Received(1).Log(
			LogLevel.Information,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains("Catch-up of missed events finished")),
			null,
			Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task CatchUpAsync_LogsErrorAndReleasesTheCatchUp_WhenAPartThrows()
	{
		// Arrange.
		InvalidOperationException exception = new("catch-up failed");
		_messageHandlerMock!.CatchUpRulesAcceptances(_guildMock!).Returns(Task.FromException(exception), Task.CompletedTask);

		// Act.
		await _service!.CatchUpAsync(_discordClientMock!, _guildMock!, DateTimeOffset.UtcNow);
		await _service.CatchUpAsync(_discordClientMock!, _guildMock!, DateTimeOffset.UtcNow);

		// Assert.
		_loggerMock!.Received(1).Log(
			LogLevel.Error,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains("Catch-up of missed events failed")),
			exception,
			Arg.Any<Func<object, Exception?, string>>());
		await _guildMemberHandlerMock!.Received(2).CatchUpRegistrations(_discordClientMock!, _guildMock!);
		await _messageHandlerMock.Received(1).CatchUpUploads(_guildMock!, Arg.Any<DateTimeOffset>());
	}

	[TestMethod]
	public async Task CatchUpAsync_DoesNothing_ForAnotherGuild()
	{
		// Arrange.
		_guildMock!.Id.Returns(1UL);

		// Act.
		await _service!.CatchUpAsync(_discordClientMock!, _guildMock, DateTimeOffset.UtcNow);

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
	public async Task CatchUpAsync_SkipsTheCatchUp_WhileTheLastOneIsRunning()
	{
		// Arrange.
		TaskCompletionSource registrations = new();
		_guildMemberHandlerMock!.CatchUpRegistrations(_discordClientMock!, _guildMock!).Returns(registrations.Task);
		Task running = _service!.CatchUpAsync(_discordClientMock!, _guildMock!, DateTimeOffset.UtcNow);

		// Act.
		bool runningDuringTheCatchUp = _service.IsRunning;
		await _service.CatchUpAsync(_discordClientMock!, _guildMock!, DateTimeOffset.UtcNow);
		registrations.SetResult();
		await running;
		bool runningAfterTheCatchUp = _service.IsRunning;
		await _service.CatchUpAsync(_discordClientMock!, _guildMock!, DateTimeOffset.UtcNow);

		// Assert.
		Assert.IsTrue(runningDuringTheCatchUp);
		Assert.IsFalse(runningAfterTheCatchUp);
		await _guildMemberHandlerMock.Received(2).CatchUpRegistrations(_discordClientMock!, _guildMock!);
		await _messageHandlerMock!.Received(2).CatchUpUploads(_guildMock!, Arg.Any<DateTimeOffset>());
	}

	[TestMethod]
	public void Constructor_ThrowsArgumentNullException_WhenAnyDependencyIsNull()
	{
		// Arrange.
		IOptions<BotOptions> options = Substitute.For<IOptions<BotOptions>>();
		options.Value.Returns(new BotOptions());

		// Act & Assert.
		Assert.ThrowsExactly<ArgumentNullException>(() => new CatchUpService(null!, _messageHandlerMock!, _hallOfFameServiceMock!, _loggerMock!, options));
		Assert.ThrowsExactly<ArgumentNullException>(() => new CatchUpService(_guildMemberHandlerMock!, null!, _hallOfFameServiceMock!, _loggerMock!, options));
		Assert.ThrowsExactly<ArgumentNullException>(() => new CatchUpService(_guildMemberHandlerMock!, _messageHandlerMock!, null!, _loggerMock!, options));
		Assert.ThrowsExactly<ArgumentNullException>(() => new CatchUpService(_guildMemberHandlerMock!, _messageHandlerMock!, _hallOfFameServiceMock!, null!, options));
		Assert.ThrowsExactly<ArgumentNullException>(() => new CatchUpService(_guildMemberHandlerMock!, _messageHandlerMock!, _hallOfFameServiceMock!, _loggerMock!, null!));
	}
}
