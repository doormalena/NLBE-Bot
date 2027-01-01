namespace NLBE_Bot.Tests.Models;

using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;

/// <summary>Temporary: shows what HttpListener does on Linux. Expected to fail there.</summary>
[TestClass]
public class HttpListenerProofTests
{
	private const int Attempts = 200;
	private const int Connections = 40;

	public TestContext TestContext
	{
		get; set;
	} = null!;

	[TestMethod]
	public async Task Close_DoesNotThrow_WhenConnectionsAreClosing()
	{
		List<Exception> failures = [];

		for (int attempt = 0; attempt < Attempts; attempt++)
		{
			(HttpListener listener, int port) = Start();
			List<ClientWebSocket> clients = [];
			List<WebSocket> sockets = [];

			for (int i = 0; i < Connections; i++)
			{
				ClientWebSocket client = new();
				clients.Add(client);
				Task connect = client.ConnectAsync(new Uri($"ws://localhost:{port}/"), TestContext.CancellationToken);
				HttpListenerContext context = await listener.GetContextAsync();
				sockets.Add((await context.AcceptWebSocketAsync(null)).WebSocket);
				await connect;
			}

			using Barrier barrier = new(2);
			sockets.Reverse(); // The order in which the listener closes them, so the two keep meeting.
			Task abort = Task.Run(() =>
			{
				barrier.SignalAndWait();
				sockets.ForEach(socket => socket.Abort());
			}, TestContext.CancellationToken);

			try
			{
				barrier.SignalAndWait(TestContext.CancellationToken);
				listener.Close();
			}
			catch (Exception ex)
			{
				failures.Add(ex);
			}

			await abort;
			clients.ForEach(client => client.Dispose());
		}

		Assert.IsEmpty(failures, $"{failures.Count} of {Attempts} attempts failed. The first: {failures.FirstOrDefault()}");
	}

	[TestMethod]
	public void FreePort_IsNotThePortOfAnHttpListener()
	{
		(HttpListener listener, int port) = Start();
		using TcpListener other = new(IPAddress.Loopback, port);

		try
		{
			// This is how the gateway looked for a free port.
			Assert.ThrowsExactly<SocketException>(other.Start, "The port of a running HttpListener looks free.");
		}
		finally
		{
			listener.Close();
		}
	}

	private static (HttpListener Listener, int Port) Start()
	{
		while (true)
		{
			int port = Random.Shared.Next(20000, 30000);
			HttpListener listener = new();
			listener.Prefixes.Add($"http://localhost:{port}/");

			try
			{
				listener.Start();
				return (listener, port);
			}
			catch (HttpListenerException)
			{
				// Taken: try another port.
			}
		}
	}
}
