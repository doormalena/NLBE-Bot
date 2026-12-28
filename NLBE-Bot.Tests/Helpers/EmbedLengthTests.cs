namespace NLBE_Bot.Tests.Helpers;

using DSharpPlus.Entities;
using NLBE_Bot.Helpers;

[TestClass]
public class EmbedLengthTests
{
	[TestMethod]
	public void Of_CountsEveryTextThatDiscordLimits_WithoutTheWhiteSpaceAroundIt()
	{
		// Arrange.
		DiscordEmbed embed = new DiscordEmbedBuilder { Title = " 1 ", Description = "22\n" }
			.AddField("333", "4444\r\n")
			.AddField("5 5 5", "666666")
			.WithFooter("7777777")
			.WithAuthor("88888888", "https://example.com/not-counted")
			.WithUrl("https://example.com/not-counted")
			.Build();

		// Act.
		int length = EmbedLength.Of(embed);

		// Assert.
		Assert.AreEqual(1 + 2 + 3 + 4 + 5 + 6 + 7 + 8, length);
	}

	[TestMethod]
	public void Of_CountsNothing_WhenTheEmbedIsEmpty()
	{
		// Act.
		int length = EmbedLength.Of(new DiscordEmbedBuilder().Build());

		// Assert.
		Assert.AreEqual(0, length);
	}
}
