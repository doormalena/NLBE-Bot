namespace NLBE_Bot.Tests.Models;

using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;

/// <summary>
/// A gateway on this computer that greets every connection like Discord. The first connection ends as
/// <see cref="FirstConnectionEnd"/> says; the later ones work.
/// It answers the WebSocket handshake itself instead of using <see cref="HttpListener"/>, which can't choose a free port and on
/// Linux throws when it closes while one of its connections is closing.
/// </summary>
internal sealed class FakeDiscordGateway : IDisposable
{
	internal const int IdentifyOpCode = 2;
	internal const int ResumeOpCode = 6;

	private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
	private readonly CancellationTokenSource _stop = new();
	private readonly CancellationToken _stopToken;
	private readonly FirstConnectionEnd _end;
	private readonly TaskCompletionSource _reconnected = new(TaskCreationOptions.RunContinuationsAsynchronously);
	private readonly int _closeCode;
	private readonly bool _acceptsResume;

	/// <param name="closeCode">The code for <see cref="FirstConnectionEnd.CloseItself"/>.</param>
	/// <param name="acceptsResume">False to answer an attempt to resume the session with Invalid Session (opcode 9).</param>
	public FakeDiscordGateway(FirstConnectionEnd end, int closeCode = 0, bool acceptsResume = true)
	{
		_end = end;
		_closeCode = closeCode;
		_acceptsResume = acceptsResume;
		_stopToken = _stop.Token;
		_listener.Start();
		Uri = new Uri($"ws://{_listener.LocalEndpoint}/");
		_ = AcceptAsync();
	}

	public Uri Uri
	{
		get;
	}

	/// <summary>
	/// The close codes the bot sent.
	/// </summary>
	public ConcurrentQueue<int> ReceivedCloseCodes { get; } = new();

	/// <summary>
	/// How the bot logged in after the first connection: opcode 2 for a new session, 6 to resume the old one.
	/// </summary>
	public Channel<int> Logins { get; } = Channel.CreateUnbounded<int>();

	/// <summary>
	/// Completes when the bot connects for the second time.
	/// </summary>
	public Task Reconnected => _reconnected.Task;

	public void Dispose()
	{
		_stop.Cancel();
		_listener.Dispose();
		_stop.Dispose();
	}

	private async Task AcceptAsync()
	{
		try
		{
			bool isFirst = true;

			while (true)
			{
				TcpClient client = await _listener.AcceptTcpClientAsync(_stopToken);
				_ = ServeAsync(client, isFirst);
				isFirst = false;
			}
		}
		catch (Exception ex) when (ex is OperationCanceledException or SocketException or ObjectDisposedException)
		{
			// The test is done.
		}
	}

	private async Task ServeAsync(TcpClient client, bool isFirst)
	{
		try
		{
			using (client)
			{
				using WebSocket socket = await AcceptWebSocketAsync(client.GetStream());

				if (!isFirst)
				{
					_reconnected.TrySetResult();
				}

				await ServeAsync(socket, isFirst);
			}
		}
		catch (Exception ex) when (ex is OperationCanceledException or WebSocketException or IOException or ObjectDisposedException)
		{
			// The bot dropped the connection, or the test is done.
		}
	}

	private async Task<WebSocket> AcceptWebSocketAsync(NetworkStream stream)
	{
		const string keyHeader = "Sec-WebSocket-Key:";
		string? key = null;

		// The bot sends nothing after the request until it has the answer, so the reader can't take a part of the first message.
		using StreamReader reader = new(stream, Encoding.ASCII, leaveOpen: true);

		while (await reader.ReadLineAsync(_stopToken) is { Length: > 0 } line)
		{
			if (line.StartsWith(keyHeader, StringComparison.OrdinalIgnoreCase))
			{
				key = line[keyHeader.Length..].Trim();
			}
		}

		// The WebSocket protocol prescribes this text and SHA-1 (RFC 6455, section 4.2.2).
		string accept = Convert.ToBase64String(SHA1.HashData(Encoding.ASCII.GetBytes(key + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11")));
		string answer = $"HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: {accept}\r\n\r\n";
		await stream.WriteAsync(Encoding.ASCII.GetBytes(answer), _stopToken);
		return WebSocket.CreateFromStream(stream, new WebSocketCreationOptions { IsServer = true });
	}

	private async Task ServeAsync(WebSocket socket, bool isFirst)
	{
		// Only a connection that has to miss heartbeats gets a short interval: a refusal can be read late on a slow computer.
		bool missesHeartbeats = isFirst && _end != FirstConnectionEnd.CloseItself;
		await SendAsync(socket, missesHeartbeats ? "{\"op\":10,\"d\":{\"heartbeat_interval\":50}}" : "{\"op\":10,\"d\":{\"heartbeat_interval\":40000}}");

		if (isFirst && _end == FirstConnectionEnd.CloseItself)
		{
			await socket.CloseOutputAsync((WebSocketCloseStatus) _closeCode, "Closed by test", _stopToken);
		}

		byte[] buffer = new byte[4096];
		WebSocketReceiveResult result;

		do
		{
			result = await socket.ReceiveAsync(buffer, _stopToken);

			if (!isFirst && result.MessageType == WebSocketMessageType.Text)
			{
				await HandleMessageAsync(socket, buffer.AsMemory(0, result.Count));
			}
		}
		while (result.MessageType != WebSocketMessageType.Close);

		ReceivedCloseCodes.Enqueue((int) result.CloseStatus!);

		if (isFirst && _end == FirstConnectionEnd.StaySilent)
		{
			await Task.Delay(Timeout.Infinite, _stopToken);
		}

		if (socket.State == WebSocketState.CloseReceived)
		{
			await socket.CloseOutputAsync(result.CloseStatus.Value, null, _stopToken);
		}
	}

	private async Task HandleMessageAsync(WebSocket socket, ReadOnlyMemory<byte> message)
	{
		using JsonDocument json = JsonDocument.Parse(message);
		int opCode = json.RootElement.GetProperty("op").GetInt32();

		if (opCode is IdentifyOpCode or ResumeOpCode)
		{
			Logins.Writer.TryWrite(opCode);
		}

		if (opCode == ResumeOpCode && !_acceptsResume)
		{
			await SendAsync(socket, "{\"op\":9,\"d\":false}");
		}
	}

	private Task SendAsync(WebSocket socket, string message)
	{
		return socket.SendAsync(Encoding.UTF8.GetBytes(message), WebSocketMessageType.Text, true, _stopToken);
	}
}

internal enum FirstConnectionEnd
{
	/// <summary>Confirm the close of the bot with the same code.</summary>
	Confirm,

	/// <summary>Never confirm the close of the bot, as when the connection hangs.</summary>
	StaySilent,

	/// <summary>Close the connection right after the greeting.</summary>
	CloseItself
}
