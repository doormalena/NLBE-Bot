namespace NLBE_Bot.Tests.Helpers;

using NLBE_Bot.Helpers;
using NLBE_Bot.Interfaces;
using NSubstitute;

[TestClass]
public class TierTextTests
{
	private IDiscordMessageUtils _discordMessageUtilsMock = null!;

	[TestInitialize]
	public void Setup()
	{
		_discordMessageUtilsMock = Substitute.For<IDiscordMessageUtils>();
		_discordMessageUtilsMock.GetEmojiAsString(Arg.Any<string>()).Returns(call => call.Arg<string>());
	}

	[TestMethod]
	[DataRow(1, "I")]
	[DataRow(4, "IV")]
	[DataRow(9, "IX")]
	[DataRow(10, "X")]
	[DataRow(0, "0")]
	[DataRow(11, "11")]
	public void ToRoman_ReturnsTheNumeral_OrTheNumberWhenItIsNotATier(int tier, string expected)
	{
		// Act.
		string result = TierText.ToRoman(tier);

		// Assert.
		Assert.AreEqual(expected, result);
	}

	[TestMethod]
	public void ReadTitle_ReadsBackEveryTier()
	{
		for (int tier = 1; tier <= 10; tier++)
		{
			// Act.
			int result = TierText.ReadTitle(TierText.Format(tier), _discordMessageUtilsMock);

			// Assert.
			Assert.AreEqual(tier, result);
		}
	}

	[TestMethod]
	[DataRow("Tier :nine:", 9)]
	[DataRow("Tier :keycap_ten:", 10)]
	[DataRow("Tier IX ", 9)]
	[DataRow("Tier ", 0)]
	[DataRow("Tier XI", 0)]
	[DataRow("Tier IX tanks", 0)]
	[DataRow("IX", 0)]
	[DataRow("Something else", 0)]
	[DataRow(null, 0)]
	public void ReadTitle_ReadsOldTitlesAndIgnoresOtherTexts(string? title, int expected)
	{
		// Act.
		int result = TierText.ReadTitle(title, _discordMessageUtilsMock);

		// Assert.
		Assert.AreEqual(expected, result);
	}
}
