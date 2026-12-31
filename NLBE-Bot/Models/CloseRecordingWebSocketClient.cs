namespace NLBE_Bot.Models;

using DSharpPlus.AsyncEvents;
using DSharpPlus.EventArgs;
using DSharpPlus.Net.WebSocket;
using NLBE_Bot.Interfaces;
using System;
using System.Collections.Generic;
using System.Net;
using System.Threading.Tasks;

/// <summary>
/// Passes everything on to the WebSocket client of DSharpPlus, and remembers in <see cref="IDiscordConnectionState"/> the code
/// and reason when DSharpPlus closes the connection. The close event only has what Discord sent back, without the reason.
/// The messages, which include the login, are only passed on: never log or store them here.
/// </summary>
internal sealed class CloseRecordingWebSocketClient(IWebSocketClient client, IDiscordConnectionState connectionState) : IWebSocketClient
{
	private readonly IWebSocketClient _client = client ?? throw new ArgumentNullException(nameof(client));
	private readonly IDiscordConnectionState _connectionState = connectionState ?? throw new ArgumentNullException(nameof(connectionState));

	public IWebProxy Proxy => _client.Proxy;

	public IReadOnlyDictionary<string, string> DefaultHeaders => _client.DefaultHeaders;

	public event AsyncEventHandler<IWebSocketClient, SocketEventArgs> Connected
	{
		add => _client.Connected += value; remove => _client.Connected -= value;
	}

	public event AsyncEventHandler<IWebSocketClient, SocketCloseEventArgs> Disconnected
	{
		add => _client.Disconnected += value; remove => _client.Disconnected -= value;
	}

	public event AsyncEventHandler<IWebSocketClient, SocketMessageEventArgs> MessageReceived
	{
		add => _client.MessageReceived += value; remove => _client.MessageReceived -= value;
	}

	public event AsyncEventHandler<IWebSocketClient, SocketErrorEventArgs> ExceptionThrown
	{
		add => _client.ExceptionThrown += value; remove => _client.ExceptionThrown -= value;
	}

	public Task ConnectAsync(Uri uri)
	{
		// A close that never got its close event must not explain the close of this connection.
		_connectionState.TakeCloseRequest();
		return _client.ConnectAsync(uri);
	}

	public Task DisconnectAsync(int code = 1000, string message = "")
	{
		_connectionState.SetCloseRequest(new GatewayCloseRequest(code, message));
		return _client.DisconnectAsync(code, message);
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
}
