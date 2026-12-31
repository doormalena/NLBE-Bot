namespace NLBE_Bot.Models;

using DSharpPlus.AsyncEvents;
using DSharpPlus.EventArgs;
using DSharpPlus.Net.WebSocket;
using Microsoft.Extensions.Logging;
using NLBE_Bot.Interfaces;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Threading.Tasks;

/// <summary>
/// Passes everything on to the WebSocket client of DSharpPlus, and remembers in <see cref="IDiscordConnectionState"/> the code
/// and reason when DSharpPlus closes the connection. The close event only has what Discord sent back, without the reason.
/// It also makes sure that DSharpPlus reconnects after a close of its own (see <see cref="DisconnectAsync"/>) and after a close by
/// Discord that allows it (see <see cref="GatewayClose"/>), but not too often (see <see cref="ReconnectDelay"/>).
/// The messages, which include the login, are only passed on: never log or store them here.
/// </summary>
internal sealed class CloseRecordingWebSocketClient : IWebSocketClient
{
	private const int NormalClosure = 1000;
	private const int ReconnectCode = 4000;

	private readonly IWebSocketClient _client;
	private readonly IDiscordConnectionState _connectionState;
	private readonly ReconnectDelay _reconnectDelay;
	private readonly ILogger<CloseRecordingWebSocketClient> _logger;
	private readonly TimeSpan _closeTimeout;
	private readonly TaskCompletionSource _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
	private volatile bool _isGivenUp;
	private long _connectedAt;

	/// <param name="reconnectDelay">Shared by all connections.</param>
	/// <param name="closeTimeout">How long to wait until Discord confirms a close before the connection is given up.</param>
	public CloseRecordingWebSocketClient(IWebSocketClient client, IDiscordConnectionState connectionState, ReconnectDelay reconnectDelay, ILogger<CloseRecordingWebSocketClient> logger, TimeSpan closeTimeout)
	{
		_client = client ?? throw new ArgumentNullException(nameof(client));
		_connectionState = connectionState ?? throw new ArgumentNullException(nameof(connectionState));
		_reconnectDelay = reconnectDelay ?? throw new ArgumentNullException(nameof(reconnectDelay));
		_logger = logger ?? throw new ArgumentNullException(nameof(logger));
		_closeTimeout = closeTimeout;

		// DSharpPlus must hear nothing more from a connection that was given up: it already uses a new one.
		_client.Disconnected += (_, e) => _closed.TrySetResult() ? ReportCloseAsync(HideWhenReconnectIsAllowed(e)) : Task.CompletedTask;
		_client.MessageReceived += (_, e) => _isGivenUp ? Task.CompletedTask : RaiseAsync(MessageReceived, e);
		_client.ExceptionThrown += (_, e) => _isGivenUp ? Task.CompletedTask : RaiseAsync(ExceptionThrown, e);
	}

	public IWebProxy Proxy => _client.Proxy;

	public IReadOnlyDictionary<string, string> DefaultHeaders => _client.DefaultHeaders;

	public event AsyncEventHandler<IWebSocketClient, SocketEventArgs> Connected
	{
		add => _client.Connected += value; remove => _client.Connected -= value;
	}

	public event AsyncEventHandler<IWebSocketClient, SocketCloseEventArgs>? Disconnected;

	public event AsyncEventHandler<IWebSocketClient, SocketMessageEventArgs>? MessageReceived;

	public event AsyncEventHandler<IWebSocketClient, SocketErrorEventArgs>? ExceptionThrown;

	public async Task ConnectAsync(Uri uri)
	{
		TimeSpan delay = _reconnectDelay.Take();

		if (delay > TimeSpan.Zero)
		{
			_logger.LogWarning("The connections to Discord keep closing soon after they are made; the bot waits {Seconds} seconds before it connects again.", delay.TotalSeconds);
			await Task.Delay(delay);
		}

		// A close that never got its close event must not explain the close of this connection.
		_connectionState.TakeCloseRequest();
		_connectedAt = Stopwatch.GetTimestamp();
		await _client.ConnectAsync(uri);
	}

	/// <summary>
	/// Closes the connection. DSharpPlus gives every code but 1000 (a stop) to connect again, but it does not when Discord
	/// confirms one of 4001 to 4999, such as its own 4001 after missed heartbeats, and it waits for that confirmation without
	/// a limit. So Discord gets 4000 instead of those codes, and a close that is not confirmed in time is reported as closed.
	/// </summary>
	public Task DisconnectAsync(int code = NormalClosure, string message = "")
	{
		_connectionState.SetCloseRequest(new GatewayCloseRequest(code, message));
		Task close = _client.DisconnectAsync(code is > ReconnectCode and < 5000 ? ReconnectCode : code, message);
		return code == NormalClosure ? close : GiveUpWhenNotClosedAsync();
	}

	public Task SendMessageAsync(string message)
	{
		return _client.SendMessageAsync(message);
	}

	public bool AddDefaultHeader(string name, string value)
	{
		return _client.AddDefaultHeader(name, value);
	}

	public bool RemoveDefaultHeader(string name)
	{
		return _client.RemoveDefaultHeader(name);
	}

	public void Dispose()
	{
		_client.Dispose();
	}

	private async Task GiveUpWhenNotClosedAsync()
	{
		await _closed.Task.WaitAsync(_closeTimeout).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

		if (!_closed.TrySetResult())
		{
			return;
		}

		_isGivenUp = true;
		_logger.LogWarning("Discord did not confirm the close of the connection within {Seconds} seconds; the bot gives up this connection.", _closeTimeout.TotalSeconds);

		try
		{
			await ReportCloseAsync(new SocketCloseEventArgs());
		}
		catch (Exception ex)
		{
			// DSharpPlus does not look at the result of a close, so nobody else would log this.
			_logger.LogError(ex, "The bot could not reconnect to Discord: restart the bot.");
		}
	}

	/// <summary>
	/// DSharpPlus does not reconnect after the codes 4001 to 4999, but does after an event without a code. The code itself can't be
	/// changed, so the real one goes to the log through the connection state.
	/// </summary>
	private SocketCloseEventArgs HideWhenReconnectIsAllowed(SocketCloseEventArgs e)
	{
		if (!GatewayClose.AllowsReconnect(e.CloseCode))
		{
			return e;
		}

		_connectionState.SetHiddenClose(new GatewayClose(e.CloseCode, e.CloseMessage));
		return new SocketCloseEventArgs();
	}

	private Task ReportCloseAsync(SocketCloseEventArgs e)
	{
		_reconnectDelay.ConnectionClosed(Stopwatch.GetElapsedTime(_connectedAt));
		return RaiseAsync(Disconnected, e);
	}

	private Task RaiseAsync<TArgs>(AsyncEventHandler<IWebSocketClient, TArgs>? handler, TArgs e) where TArgs : AsyncEventArgs
	{
		return handler?.Invoke(this, e) ?? Task.CompletedTask;
	}
}
