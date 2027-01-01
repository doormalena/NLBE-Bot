namespace NLBE_Bot.Tests.Models;

using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;

/// <summary>
/// A gateway on this computer that greets every connection like Discord. The first connection ends as
/// <see cref="FirstConnectionEnd"/> says; the later ones work.
/// </summary>
internal sealed class FakeDiscordGateway : IAsyncDisposable
{
	internal const int IdentifyOpCode = 2;
	internal const int ResumeOpCode = 6;

	private readonly HttpListener _listener = new();
	private readonly CancellationTokenSource _stop = new();
	private readonly FirstConnectionEnd _end;
	private readonly TaskCompletionSource _reconnected = new(TaskCreationOptions.RunContinuationsAsynchronously);
	private readonly Lock _servingLock = new();
	private readonly List<Task> _serving = [];
	private bool _isStopping;
	private int _connections;

	private readonly int _closeCode;
	private readonly bool _acceptsResume;

	/// <param name="closeCode">The code for <see cref="FirstConnectionEnd.CloseItself"/>.</param>
	/// <param name="acceptsResume">False to answer an attempt to resume the session with Invalid Session (opcode 9).</param>
	public FakeDiscordGateway(FirstConnectionEnd end, int closeCode = 0, bool acceptsResume = true)
	{
		_end = end;
		_closeCode = closeCode;
		_acceptsResume = acceptsResume;
		int port = FindFreePort();
		Uri = new Uri($"ws://localhost:{port}/");
		_listener.Prefixes.Add($"http://localhost:{port}/");
		_listener.Start();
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

	/// <summary>
	/// Ends the connections before it closes the listener: on Linux the listener also writes to every open connection when it
	/// closes, and throws when the connection closes itself at that moment.
	/// </summary>
	public async ValueTask DisposeAsync()
	{
		Task[] serving;

		lock (_servingLock)
		{
			_isStopping = true;
			serving = [.. _serving];
		}

		try
		{
			await _stop.CancelAsync();
			await Task.WhenAll(serving);
		}
		finally
		{
			_listener.Close();
			_stop.Dispose();
		}
	}

	private static int FindFreePort()
	{
		using TcpListener listener = new(IPAddress.Loopback, 0);
		listener.Start();
		return ((IPEndPoint) listener.LocalEndpoint).Port;
	}

	private async Task AcceptAsync()
	{
		try
		{
			while (true)
			{
				HttpListenerContext context = await _listener.GetContextAsync();
				HttpListenerWebSocketContext socketContext = await context.AcceptWebSocketAsync(null);
				bool isFirst = Interlocked.Increment(ref _connections) == 1;

				if (!isFirst)
				{
					_reconnected.TrySetResult();
				}

				lock (_servingLock)
				{
					if (_isStopping)
					{
						return; // Nothing else uses this connection, so the listener can close it.
					}

					_serving.Add(ServeAsync(socketContext.WebSocket, isFirst));
				}
			}
		}
		catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException or InvalidOperationException)
		{
			// The test is done.
		}
	}

	private async Task ServeAsync(WebSocket socket, bool isFirst)
	{
		try
		{
			// Only a connection that has to miss heartbeats gets a short interval: a refusal can be read late on a slow computer.
			bool missesHeartbeats = isFirst && _end != FirstConnectionEnd.CloseItself;
			await SendAsync(socket, missesHeartbeats ? "{\"op\":10,\"d\":{\"heartbeat_interval\":50}}" : "{\"op\":10,\"d\":{\"heartbeat_interval\":40000}}");

			if (isFirst && _end == FirstConnectionEnd.CloseItself)
			{
				await socket.CloseOutputAsync((WebSocketCloseStatus) _closeCode, "Closed by test", _stop.Token);
			}

			byte[] buffer = new byte[4096];
			WebSocketReceiveResult result;

			do
			{
				result = await socket.ReceiveAsync(buffer, _stop.Token);

				if (!isFirst && result.MessageType == WebSocketMessageType.Text)
				{
					await HandleMessageAsync(socket, buffer.AsMemory(0, result.Count));
				}
			}
			while (result.MessageType != WebSocketMessageType.Close);

			ReceivedCloseCodes.Enqueue((int) result.CloseStatus!);

			if (isFirst && _end == FirstConnectionEnd.StaySilent)
			{
				await Task.Delay(Timeout.Infinite, _stop.Token);
			}

			if (socket.State == WebSocketState.CloseReceived)
			{
				await socket.CloseOutputAsync(result.CloseStatus.Value, null, _stop.Token);
			}
		}
		catch (Exception ex) when (ex is OperationCanceledException or WebSocketException or ObjectDisposedException or HttpListenerException)
		{
			// The bot dropped the connection, or the test is done.
		}
		finally
		{
			socket.Abort();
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
		return socket.SendAsync(Encoding.UTF8.GetBytes(message), WebSocketMessageType.Text, true, _stop.Token);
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
