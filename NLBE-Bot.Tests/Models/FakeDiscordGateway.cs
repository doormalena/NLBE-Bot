namespace NLBE_Bot.Tests.Models;

using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;

/// <summary>
/// A gateway on this computer that greets every connection like Discord. The first connection ends as
/// <see cref="FirstConnectionEnd"/> says; the later ones work.
/// </summary>
internal sealed class FakeDiscordGateway : IDisposable
{
	private readonly HttpListener _listener = new();
	private readonly CancellationTokenSource _stop = new();
	private readonly FirstConnectionEnd _end;
	private readonly TaskCompletionSource _reconnected = new(TaskCreationOptions.RunContinuationsAsynchronously);
	private int _connections;

	public FakeDiscordGateway(FirstConnectionEnd end)
	{
		_end = end;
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
	/// Completes when the bot connects for the second time.
	/// </summary>
	public Task Reconnected => _reconnected.Task;

	public void Dispose()
	{
		_stop.Cancel();
		_listener.Close();
		_stop.Dispose();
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

				_ = ServeAsync(socketContext.WebSocket, isFirst);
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
			bool missesHeartbeats = isFirst && _end != FirstConnectionEnd.Refuse;
			await SendAsync(socket, missesHeartbeats ? "{\"op\":10,\"d\":{\"heartbeat_interval\":50}}" : "{\"op\":10,\"d\":{\"heartbeat_interval\":40000}}");

			if (isFirst && _end == FirstConnectionEnd.Refuse)
			{
				await socket.CloseOutputAsync((WebSocketCloseStatus) 4004, "Authentication failed.", _stop.Token);
			}

			byte[] buffer = new byte[4096];
			WebSocketReceiveResult result;

			do
			{
				result = await socket.ReceiveAsync(buffer, _stop.Token);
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

	/// <summary>Refuse the bot with code 4004.</summary>
	Refuse
}
