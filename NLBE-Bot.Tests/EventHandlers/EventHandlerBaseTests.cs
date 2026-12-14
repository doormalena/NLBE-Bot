namespace NLBE_Bot.Tests.EventHandlers;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NLBE_Bot.Helpers;
using NLBE_Bot.Configuration;
using NLBE_Bot.EventHandlers;
using NLBE_Bot.Interfaces;
using NSubstitute;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

[TestClass]
public class EventHandlerBaseTests
{
	private const ulong ServerId = 1000000;

	private ILogger? _loggerMock;
	private IBotState? _botStateMock;
	private IDiscordGuild? _guildMock;
	private TestEventHandler? _handler;

	[TestInitialize]
	public void Setup()
	{
		_loggerMock = Substitute.For<ILogger>();
		_botStateMock = Substitute.For<IBotState>();
		_guildMock = Substitute.For<IDiscordGuild>();
		_guildMock.Id.Returns(ServerId);

		IOptions<BotOptions> options = Substitute.For<IOptions<BotOptions>>();
		options.Value.Returns(new BotOptions() { ServerId = ServerId });

		_handler = new TestEventHandler(options, _loggerMock);
		_handler.Register(Substitute.For<IDiscordClient>(), _botStateMock);
	}

	[TestMethod]
	public async Task ExecuteIfAllowedAsync_RunsActionInScope_WhenAllowed()
	{
		// Arrange.
		bool executed = false;

		// Act.
		await _handler!.Run("TestEvent", _guildMock!, () => { executed = true; return Task.CompletedTask; }, channelId: 2, userId: 3, username: "user", messageId: 4);

		// Assert.
		Assert.IsTrue(executed);
		_loggerMock!.Received(1).BeginScope(Arg.Is<Dictionary<string, object>>(s => s != null &&
			(string) s[LoggingScopes.EventKey] == "TestEvent" && (ulong) s[LoggingScopes.GuildIdKey] == ServerId && (ulong) s[LoggingScopes.ChannelIdKey] == 2UL &&
			(ulong) s[LoggingScopes.UserIdKey] == 3UL && (string) s[LoggingScopes.UsernameKey] == "user" && (ulong) s[LoggingScopes.MessageIdKey] == 4UL));
	}

	[TestMethod]
	public async Task ExecuteIfAllowedAsync_SkipsAndLogsDebug_WhenEventsAreIgnored()
	{
		// Arrange.
		bool executed = false;
		_botStateMock!.IgnoreEvents.Returns(true);

		// Act.
		await _handler!.Run("TestEvent", _guildMock!, () => { executed = true; return Task.CompletedTask; });

		// Assert.
		Assert.IsFalse(executed);
		VerifyLogged(LogLevel.Debug, "TestEvent ignored: events are disabled", null);
	}

	[TestMethod]
	public async Task ExecuteIfAllowedAsync_SkipsAndLogsDebug_WhenGuildIsNotTheServer()
	{
		// Arrange.
		bool executed = false;
		_guildMock!.Id.Returns(123UL);

		// Act.
		await _handler!.Run("TestEvent", _guildMock!, () => { executed = true; return Task.CompletedTask; });

		// Assert.
		Assert.IsFalse(executed);
		VerifyLogged(LogLevel.Debug, "TestEvent ignored: guild 123 is not the configured server.", null);
	}

	[TestMethod]
	public async Task ExecuteIfAllowedAsync_LogsErrorAndDoesNotThrow_WhenActionThrows()
	{
		// Arrange.
		Exception exception = new("handler failed");

		// Act.
		await _handler!.Run("TestEvent", _guildMock!, () => throw exception);

		// Assert.
		VerifyLogged(LogLevel.Error, "Unhandled error while handling TestEvent.", exception);
	}

	[TestMethod]
	public void LogFeatureDisabled_LogsDebug()
	{
		// Act.
		_handler!.FeatureDisabled("Tournaments", "TestEvent");

		// Assert.
		VerifyLogged(LogLevel.Debug, "TestEvent skipped: the Tournaments feature is disabled.", null);
	}

	private void VerifyLogged(LogLevel level, string text, Exception? exception)
	{
		_loggerMock!.Received(1).Log(
			level,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains(text)),
			exception,
			Arg.Any<Func<object, Exception?, string>>());
	}

	private sealed class TestEventHandler(IOptions<BotOptions> options, ILogger logger) : EventHandlerBase(options, logger)
	{
		public override void Register(IDiscordClient client, IBotState botState)
		{
			_botState = botState;
		}

		public Task Run(string eventName, IDiscordGuild guild, Func<Task> action, ulong? channelId = null, ulong? userId = null, string? username = null, ulong? messageId = null)
		{
			return ExecuteIfAllowedAsync(eventName, guild, action, channelId, userId, username, messageId);
		}

		public void FeatureDisabled(string feature, string eventName)
		{
			LogFeatureDisabled(feature, eventName);
		}
	}
}
