namespace NLBE_Bot.Tests.Models;

using DSharpPlus.Entities;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Models;

[TestClass]
public class TankCardTests
{
	[TestMethod]
	public void ToAnnouncement_ShowsTheNameLinkDetailsTextAndPicture_WhenTheCardIsComplete()
	{
		// Arrange.
		TankCard card = new("WZ-120", "https://tank.example/page", "https://tank.example/image.webp", "China \u00B7 Medium Tank");

		// Act.
		IDiscordEmbed embed = card.ToAnnouncement("\uD83C\uDF89", "Text");

		// Assert.
		Assert.AreEqual("\uD83C\uDF89 Nieuw wekelijks event: de WZ-120!", embed.Title);
		Assert.AreEqual("https://tank.example/page", embed.Inner.Url.ToString());
		Assert.AreEqual("China \u00B7 Medium Tank\nText", embed.Description);
		Assert.AreEqual("https://tank.example/image.webp", embed.Thumbnail.Url.ToString());
	}

	[TestMethod]
	public void ToAnnouncement_ShowsOnlyTheNameAndText_WhenTheTankIsUnknown()
	{
		// Act.
		IDiscordEmbed embed = TankCard.Unknown("Tiger\\_I").ToAnnouncement("\uD83C\uDF89", "Text");

		// Assert.
		Assert.AreEqual("\uD83C\uDF89 Nieuw wekelijks event: de Tiger_I!", embed.Title);
		Assert.IsNull(embed.Inner.Url);
		Assert.IsNull(embed.Thumbnail);
		Assert.AreEqual("Text", embed.Description);
	}

	[TestMethod]
	public void ApplyTo_LeavesTheDescriptionAlone_WhenWithoutDetails()
	{
		// Arrange.
		DiscordEmbedBuilder builder = new()
		{
			Description = "Description"
		};

		// Act.
		new TankCard("Tiger I", string.Empty, string.Empty, "Germany").ApplyTo(builder, withDetails: false);

		// Assert.
		Assert.AreEqual("Description", builder.Description);
		Assert.AreEqual("Tiger I", builder.Title);
	}
}
