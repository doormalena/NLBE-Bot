namespace NLBE_Bot.Tests.Helpers;

using NLBE_Bot.Helpers;

[TestClass]
public class DeploymentLinksTests
{
	[TestMethod]
	public void Constructor_ThrowsArgumentNullException_WhenTheStatusIsNull()
	{
		// Act & Assert.
		Assert.ThrowsExactly<ArgumentNullException>(() => new DeploymentLinks(null!));
	}
}
