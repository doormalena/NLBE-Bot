namespace NLBE_Bot.Tests.Helpers;

using NLBE_Bot.Helpers;

[TestClass]
public class ReplayResultParserTests
{
	private const string Link = "https://replays.wotinspector.com/en/view/c92d0ff6e53142d952ff7beedca5c434";

	/// <summary>
	/// The format of the released bot, as in the mastery replays channel.
	/// </summary>
	private const string ReleasedFormat =
		"Link: [M47 Chevalier, train](" + Link + ")\n" +
		"Speler: **MARABUNTA\\_J4F**\n" +
		"Clan: **NLBE**\n" +
		"Tank: **M47 Chevalier**\n" +
		"Tier: :keycap_ten:\n" +
		"Damage: **4342**\n" +
		"Damage bounced: **0**\n" +
		"Assist damage: **863**\n" +
		"Positie in HOF: **1**\n" +
		"Achievements:\n" +
		"```Mastery badge: Ace Tanker```";

	/// <summary>
	/// The format before the replay card, with a line per value.
	/// </summary>
	private const string LineFormat =
		"Link: [Tiger II, Himmelsdorf](" + Link + ")\r\n" +
		"Player: **Bob**\r\n" +
		"Clan: **NLBE**\r\n" +
		"Vehicle: **Tiger II**\r\n" +
		"Tier: 8\r\n" +
		"Damage: **3500**\r\n" +
		"Damage assisted (total): **1200**\r\n" +
		"Damage blocked: **400**\r\n" +
		"Hall of Fame position: **2**\r\n";

	[TestMethod]
	public void Parse_ReadsTheEntry_InTheReleasedFormat()
	{
		// Act.
		ParsedReplayResult? result = ReplayResultParser.Parse("Resultaat", ReleasedFormat, emoji => emoji == ":keycap_ten:" ? 10 : 0);

		// Assert.
		Assert.IsNotNull(result);
		Assert.AreEqual(1, result.Position);
		Assert.IsNotNull(result.Entry);
		Assert.AreEqual(Link, result.Entry.Link);
		Assert.AreEqual("MARABUNTA_J4F", result.Entry.Speler);
		Assert.AreEqual("M47 Chevalier", result.Entry.Tank);
		Assert.AreEqual(10, result.Entry.Tier);
		Assert.AreEqual(4342, result.Entry.Damage);
	}

	[TestMethod]
	public void Parse_ReadsTheEntry_InTheLineFormat()
	{
		// Act.
		ParsedReplayResult? result = ReplayResultParser.Parse("Hoera! :trophy:", LineFormat, _ => 0);

		// Assert.
		Assert.IsNotNull(result);
		Assert.AreEqual(2, result.Position);
		Assert.IsNotNull(result.Entry);
		Assert.AreEqual("Bob", result.Entry.Speler);
		Assert.AreEqual("Tiger II", result.Entry.Tank);
		Assert.AreEqual(8, result.Entry.Tier);
		Assert.AreEqual(3500, result.Entry.Damage);
	}

	/// <summary>
	/// The description of a replay card (see ReplayService.GetReplayCard); the tank is the title.
	/// </summary>
	private const string CardFormat =
		"<:nation_germany:12345> Germany \u00B7 Heavy Tank \u00B7 Tier VIII \u00B7 Tech tree\n" +
		"Hoera! Je replay staat op **plaats 2** in de Hall Of Fame. \uD83C\uDFC6\n" +
		"\uD83C\uDF89 Gefeliciteerd, je hebt nu de beste score voor **meeste damage** in het wekelijkse event!\n" +
		"\\[NLBE\\] Bob\\_1 `3500` damage \u00B7 [Bekijk de replay op WotInspector](" + Link + "?battle_type=0&map_id=2)";

	[TestMethod]
	[DataRow("\\[NLBE\\] Bob\\_1", DisplayName = "With a clan tag")]
	[DataRow("Bob\\_1", DisplayName = "Without a clan")]
	[DataRow("[[NLBE] Bob_1](https://www.blitzstars.com/player/eu/Bob_1)", DisplayName = "With a clan tag and a link")]
	[DataRow("[Bob_1](https://www.blitzstars.com/player/eu/Bob_1)", DisplayName = "With a link, without a clan")]
	public void Parse_ReadsTheEntry_OfAReplayCard(string player)
	{
		// Act.
		ParsedReplayResult? result = ReplayResultParser.Parse("Tiger II", CardFormat.Replace("\\[NLBE\\] Bob\\_1", player), tier => tier == "VIII" ? 8 : 0);

		// Assert.
		Assert.IsNotNull(result?.Entry);
		Assert.AreEqual(2, result.Position);
		Assert.AreEqual(Link, result.Entry.Link); // Without the query, which WotInspector does not need.
		Assert.AreEqual("Bob_1", result.Entry.Speler);
		Assert.AreEqual("Tiger II", result.Entry.Tank);
		Assert.AreEqual(8, result.Entry.Tier);
		Assert.AreEqual(3500, result.Entry.Damage);
	}

	[TestMethod]
	[DataRow("Tier VIII", "Tier ?", DisplayName = "No tier")]
	[DataRow("`3500` damage", "", DisplayName = "No damage")]
	public void Parse_ReturnsThePositionWithoutEntry_WhenAReplayCardIsIncomplete(string text, string replacement)
	{
		// Act.
		ParsedReplayResult? result = ReplayResultParser.Parse("Tiger II", CardFormat.Replace(text, replacement), tier => tier == "VIII" ? 8 : 0);

		// Assert.
		Assert.IsNotNull(result);
		Assert.AreEqual(2, result.Position);
		Assert.IsNull(result.Entry);
	}

	[TestMethod]
	[DataRow("Helaas... Deze replay staat al in de Hall Of Fame.")]
	[DataRow("")]
	public void Parse_ReturnsNull_WhenAReplayCardHasNoPosition(string resultLine)
	{
		// Act.
		ParsedReplayResult? result = ReplayResultParser.Parse("Tiger II", CardFormat.Replace("Hoera! Je replay staat op **plaats 2** in de Hall Of Fame. \uD83C\uDFC6", resultLine), _ => 8);

		// Assert.
		Assert.IsNull(result);
	}

	[TestMethod]
	[DataRow(null)]
	[DataRow("")]
	[DataRow("Link: [Tiger II](" + Link + ")\nPlayer: **Bob**\nDamage: **3500**")]
	[DataRow("Positie in HOF: **0**")]
	[DataRow("Positie in HOF: **-**")]
	public void Parse_ReturnsNull_WhenTheResultReportsNoPosition(string? description)
	{
		// Act.
		ParsedReplayResult? result = ReplayResultParser.Parse("Resultaat", description, _ => 0);

		// Assert.
		Assert.IsNull(result);
	}

	[TestMethod]
	[DataRow("Link: [M47 Chevalier, train](" + Link + ")", "Link: [M47 Chevalier, train]")]
	[DataRow("Speler: **MARABUNTA\\_J4F**", "Something: else")]
	[DataRow("Tank: **M47 Chevalier**", "Something: else")]
	[DataRow("Tier: :keycap_ten:", "Something: else")]
	[DataRow("Tier: :keycap_ten:", "Tier: :unknown:")]
	[DataRow("Damage: **4342**", "Damage: **many**")]
	public void Parse_ReturnsThePositionWithoutEntry_WhenALineIsMissingOrUnreadable(string line, string replacement)
	{
		// Arrange.
		string description = ReleasedFormat.Replace(line, replacement);

		// Act.
		ParsedReplayResult? result = ReplayResultParser.Parse("Resultaat", description, emoji => emoji == ":keycap_ten:" ? 10 : 0);

		// Assert.
		Assert.IsNotNull(result);
		Assert.AreEqual(1, result.Position);
		Assert.IsNull(result.Entry);
	}
}
