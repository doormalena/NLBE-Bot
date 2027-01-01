namespace NLBE_Bot.Tests.Models;

using System.Net;
using System.Net.WebSockets;
using System.Reflection;

/// <summary>Temporary: shows what HttpListener does on Linux. Expected to fail there.</summary>
[TestClass]
public class HttpListenerProofTests
{
	public TestContext TestContext
	{
		get; set;
	} = null!;

	[TestMethod]
	public async Task Close_DoesNotThrow_WhenAConnectionClosesBetweenTheCheckAndTheWrite()
	{
		if (OperatingSystem.IsWindows())
		{
			Assert.Inconclusive("Windows has another HttpListener.");
		}

		using HttpListener listener = new();
		int port = Random.Shared.Next(20000, 30000);
		listener.Prefixes.Add($"http://localhost:{port}/");
		listener.Start();
		using ClientWebSocket client = new();
		Task connect = client.ConnectAsync(new Uri($"ws://localhost:{port}/"), TestContext.CancellationToken);
		HttpListenerContext context = await listener.GetContextAsync();
		WebSocket socket = (await context.AcceptWebSocketAsync(null)).WebSocket;
		await connect;

		// The listener asks CanWrite right before it writes. The gateway closed the connection from another thread; here it
		// closes at that exact moment.
		Stream output = context.Response.OutputStream;
		FieldInfo field = output.GetType().GetField("_stream", BindingFlags.Instance | BindingFlags.NonPublic)!;
		field.SetValue(output, new AbortAfterCheckStream((Stream) field.GetValue(output)!, socket));

		listener.Close();
	}

	private sealed class AbortAfterCheckStream(Stream inner, WebSocket socket) : Stream
	{
		public override bool CanRead => inner.CanRead;
		public override bool CanSeek => false;
		public override long Length => throw new NotSupportedException();
		public override long Position
		{
			get => throw new NotSupportedException(); set => throw new NotSupportedException();
		}

		public override bool CanWrite
		{
			get
			{
				bool canWrite = inner.CanWrite;
				socket.Abort();
				return canWrite;
			}
		}

		public override void Flush()
		{
			inner.Flush();
		}

		public override int Read(byte[] buffer, int offset, int count)
		{
			return inner.Read(buffer, offset, count);
		}

		public override long Seek(long offset, SeekOrigin origin)
		{
			throw new NotSupportedException();
		}

		public override void SetLength(long value)
		{
			throw new NotSupportedException();
		}

		public override void Write(byte[] buffer, int offset, int count)
		{
			inner.Write(buffer, offset, count);
		}
	}
}
