namespace NLBE_Bot.Tests.Helpers;

using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NLBE_Bot.Helpers;
using NSubstitute;
using System;
using System.Collections.Generic;

[TestClass]
public class LoggingScopesTests
{
	private ILogger? _loggerMock;
	private Dictionary<string, object>? _state;

	[TestInitialize]
	public void Setup()
	{
		_loggerMock = Substitute.For<ILogger>();
		_loggerMock.BeginScope(Arg.Do<Dictionary<string, object>>(s => _state = s));
	}

	[TestMethod]
	public void BeginInteractionScope_ShowsTheKeyValuePairs_WhenWrittenAsText()
	{
		// Act.
		_loggerMock!.BeginInteractionScope("Command", new InteractionContext(GuildId: 1, UserId: 2), "Help");

		// Assert.
		string text = _state!.ToString()!;
		Assert.StartsWith("Scope.Event=Command Scope.CorrelationId=", text);
		Assert.EndsWith(" Scope.GuildId=1 Scope.UserId=2 Scope.Command=Help", text);
	}

	[TestMethod]
	public void BeginInteractionScope_AddsAllValues_WhenPresent()
	{
		// Act.
		_loggerMock!.BeginInteractionScope("MessageCreated", new InteractionContext(1, 2, 3, "user", 4), "help");

		// Assert.
		Assert.IsNotNull(_state);
		Assert.AreEqual("MessageCreated", _state[LoggingScopes.EventKey]);
		Assert.AreEqual(1UL, _state[LoggingScopes.GuildIdKey]);
		Assert.AreEqual(2UL, _state[LoggingScopes.ChannelIdKey]);
		Assert.AreEqual(3UL, _state[LoggingScopes.UserIdKey]);
		Assert.AreEqual("user", _state[LoggingScopes.UsernameKey]);
		Assert.AreEqual(4UL, _state[LoggingScopes.MessageIdKey]);
		Assert.AreEqual("help", _state[LoggingScopes.CommandKey]);
		Assert.AreEqual(8, ((string) _state[LoggingScopes.CorrelationIdKey]).Length);
	}

	[TestMethod]
	public void BeginInteractionScope_LeavesOutMissingValues()
	{
		// Act.
		_loggerMock!.BeginInteractionScope("Job", new InteractionContext(GuildId: 0, Username: string.Empty));

		// Assert.
		Assert.IsNotNull(_state);
		CollectionAssert.AreEquivalent(new[] { LoggingScopes.EventKey, LoggingScopes.CorrelationIdKey }, new List<string>(_state.Keys));
	}

	[TestMethod]
	public void BeginInteractionScope_ThrowsArgumentNullException_WhenLoggerIsNull()
	{
		// Act & Assert.
		Assert.ThrowsExactly<ArgumentNullException>(() => LoggingScopes.BeginInteractionScope(null!, "Event"));
	}

	[TestMethod]
	public void NewCorrelationId_ReturnsDifferentIds()
	{
		// Act.
		string first = LoggingScopes.NewCorrelationId();
		string second = LoggingScopes.NewCorrelationId();

		// Assert.
		Assert.AreEqual(8, first.Length);
		Assert.AreNotEqual(first, second);
	}
}
