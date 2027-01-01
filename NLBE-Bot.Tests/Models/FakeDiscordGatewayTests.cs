namespace NLBE_Bot.Tests.Models;

using System.Net.WebSockets;

[TestClass]
public class FakeDiscordGatewayTests
{
	private const int Attempts = 300; // It depends on the timing, so one attempt proves nothing.
	private const int Connections = 8;

	public TestContext TestContext
	{
		get; set;
	} = null!;

	[TestMethod]
	public async Task Dispose_DoesNotThrow_WhenConnectionsAreClosing()
	{
		// Arrange.
		List<Exception> failures = [];

		for (int attempt = 0; attempt < Attempts; attempt++)
		{
			FakeDiscordGateway? gateway = null;
			ClientWebSocket[] clients = [.. Enumerable.Range(0, Connections).Select(_ => new ClientWebSocket())];

			try
			{
				gateway = new FakeDiscordGateway(FirstConnectionEnd.Confirm);
				await Task.WhenAll(clients.Select(client => client.ConnectAsync(gateway.Uri, TestContext.CancellationToken)));
				await Task.WhenAll(clients.Select(client => client.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, TestContext.CancellationToken)));
				Thread.SpinWait(attempt * 20); // Another moment in every attempt.

				// Act.
				gateway.Dispose();
			}
			catch (Exception ex)
			{
				failures.Add(ex);
			}
			finally
			{
				Array.ForEach(clients, client => client.Dispose());
			}
		}

		// Assert.
		Assert.IsEmpty(failures, $"{failures.Count} of {Attempts} attempts failed. The first: {failures.FirstOrDefault()}");
	}
}
