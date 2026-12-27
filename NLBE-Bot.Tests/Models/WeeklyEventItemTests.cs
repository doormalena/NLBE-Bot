namespace NLBE_Bot.Tests.Models;

using DSharpPlus.Entities;
using NLBE_Bot.Models;

[TestClass]
public class WeeklyEventItemTests
{
	[TestMethod]
	public void Constructor_ReadsTheItem_WhenPostedInTheFormatBeforeTheTop10()
	{
		// Arrange.
		DiscordEmbedField field = Field("Meeste assist-damage:", "[Player_1](https://replay) `2345` assist-damage");

		// Act.
		WeeklyEventItem item = new(field);

		// Assert.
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
		DiscordEmbedField field = Field("Meeste XP:", "Nog geen topscore. Pak jij hem? \uD83D\uDCAA");

		// Act.
		WeeklyEventItem item = new(field);

		// Assert.
		Assert.AreEqual(WeeklyEventType.Most_exp, item.WeeklyEventType);
		Assert.AreEqual(string.Empty, item.Player);
		Assert.AreEqual(0, item.Value);
	}

	[TestMethod]
	public void Constructor_ReadsNothing_WhenTheFieldIsNotACategory()
	{
		// Act.
		WeeklyEventItem item = new(Field("Records", "text"));

		// Assert.
		Assert.AreEqual(string.Empty, item.Player);
		Assert.AreEqual(0, item.Value);
	}

	[TestMethod]
	public void TryParseTopLine_ReadsTheLineBack_WhenGeneratedByTheBot()
	{
		// Arrange.
		string line = new WeeklyEventItem(3456, "Player_1", "https://replay", WeeklyEventType.Most_damage).GenerateTopLine(3);

		// Act.
		bool parsed = WeeklyEventItem.TryParseTopLine(line, out WeeklyEventItem item);

		// Assert.
		Assert.AreEqual("3. [Player_1](https://replay) `3456` damage", line);
		Assert.IsTrue(parsed);
		Assert.AreEqual("Player_1", item.Player);
		Assert.AreEqual("https://replay", item.Url);
		Assert.AreEqual(3456, item.Value);
		Assert.AreEqual(WeeklyEventType.Most_damage, item.WeeklyEventType);
	}

	[TestMethod]
	[DataRow("")]
	[DataRow("Nog geen topscore")]
	[DataRow("[Player](https://replay) `12` damage")]
	public void TryParseTopLine_ReturnsFalse_WhenTheLineIsNotAPlace(string line)
	{
		// Act.
		bool parsed = WeeklyEventItem.TryParseTopLine(line, out _);

		// Assert.
		Assert.IsFalse(parsed);
	}

	[TestMethod]
	[DataRow(WeeklyEventType.Most_exp, "XP: [Player_1](https://replay) `1520`")]
	[DataRow(WeeklyEventType.Most_credits, "Credits: [Player_1](https://replay) `1520`")]
	[DataRow(WeeklyEventType.Most_damage_bounced, "Geblokkeerd: [Player_1](https://replay) `1520`")]
	[DataRow(WeeklyEventType.Most_assist_damage, "Assist: [Player_1](https://replay) `1520`")]
	[DataRow(WeeklyEventType.Most_destroyed, "Vernietigd: [Player_1](https://replay) `1520`")]
	[DataRow(WeeklyEventType.Most_hits, "Penetraties: [Player_1](https://replay) `1520`")]
	public void TryParseRecord_ReadsTheRecordBack_WhenGeneratedByTheBot(WeeklyEventType type, string expected)
	{
		// Arrange.
		string text = new WeeklyEventItem(1520, "Player_1", "https://replay", type).GenerateRecordText();

		// Act.
		bool parsed = WeeklyEventItem.TryParseRecord(text, out WeeklyEventItem item);

		// Assert.
		Assert.AreEqual(expected, text);
		Assert.IsTrue(parsed);
		Assert.AreEqual(type, item.WeeklyEventType);
		Assert.AreEqual("Player_1", item.Player);
		Assert.AreEqual(1520, item.Value);
	}

	[TestMethod]
	[DataRow("")]
	[DataRow("Onbekend: [Player](https://replay) `12`")]
	[DataRow("XP: geen score")]
	public void TryParseRecord_ReturnsFalse_WhenTheTextIsNotARecord(string text)
	{
		// Act.
		bool parsed = WeeklyEventItem.TryParseRecord(text, out _);

		// Assert.
		Assert.IsFalse(parsed);
	}

	[TestMethod]
	public void IsRecordType_ReturnsFalseOnlyForDamage_WhenCalled()
	{
		// Act and assert.
		Assert.IsFalse(WeeklyEventItem.IsRecordType(WeeklyEventType.Most_damage));
		Assert.IsTrue(WeeklyEventItem.IsRecordType(WeeklyEventType.Most_exp));
	}

	[TestMethod]
	[DataRow("NLBE", "[[NLBE] Player_1](https://replay) `1520`", DisplayName = "NLBE")]
	[DataRow("NLBE2", "[[NLBE2] Player_1](https://replay) `1520`", DisplayName = "NLBE2")]
	[DataRow("A-_9", "[[A-_9] Player_1](https://replay) `1520`", DisplayName = "Every kind of character")]
	[DataRow("", "[Player_1](https://replay) `1520`", DisplayName = "No clan: no brackets")]
	public void TryParse_SeparatesTheClanTagFromThePlayer_WhenGeneratedByTheBot(string clanTag, string expected)
	{
		// Arrange.
		string line = new WeeklyEventItem(1520, "Player_1", "https://replay", WeeklyEventType.Most_damage, clanTag).GenerateTopLine(10);
		string record = new WeeklyEventItem(1520, "Player_1", "https://replay", WeeklyEventType.Most_exp, clanTag).GenerateRecordText();

		// Act.
		bool lineParsed = WeeklyEventItem.TryParseTopLine(line, out WeeklyEventItem top);
		bool recordParsed = WeeklyEventItem.TryParseRecord(record, out WeeklyEventItem best);

		// Assert.
		Assert.AreEqual("10. " + expected + " damage", line);
		Assert.AreEqual("XP: " + expected, record);
		Assert.IsTrue(lineParsed);
		Assert.IsTrue(recordParsed);
		Assert.AreEqual("Player_1", top.Player);
		Assert.AreEqual(clanTag, top.ClanTag);
		Assert.AreEqual("Player_1", best.Player);
		Assert.AreEqual(clanTag, best.ClanTag);
	}

	[TestMethod]
	[DataRow("](https://evil) [x")]
	[DataRow("TOOLONG")]
	[DataRow("@you")]
	[DataRow(null)]
	public void ClanTag_IsLeftOut_WhenAReplayHoldsSomethingElse(string? clanTag)
	{
		// Act.
		WeeklyEventItem item = new(1520, "Player_1", "https://replay", WeeklyEventType.Most_damage, clanTag!);

		// Assert.
		Assert.AreEqual(string.Empty, item.ClanTag);
		Assert.AreEqual("1. [Player_1](https://replay) `1520` damage", item.GenerateTopLine(1));
	}

	private static DiscordEmbedField Field(string name, string value)
	{
		return new DiscordEmbedBuilder().AddField(name, value).Build().Fields[0];
	}
}
