namespace NLBE_Bot.Tests.Models;

using System.Net.WebSockets;

[TestClass]
public class FakeDiscordGatewayTests
{
	public TestContext TestContext
	{
		get; set;
	} = null!;

	[TestMethod]
	public async Task DisposeAsync_DoesNotThrow_WhenAConnectionWasJustMade()
	{
		// It depends on the timing whether the gateway is still busy with the connection, so one attempt proves nothing.
		for (int attempt = 0; attempt < 500; attempt++)
		{
			// Arrange.
			FakeDiscordGateway gateway = new(FirstConnectionEnd.StaySilent);
			using ClientWebSocket first = new();
			using ClientWebSocket second = new();
			await first.ConnectAsync(gateway.Uri, TestContext.CancellationToken);
			await second.ConnectAsync(gateway.Uri, TestContext.CancellationToken);
			await gateway.Reconnected.WaitAsync(TestContext.CancellationToken);

			// Act & Assert: an exception fails the test.
			await gateway.DisposeAsync();
		}
	}
}
