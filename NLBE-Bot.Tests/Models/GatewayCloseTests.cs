namespace NLBE_Bot.Tests.Models;

using NLBE_Bot.Models;

[TestClass]
public class GatewayCloseTests
{
	[TestMethod]
	public void AllowsReconnect_FollowsTheTableOfDiscord()
	{
		// Arrange.
		int[] expected = [4001, 4002, 4003, 4005, 4007, 4008, 4009];

		// Act.
		int[] codes = [.. Enumerable.Range(-1, 6000).Where(GatewayClose.AllowsReconnect)];

		// Assert.
		// Without 4000: DSharpPlus reconnects after that one itself.
		CollectionAssert.AreEqual(expected, codes);
	}
}
