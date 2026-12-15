namespace NLBE_Bot.Tests.Models;

using NLBE_Bot.Models;

[TestClass]
public class TierTests
{
	[TestMethod]
	public void IsEditedWithRedundance_ReturnsFalse_WhenNotMarked()
	{
		// Arrange.
		Tier tier = new();

		// Act.
		bool result = tier.IsEditedWithRedundance();

		// Assert.
		Assert.IsFalse(result);
	}

	[TestMethod]
	public void IsEditedWithRedundance_ReturnsTrue_WhenMarked()
	{
		// Arrange.
		Tier tier = new();

		// Act.
		tier.MarkEditedWithRedundance();

		// Assert.
		Assert.IsTrue(tier.IsEditedWithRedundance());
	}
}
