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

	[TestMethod]
	public async Task DisconnectAsync_RecordsTheRequestAndClosesTheConnection()
	{
		// Arrange.
		using CloseRecordingWebSocketClient client = new(_innerClient, _connectionState);
		GatewayCloseRequest? recordedBeforeTheClose = null;
		_innerClient.When(c => c.DisconnectAsync(4001, "Too many heartbeats missed")).Do(_ => recordedBeforeTheClose = _connectionState.TakeCloseRequest());

		// Act.
		await client.DisconnectAsync(4001, "Too many heartbeats missed");

		// Assert.
		await _innerClient.Received(1).DisconnectAsync(4001, "Too many heartbeats missed");
		Assert.AreEqual(new GatewayCloseRequest(4001, "Too many heartbeats missed"), recordedBeforeTheClose, "The close event can arrive before DisconnectAsync returns.");
	}

	[TestMethod]
	public async Task ConnectAsync_ForgetsTheRequestOfTheConnectionBefore()
	{
		// Arrange.
		Uri uri = new("wss://gateway.test");
		using CloseRecordingWebSocketClient previousClient = new(Substitute.For<IWebSocketClient>(), _connectionState);
		await previousClient.DisconnectAsync(4000, "OP7 acknowledged"); // Its close event never came.
		using CloseRecordingWebSocketClient client = new(_innerClient, _connectionState);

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
		using CloseRecordingWebSocketClient client = new(_innerClient, _connectionState);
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
		using CloseRecordingWebSocketClient client = new(_innerClient, _connectionState);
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
		AsyncEventHandler<IWebSocketClient, SocketCloseEventArgs> disconnected = Substitute.For<AsyncEventHandler<IWebSocketClient, SocketCloseEventArgs>>();
		AsyncEventHandler<IWebSocketClient, SocketMessageEventArgs> messageReceived = Substitute.For<AsyncEventHandler<IWebSocketClient, SocketMessageEventArgs>>();
		AsyncEventHandler<IWebSocketClient, SocketErrorEventArgs> exceptionThrown = Substitute.For<AsyncEventHandler<IWebSocketClient, SocketErrorEventArgs>>();
		_innerClient.Proxy.Returns(proxy);
		_innerClient.DefaultHeaders.Returns(headers);
		_innerClient.AddDefaultHeader("name", "value").Returns(true);
		_innerClient.RemoveDefaultHeader("name").Returns(true);
		CloseRecordingWebSocketClient client = new(_innerClient, _connectionState);

		// Act.
		client.Connected += connected;
		client.Connected -= connected;
		client.Disconnected += disconnected;
		client.Disconnected -= disconnected;
		client.MessageReceived += messageReceived;
		client.MessageReceived -= messageReceived;
		client.ExceptionThrown += exceptionThrown;
		client.ExceptionThrown -= exceptionThrown;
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
		_innerClient.Received(1).Disconnected += disconnected;
		_innerClient.Received(1).Disconnected -= disconnected;
		_innerClient.Received(1).MessageReceived += messageReceived;
		_innerClient.Received(1).MessageReceived -= messageReceived;
		_innerClient.Received(1).ExceptionThrown += exceptionThrown;
		_innerClient.Received(1).ExceptionThrown -= exceptionThrown;
		_innerClient.Received(1).Dispose();
	}

	[TestMethod]
	public void Constructor_ThrowsArgumentNullException_WhenAnyParameterIsNull()
	{
		// Act & Assert.
		Assert.ThrowsExactly<ArgumentNullException>(() => new CloseRecordingWebSocketClient(null!, _connectionState));
		Assert.ThrowsExactly<ArgumentNullException>(() => new CloseRecordingWebSocketClient(_innerClient, null!));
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
