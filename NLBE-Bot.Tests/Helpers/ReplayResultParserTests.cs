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
	/// The format before the tank card (the tier on its own line).
	/// </summary>
	private const string CurrentFormat =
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
		ParsedReplayResult? result = ReplayResultParser.Parse(ReleasedFormat, emoji => emoji == ":keycap_ten:" ? 10 : 0);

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
	public void Parse_ReadsTheEntry_InTheCurrentFormat()
	{
		// Act.
		ParsedReplayResult? result = ReplayResultParser.Parse(CurrentFormat, _ => 0);

		// Assert.
		Assert.IsNotNull(result);
		Assert.AreEqual(2, result.Position);
		Assert.IsNotNull(result.Entry);
		Assert.AreEqual("Bob", result.Entry.Speler);
		Assert.AreEqual("Tiger II", result.Entry.Tank);
		Assert.AreEqual(8, result.Entry.Tier);
		Assert.AreEqual(3500, result.Entry.Damage);
	}

	[TestMethod]
	[DataRow("Vehicle: **[Tiger II](https://blitzkit.app/tanks/tiger-ii)**\n<:nation_germany:12345> Germany \u00B7 Heavy Tank \u00B7 Tier VIII \u00B7 Tech tree", DisplayName = "Link and details")]
	[DataRow("Vehicle: **Tiger II**\n\uD83C\uDDE9\uD83C\uDDEA Germany \u00B7 Tier VIII \u00B7 Premium", DisplayName = "No link")]
	[DataRow("Vehicle: **Tiger II**\nTier VIII", DisplayName = "Only the tier")]
	public void Parse_ReadsTheEntry_WhenTheTankIsShownAsATankCard(string tankLines)
	{
		// Arrange.
		string description = CurrentFormat.Replace("Vehicle: **Tiger II**\r\nTier: 8", tankLines);

		// Act.
		ParsedReplayResult? result = ReplayResultParser.Parse(description, tier => tier == "VIII" ? 8 : 0);

		// Assert.
		Assert.IsNotNull(result?.Entry);
		Assert.AreEqual("Tiger II", result.Entry.Tank);
		Assert.AreEqual(8, result.Entry.Tier);
		Assert.AreEqual(3500, result.Entry.Damage);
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
		ParsedReplayResult? result = ReplayResultParser.Parse(description, _ => 0);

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
		ParsedReplayResult? result = ReplayResultParser.Parse(description, emoji => emoji == ":keycap_ten:" ? 10 : 0);

		// Assert.
		Assert.IsNotNull(result);
		Assert.AreEqual(1, result.Position);
		Assert.IsNull(result.Entry);
	}
}
