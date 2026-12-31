namespace NLBE_Bot.Tests.Models;

using DSharpPlus;
using DSharpPlus.AsyncEvents;
using DSharpPlus.EventArgs;
using DSharpPlus.Net.WebSocket;
using Microsoft.Extensions.Logging;
using NLBE_Bot.Configuration;
using NLBE_Bot.Models;
using NLBE_Bot.Services;
using NSubstitute;
using System.Collections.Concurrent;
using System.Net;
using System.Reflection;

[TestClass]
public class CloseRecordingWebSocketClientTests
{
	private const string Payload = "{\"op\":2,\"d\":{\"token\":\"Bot login-secret\"}}";

	private readonly IWebSocketClient _innerClient = Substitute.For<IWebSocketClient>();
	private readonly DiscordConnectionState _connectionState = new();
	private readonly ReconnectDelay _reconnectDelay = new(TimeSpan.FromMilliseconds(200), TimeSpan.FromMinutes(5));
	private readonly ILogger<CloseRecordingWebSocketClient> _logger = Substitute.For<ILogger<CloseRecordingWebSocketClient>>();
	private readonly AsyncEventHandler<IWebSocketClient, SocketCloseEventArgs> _disconnected = Substitute.For<AsyncEventHandler<IWebSocketClient, SocketCloseEventArgs>>();

	public TestContext TestContext
	{
		get; set;
	} = null!;

	[TestMethod]
	[DataRow(1000, 1000)] // A stop stays a stop.
	[DataRow(4000, 4000)]
	[DataRow(4001, 4000)] // DSharpPlus does not reconnect when Discord confirms 4001 to 4999.
	[DataRow(4002, 4000)]
	[DataRow(4999, 4000)]
	[DataRow(5000, 5000)]
	public void DisconnectAsync_RecordsTheRequestAndClosesWithACodeDSharpPlusReconnectsAfter(int code, int sentCode)
	{
		// Arrange.
		using CloseRecordingWebSocketClient client = CreateClient();
		GatewayCloseRequest? recordedBeforeTheClose = null;
		_innerClient.When(c => c.DisconnectAsync(sentCode, "Reason")).Do(_ => recordedBeforeTheClose = _connectionState.TakeCloseRequest());

		// Act.
		_ = client.DisconnectAsync(code, "Reason");

		// Assert.
		_innerClient.Received(1).DisconnectAsync(sentCode, "Reason");
		Assert.AreEqual(new GatewayCloseRequest(code, "Reason"), recordedBeforeTheClose, "The close event can arrive before DisconnectAsync returns.");
	}

	[TestMethod]
	public async Task DisconnectAsync_ReportsTheCloseOnce_WhenDiscordDoesNotConfirmIt()
	{
		// Arrange.
		using CloseRecordingWebSocketClient client = CreateClient(TimeSpan.FromMilliseconds(50));
		AsyncEventHandler<IWebSocketClient, SocketMessageEventArgs> messageReceived = Substitute.For<AsyncEventHandler<IWebSocketClient, SocketMessageEventArgs>>();
		AsyncEventHandler<IWebSocketClient, SocketErrorEventArgs> exceptionThrown = Substitute.For<AsyncEventHandler<IWebSocketClient, SocketErrorEventArgs>>();
		client.Disconnected += _disconnected;
		client.MessageReceived += messageReceived;
		client.ExceptionThrown += exceptionThrown;

		// Act.
		await Task.WhenAll(client.DisconnectAsync(4001, "Reason"), client.DisconnectAsync(4001, "Reason")); // DSharpPlus can ask it twice.
		RaiseMessageReceived();
		RaiseExceptionThrown();
		RaiseDisconnected();

		// Assert.
		await _disconnected.Received(1).Invoke(client, Arg.Any<SocketCloseEventArgs>());
		await messageReceived.DidNotReceiveWithAnyArgs().Invoke(null!, null!);
		await exceptionThrown.DidNotReceiveWithAnyArgs().Invoke(null!, null!);
		AssertLogged(LogLevel.Warning, null);
	}

	[TestMethod]
	public async Task DisconnectAsync_ReportsTheCloseOnce_WhenDiscordConfirmsIt()
	{
		// Arrange.
		using CloseRecordingWebSocketClient client = CreateClient(TimeSpan.FromMilliseconds(200));
		client.Disconnected += _disconnected;

		// Act.
		Task close = client.DisconnectAsync(4001, "Reason");
		RaiseDisconnected();
		await close;
		await Task.Delay(400, TestContext.CancellationToken);

		// Assert.
		await _disconnected.Received(1).Invoke(client, Arg.Any<SocketCloseEventArgs>());
		Assert.IsEmpty(_logger.ReceivedCalls());
	}

	[TestMethod]
	public async Task DisconnectAsync_DoesNotReportAClose_WhenTheBotStops()
	{
		// Arrange.
		using CloseRecordingWebSocketClient client = CreateClient(TimeSpan.Zero);
		client.Disconnected += _disconnected;

		// Act.
		await client.DisconnectAsync();
		await Task.Delay(100, TestContext.CancellationToken);

		// Assert.
		await _disconnected.DidNotReceiveWithAnyArgs().Invoke(null!, null!);
	}

	[TestMethod]
	public async Task DisconnectAsync_LogsError_WhenTheReconnectFails()
	{
		// Arrange.
		InvalidOperationException exception = new("reconnect failed");
		using CloseRecordingWebSocketClient client = CreateClient(TimeSpan.Zero);
		_disconnected.Invoke(null!, null!).ReturnsForAnyArgs(Task.FromException(exception));
		client.Disconnected += _disconnected;

		// Act.
		await client.DisconnectAsync(4001, "Reason");

		// Assert.
		AssertLogged(LogLevel.Error, exception);
	}

	[TestMethod]
	public async Task ExceptionThrown_IsPassedOn_WhenTheReconnectFailsAfterAConfirmedClose()
	{
		// Arrange.
		using CloseRecordingWebSocketClient client = CreateClient();
		AsyncEventHandler<IWebSocketClient, SocketErrorEventArgs> exceptionThrown = Substitute.For<AsyncEventHandler<IWebSocketClient, SocketErrorEventArgs>>();
		client.ExceptionThrown += exceptionThrown;

		// Act.
		RaiseDisconnected();
		RaiseExceptionThrown();

		// Assert.
		await exceptionThrown.Received(1).Invoke(client, Arg.Any<SocketErrorEventArgs>());
	}

	[TestMethod]
	public async Task ConnectAsync_Waits_WhenConnectionsKeepClosing()
	{
		// Arrange.
		for (int i = 0; i < 2; i++)
		{
			using CloseRecordingWebSocketClient closed = CreateClient();
			await closed.ConnectAsync(new Uri("wss://gateway.test"));
			RaiseDisconnected();
		}

		_innerClient.ClearReceivedCalls();
		_logger.ClearReceivedCalls();
		using CloseRecordingWebSocketClient client = CreateClient();

		// Act.
		Task connect = client.ConnectAsync(new Uri("wss://gateway.test"));

		// Assert.
		await _innerClient.DidNotReceiveWithAnyArgs().ConnectAsync(null!);
		await connect;
		await _innerClient.ReceivedWithAnyArgs(1).ConnectAsync(null!);
		AssertLogged(LogLevel.Warning, null);
	}

	[TestMethod]
	public async Task ConnectAsync_ForgetsTheRequestOfTheConnectionBefore()
	{
		// Arrange.
		Uri uri = new("wss://gateway.test");
		using CloseRecordingWebSocketClient previousClient = new(Substitute.For<IWebSocketClient>(), _connectionState, _reconnectDelay, _logger, TimeSpan.FromMinutes(1));
		_ = previousClient.DisconnectAsync(4000, "OP7 acknowledged"); // Its close event never came.
		using CloseRecordingWebSocketClient client = CreateClient();

		// Act.
		await client.ConnectAsync(uri);

		// Assert.
		await _innerClient.Received(1).ConnectAsync(uri);
		Assert.IsNull(_connectionState.TakeCloseRequest());
	}

	[TestMethod]
	public async Task Reconnect_IsRecognised_WhenDSharpPlusHandlesTheRequestOfDiscord()
	{
		// Arrange.
		using CloseRecordingWebSocketClient client = CreateClient();
		using ILoggerFactory loggerFactory = LoggerFactory.Create(_ => { });
		using DiscordClient discordClient = CreateDiscordClient(client, loggerFactory);

		// Act.
		await InvokeInternalAsync(discordClient, "OnReconnectAsync");

		// Assert.
		// Fails when a new version of DSharpPlus closes the connection in another way after opcode 7.
		await _innerClient.Received(1).DisconnectAsync(4000, GatewayCloseRequest.ReconnectRequestedReason);
		Assert.IsTrue(_connectionState.TakeCloseRequest()?.IsReconnectRequest);
	}

	[TestMethod]
	public async Task SendMessageAsync_KeepsThePayloadOutOfTheLogsAndTheState()
	{
		// Arrange.
		using CapturingLoggerProvider logs = new();
		using ILoggerFactory loggerFactory = LoggerFactory.Create(builder => builder.SetMinimumLevel(LogLevel.Debug).AddProvider(logs));
		using CloseRecordingWebSocketClient client = CreateClient();
		using DiscordClient discordClient = CreateDiscordClient(client, loggerFactory);
		loggerFactory.CreateLogger("Test").LogDebug("Logging works.");

		// Act.
		await InvokeInternalAsync(discordClient, "SendRawPayloadAsync", Payload);

		// Assert.
		await _innerClient.Received(1).SendMessageAsync(Payload);
		Assert.Contains("Logging works.", logs.Messages);
		Assert.IsFalse(logs.Messages.Any(message => message.Contains("login-secret")), "The payload must not be logged.");
		Assert.IsNull(_connectionState.TakeCloseRequest());
	}

	[TestMethod]
	public void Members_ArePassedOnToTheClientOfDSharpPlus()
	{
		// Arrange.
		IWebProxy proxy = Substitute.For<IWebProxy>();
		Dictionary<string, string> headers = [];
		AsyncEventHandler<IWebSocketClient, SocketEventArgs> connected = Substitute.For<AsyncEventHandler<IWebSocketClient, SocketEventArgs>>();
		AsyncEventHandler<IWebSocketClient, SocketMessageEventArgs> messageReceived = Substitute.For<AsyncEventHandler<IWebSocketClient, SocketMessageEventArgs>>();
		AsyncEventHandler<IWebSocketClient, SocketErrorEventArgs> exceptionThrown = Substitute.For<AsyncEventHandler<IWebSocketClient, SocketErrorEventArgs>>();
		_innerClient.Proxy.Returns(proxy);
		_innerClient.DefaultHeaders.Returns(headers);
		_innerClient.AddDefaultHeader("name", "value").Returns(true);
		_innerClient.RemoveDefaultHeader("name").Returns(true);
		CloseRecordingWebSocketClient client = CreateClient();

		// Act.
		client.Connected += connected;
		client.Connected -= connected;
		client.Disconnected += _disconnected;
		client.MessageReceived += messageReceived;
		client.ExceptionThrown += exceptionThrown;
		RaiseMessageReceived();
		RaiseExceptionThrown();
		RaiseDisconnected();
		bool added = client.AddDefaultHeader("name", "value");
		bool removed = client.RemoveDefaultHeader("name");
		client.Dispose();

		// Assert.
		Assert.AreSame(proxy, client.Proxy);
		Assert.AreSame(headers, client.DefaultHeaders);
		Assert.IsTrue(added);
		Assert.IsTrue(removed);
		_innerClient.Received(1).Connected += connected;
		_innerClient.Received(1).Connected -= connected;
		_disconnected.Received(1).Invoke(client, Arg.Any<SocketCloseEventArgs>());
		messageReceived.Received(1).Invoke(client, Arg.Any<SocketMessageEventArgs>());
		exceptionThrown.Received(1).Invoke(client, Arg.Any<SocketErrorEventArgs>());
		_innerClient.Received(1).Dispose();
	}

	[TestMethod]
	public void Constructor_ThrowsArgumentNullException_WhenAnyParameterIsNull()
	{
		// Act & Assert.
		Assert.ThrowsExactly<ArgumentNullException>(() => new CloseRecordingWebSocketClient(null!, _connectionState, _reconnectDelay, _logger, TimeSpan.Zero));
		Assert.ThrowsExactly<ArgumentNullException>(() => new CloseRecordingWebSocketClient(_innerClient, null!, _reconnectDelay, _logger, TimeSpan.Zero));
		Assert.ThrowsExactly<ArgumentNullException>(() => new CloseRecordingWebSocketClient(_innerClient, _connectionState, null!, _logger, TimeSpan.Zero));
		Assert.ThrowsExactly<ArgumentNullException>(() => new CloseRecordingWebSocketClient(_innerClient, _connectionState, _reconnectDelay, null!, TimeSpan.Zero));
	}

	private CloseRecordingWebSocketClient CreateClient(TimeSpan? closeTimeout = null)
	{
		return new CloseRecordingWebSocketClient(_innerClient, _connectionState, _reconnectDelay, _logger, closeTimeout ?? TimeSpan.FromMinutes(1));
	}

	private void RaiseDisconnected()
	{
		_innerClient.Disconnected += Raise.Event<AsyncEventHandler<IWebSocketClient, SocketCloseEventArgs>>(_innerClient, new SocketCloseEventArgs());
	}

	private void RaiseMessageReceived()
	{
		_innerClient.MessageReceived += Raise.Event<AsyncEventHandler<IWebSocketClient, SocketMessageEventArgs>>(_innerClient, null!);
	}

	private void RaiseExceptionThrown()
	{
		_innerClient.ExceptionThrown += Raise.Event<AsyncEventHandler<IWebSocketClient, SocketErrorEventArgs>>(_innerClient, new SocketErrorEventArgs());
	}

	private void AssertLogged(LogLevel level, Exception? exception)
	{
		_logger.Received(1).Log(level, Arg.Any<EventId>(), Arg.Any<object>(), exception, Arg.Any<Func<object, Exception?, string>>());
	}

	private DiscordClient CreateDiscordClient(IWebSocketClient client, ILoggerFactory loggerFactory)
	{
		DiscordClient discordClient = new(Program.CreateDiscordConfiguration(new BotOptions { DiscordToken = "dummy-token" }, loggerFactory, _connectionState));
		// DSharpPlus only creates its WebSocket client when it connects to Discord.
		typeof(DiscordClient).GetField("_webSocketClient", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(discordClient, client);
		return discordClient;
	}

	private static Task InvokeInternalAsync(DiscordClient discordClient, string method, params object[] arguments)
	{
		return (Task) typeof(DiscordClient).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(discordClient, arguments)!;
	}

	private sealed class CapturingLoggerProvider : ILoggerProvider, ILogger
	{
		public ConcurrentQueue<string> Messages { get; } = new();

		public ILogger CreateLogger(string categoryName)
		{
			return this;
		}

		public IDisposable? BeginScope<TState>(TState state) where TState : notnull
		{
			return null;
		}

		public bool IsEnabled(LogLevel logLevel)
		{
			return true;
		}

		public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
		{
			Messages.Enqueue(formatter(state, exception));
		}

		public void Dispose()
		{
			// Nothing to release.
		}
	}
}
