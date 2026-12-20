namespace NLBE_Bot.Tests.Logging;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NLBE_Bot.Configuration;
using NLBE_Bot.Helpers;
using NLBE_Bot.Logging;
using NSubstitute;
using System;

[TestClass]
public class DiscordAlertLoggerProviderTests
{
	private AlertQueue? _queue;
	private AlertsOptions? _alertsOptions;
	private DiscordAlertLoggerProvider? _provider;

	[TestInitialize]
	public void Setup()
	{
		_queue = new AlertQueue();
		_alertsOptions = new AlertsOptions();
		IOptionsMonitor<AlertsOptions> monitor = Substitute.For<IOptionsMonitor<AlertsOptions>>();
		monitor.CurrentValue.Returns(_ => _alertsOptions);
		_provider = new DiscordAlertLoggerProvider(_queue, monitor);
	}

	[TestMethod]
	public void Log_QueuesAlertWithTemplateAndException_WhenLevelIsError()
	{
		// Arrange.
		ILogger logger = _provider!.CreateLogger("NLBE_Bot.Services.HallOfFameService");
		InvalidOperationException exception = new("outer", new ArgumentException("inner"));

		// Act.
		logger.LogError(exception, "Replay {BattleId} failed.", "abc");

		// Assert.
		Assert.IsTrue(_queue!.Reader.TryRead(out Alert? alert));
		Assert.AreEqual(LogLevel.Error, alert.Level);
		Assert.AreEqual("NLBE_Bot.Services.HallOfFameService", alert.Category);
		Assert.AreEqual("Replay abc failed.", alert.Message);
		Assert.AreEqual("Replay {BattleId} failed.", alert.Template);
		Assert.AreEqual(nameof(ArgumentException), alert.ExceptionType);
		Assert.AreEqual("inner", alert.ExceptionMessage);
	}

	[TestMethod]
	public void Log_DoesNotQueue_WhenLevelIsBelowMinimum()
	{
		// Arrange.
		ILogger logger = _provider!.CreateLogger("NLBE_Bot.Services.HallOfFameService");

		// Act.
		logger.LogWarning("Only a warning.");

		// Assert.
		Assert.IsFalse(_queue!.Reader.TryRead(out _));
	}

	[TestMethod]
	public void Log_QueuesWarning_WhenMinimumLevelIsWarning()
	{
		// Arrange.
		_alertsOptions!.MinimumLevel = LogLevel.Warning;
		ILogger logger = _provider!.CreateLogger("NLBE_Bot.Services.HallOfFameService");

		// Act.
		logger.LogWarning("A warning.");

		// Assert.
		Assert.IsTrue(_queue!.Reader.TryRead(out _));
	}

	[TestMethod]
	public void Log_DoesNotQueue_WhenAlertsAreDisabled()
	{
		// Arrange.
		_alertsOptions!.Enabled = false;
		ILogger logger = _provider!.CreateLogger("NLBE_Bot.Services.HallOfFameService");

		// Act.
		logger.LogCritical("Critical.");

		// Assert.
		Assert.IsFalse(_queue!.Reader.TryRead(out _));
	}

	[TestMethod]
	public void Log_DoesNotQueue_WhenDSharpPlusRetriesARateLimitedRequest()
	{
		// Arrange.
		ILogger logger = _provider!.CreateLogger("DSharpPlus.BaseDiscordClient");

		// Act.
		logger.LogError(DSharpPlus.LoggerEvents.RatelimitHit, "Ratelimit hit, requeueing request to {Url}", "https://discord.com/api/v10/channels/1/messages");

		// Assert.
		Assert.IsFalse(_queue!.Reader.TryRead(out _));
	}

	[TestMethod]
	public void Log_DoesNotQueue_WhenDSharpPlusReportsAClosedConnection()
	{
		// Arrange.
		ILogger logger = _provider!.CreateLogger("DSharpPlus.BaseDiscordClient");

		// Act.
		logger.LogCritical(DSharpPlus.LoggerEvents.ConnectionClose, "Connection terminated ({CloseCode}, '{CloseMessage}'), reconnecting", 4000, "");

		// Assert.
		Assert.IsFalse(_queue!.Reader.TryRead(out _));
	}

	[TestMethod]
	public void Log_DoesNotQueue_WhenDSharpPlusRetriesAFailedConnectionAttempt()
	{
		// Arrange.
		ILogger logger = _provider!.CreateLogger("DSharpPlus.BaseDiscordClient");

		// Act.
		logger.LogError(DSharpPlus.LoggerEvents.ConnectionFailure, new InvalidOperationException("No such host is known."), "Connection attempt failed, retrying in {Seconds}s", 7);

		// Assert.
		Assert.IsFalse(_queue!.Reader.TryRead(out _));
	}

	[TestMethod]
	public void Log_DoesNotQueue_WhenDSharpPlusSkipsAnEmptyGatewayMessage()
	{
		// Arrange.
		ILogger logger = _provider!.CreateLogger("DSharpPlus.BaseDiscordClient");
		Exception exception = new ExceptionWithStackTrace(
			"   at DSharpPlus.DiscordClient.HandleSocketMessageAsync(String data)\n" +
			"   at DSharpPlus.DiscordClient.<InternalConnectAsync>g__SocketOnMessage|484_1(IWebSocketClient sender, SocketMessageEventArgs e)");

		// Act.
		logger.LogError(DSharpPlus.LoggerEvents.WebSocketReceiveFailure, exception, "Socket handler suppressed an exception");

		// Assert.
		Assert.IsFalse(_queue!.Reader.TryRead(out _));
	}

	[TestMethod]
	public void Log_Queues_WhenDSharpPlusFailsToDispatchAGatewayEvent()
	{
		// Arrange.
		ILogger logger = _provider!.CreateLogger("DSharpPlus.BaseDiscordClient");
		Exception exception = new ExceptionWithStackTrace(
			"   at DSharpPlus.DiscordClient.OnMessageCreateEventAsync(DiscordMessage message, TransportUser author, TransportMember member)\n" +
			"   at DSharpPlus.DiscordClient.HandleDispatchAsync(GatewayPayload payload)\n" +
			"   at DSharpPlus.DiscordClient.HandleSocketMessageAsync(String data)");

		// Act.
		logger.LogError(DSharpPlus.LoggerEvents.WebSocketReceiveFailure, exception, "Socket handler suppressed an exception");

		// Assert.
		Assert.IsTrue(_queue!.Reader.TryRead(out _));
	}

	[TestMethod]
	[DataRow(false, DisplayName = "No exception")]
	[DataRow(true, DisplayName = "Another exception type")]
	public void IsEmptyGatewayMessage_ReturnsFalse_WhenItIsNotANullReferenceFromTheSocketHandler(bool withException)
	{
		// Arrange.
		Exception? exception = withException ? new InvalidOperationException("Not a null reference.") : null;

		// Act.
		bool result = DiscordAlertLoggerProvider.IsEmptyGatewayMessage(exception);

		// Assert.
		Assert.IsFalse(result);
	}

	[TestMethod]
	public void IsEmptyGatewayMessage_ReturnsFalse_WhenTheNullReferenceHasNoStackTrace()
	{
		// Act.
		bool result = DiscordAlertLoggerProvider.IsEmptyGatewayMessage(new NullReferenceException());

		// Assert.
		Assert.IsFalse(result);
	}

	/// <summary>
	/// A null reference with a given stack trace, as DSharpPlus logs it; a thrown exception would get the test's own frames.
	/// </summary>
	private sealed class ExceptionWithStackTrace(string stackTrace) : NullReferenceException("Object reference not set to an instance of an object.")
	{
		public override string StackTrace => stackTrace;
	}

	[TestMethod]
	public void Log_QueuesOtherDSharpPlusErrors()
	{
		// Arrange.
		ILogger logger = _provider!.CreateLogger("DSharpPlus.BaseDiscordClient");

		// Act.
		logger.LogError(DSharpPlus.LoggerEvents.WebSocketReceiveFailure, "Socket error.");

		// Assert.
		Assert.IsTrue(_queue!.Reader.TryRead(out _));
	}

	[TestMethod]
	public void Log_DoesNotQueue_ForOwnCategory()
	{
		// Arrange.
		ILogger logger = _provider!.CreateLogger(typeof(DiscordAlertService).FullName!);

		// Act.
		logger.LogError("Alert could not be posted.");

		// Assert.
		Assert.IsFalse(_queue!.Reader.TryRead(out _));
	}

	[TestMethod]
	public void Log_DoesNotQueue_WhilePostingAnAlert()
	{
		// Arrange.
		ILogger logger = _provider!.CreateLogger("DSharpPlus.BaseDiscordClient");
		AlertQueue.IsSending = true;

		try
		{
			// Act.
			logger.LogError("Request failed.");
		}
		finally
		{
			AlertQueue.IsSending = false;
		}

		// Assert.
		Assert.IsFalse(_queue!.Reader.TryRead(out _));
	}

	[TestMethod]
	public void Log_AddsEventAndCorrelationId_FromInnermostScope()
	{
		// Arrange.
		LoggerExternalScopeProvider scopes = new();
		_provider!.SetScopeProvider(scopes);
		ILogger logger = _provider.CreateLogger("NLBE_Bot.Jobs.VerifyServerNicknamesJob");

		// Act.
		using (scopes.Push(new System.Collections.Generic.Dictionary<string, object> { [LoggingScopes.EventKey] = "Outer", [LoggingScopes.CorrelationIdKey] = "11111111" }))
		using (scopes.Push(new System.Collections.Generic.Dictionary<string, object> { [LoggingScopes.EventKey] = "Job:VerifyServerNicknames", [LoggingScopes.CorrelationIdKey] = "22222222" }))
		{
			logger.LogError("Job failed.");
		}

		// Assert.
		Assert.IsTrue(_queue!.Reader.TryRead(out Alert? alert));
		Assert.AreEqual("Job:VerifyServerNicknames", alert.Event);
		Assert.AreEqual("22222222", alert.CorrelationId);
	}

	[TestMethod]
	public void Queue_DropsOldestAlert_WhenFull()
	{
		// Arrange.
		ILogger logger = _provider!.CreateLogger("NLBE_Bot.Services.HallOfFameService");

		// Act.
		for (int i = 0; i <= AlertQueue.Capacity; i++)
		{
			logger.LogError("Alert {Number}", i);
		}

		// Assert.
		Assert.IsTrue(_queue!.Reader.TryRead(out Alert? oldest));
		Assert.AreEqual("Alert 1", oldest.Message);
	}
}
