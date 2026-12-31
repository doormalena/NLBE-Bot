namespace NLBE_Bot.Tests.Models;

using NLBE_Bot.Models;

[TestClass]
public class ReconnectDelayTests
{
	private static readonly TimeSpan LongestDelay = TimeSpan.FromMinutes(5);

	private readonly ReconnectDelay _delay = new(TimeSpan.FromSeconds(10), LongestDelay);

	[TestMethod]
	public void Take_ReturnsAGrowingDelay_WhenConnectionsKeepClosing()
	{
		// Arrange.
		double[] expected = [0, 10, 20, 40, 80, 160, 300, 300];

		// Act.
		double[] delays = [.. Enumerable.Range(0, 100).Select(_ => CloseAndTake(TimeSpan.FromSeconds(1)).TotalSeconds)];

		// Assert.
		CollectionAssert.AreEqual(expected, delays[..8]);
		Assert.AreEqual(300, delays[^1]);
	}

	[TestMethod]
	public void Take_StartsFromTheBeginning_WhenAConnectionLasted()
	{
		// Arrange.
		CloseAndTake(TimeSpan.Zero);
		CloseAndTake(TimeSpan.Zero);

		// Act.
		TimeSpan afterGoodConnection = CloseAndTake(LongestDelay);
		TimeSpan afterFirstShortOne = CloseAndTake(TimeSpan.Zero);

		// Assert.
		Assert.AreEqual(TimeSpan.Zero, afterGoodConnection);
		Assert.AreEqual(TimeSpan.Zero, afterFirstShortOne);
	}

	[TestMethod]
	public void Take_ReturnsTheDelayOnce()
	{
		// Arrange.
		CloseAndTake(TimeSpan.Zero);
		TimeSpan first = CloseAndTake(TimeSpan.Zero);

		// Act.
		TimeSpan second = _delay.Take();

		// Assert.
		Assert.AreEqual(TimeSpan.FromSeconds(10), first);
		Assert.AreEqual(TimeSpan.Zero, second);
	}

	private TimeSpan CloseAndTake(TimeSpan lifetime)
	{
		_delay.ConnectionClosed(lifetime);
		return _delay.Take();
	}
}
