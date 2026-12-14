namespace NLBE_Bot.Tests.Models;

using DSharpPlus.Entities;
using NLBE_Bot.Models;

[TestClass]
public class WeeklyEventItemTests
{
	[TestMethod]
	public void Constructor_ReadsTheItemBack_WhenGeneratedByTheBot()
	{
		// Arrange.
		EmbedField field = new WeeklyEventItem(2345, "Player_1", "https://replay", WeeklyEventType.Most_assist_damage).GenerateEmbedField();

		// Act.
		WeeklyEventItem item = new(Field(field.Name, field.Value));

		// Assert.
		Assert.AreEqual("Meeste assist-damage:", field.Name);
		Assert.AreEqual("[Player_1](https://replay) `2345` assist-damage", field.Value);
		Assert.AreEqual(WeeklyEventType.Most_assist_damage, item.WeeklyEventType);
		Assert.AreEqual("Player_1", item.Player);
		Assert.AreEqual("https://replay", item.Url);
		Assert.AreEqual(2345, item.Value);
	}

	[TestMethod]
	public void Constructor_ReadsTheItem_WhenPostedWithTheEnglishName()
	{
		// Arrange.
		DiscordEmbedField field = Field("Most hits:", "[Player](https://replay) `12` hits");

		// Act.
		WeeklyEventItem item = new(field);

		// Assert.
		Assert.AreEqual(WeeklyEventType.Most_hits, item.WeeklyEventType);
		Assert.AreEqual("Player", item.Player);
		Assert.AreEqual(12, item.Value);
	}

	[TestMethod]
	public void Constructor_ReadsAnEmptyItem_WhenThereIsNoScoreYet()
	{
		// Arrange.
		EmbedField field = new WeeklyEventItem(WeeklyEventType.Most_exp).GenerateEmbedField();

		// Act.
		WeeklyEventItem item = new(Field(field.Name, field.Value));

		// Assert.
		Assert.AreEqual(WeeklyEventType.Most_exp, item.WeeklyEventType);
		Assert.AreEqual(string.Empty, item.Player);
		Assert.AreEqual(0, item.Value);
	}

	private static DiscordEmbedField Field(string name, string value)
	{
		return new DiscordEmbedBuilder().AddField(name, value).Build().Fields[0];
	}
}
