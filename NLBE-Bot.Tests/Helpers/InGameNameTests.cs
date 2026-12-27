namespace NLBE_Bot.Tests.Helpers;

using NLBE_Bot.Helpers;
using NLBE_Bot.Interfaces;
using NSubstitute;

[TestClass]
public class InGameNameTests
{
	[TestMethod]
	[DataRow("[NLBE] Player_One", "[NLBE] Player_One", DisplayName = "NLBE")]
	[DataRow("[NLBE2] Player_One", "[NLBE2] Player_One", DisplayName = "NLBE2")]
	[DataRow("[TAG]Player_One", "[TAG] Player_One", DisplayName = "Clan tag without a space")]
	[DataRow("[] Player_One", "Player_One", DisplayName = "Empty clan tag: no brackets")]
	[DataRow("[ ] Player_One", "Player_One", DisplayName = "Blank clan tag: no brackets")]
	[DataRow("Player_One", "Player_One", DisplayName = "No clan tag")]
	[DataRow("[TAG] ", "[TAG] ", DisplayName = "No player name: the display name")]
	public void Of_ReturnsTheClanTagAndPlayerName_OrElseTheDisplayName(string displayName, string expected)
	{
		// Arrange.
		IDiscordMember member = CreateMember(displayName);

		// Act.
		string result = InGameName.Of(member);

		// Assert.
		Assert.AreEqual(expected, result);
	}

	[TestMethod]
	[DataRow("Player_One", @"Player\_One", DisplayName = "Underscore")]
	[DataRow("PlayerˍOne", @"Player\_One", DisplayName = "Replaced underscore")]
	[DataRow("**Bold**", @"\*\*Bold\*\*", DisplayName = "Markdown")]
	[DataRow("@everyone", "@\u200Beveryone", DisplayName = "Mention")]
	public void Format_MakesThePlayerNameSafeToShow(string playerName, string expected)
	{
		// Act.
		string result = InGameName.Format(playerName);

		// Assert.
		Assert.AreEqual(expected, result);
	}

	[TestMethod]
	public void Format_ShowsTheInGameName_WhenGivenAMember()
	{
		// Arrange.
		IDiscordMember member = CreateMember("[NLBE] Player_One");

		// Act.
		string result = InGameName.Format(member);
		string resultWithId = InGameName.Format(member, 42);

		// Assert.
		Assert.AreEqual(@"\[NLBE\] Player\_One", result);
		Assert.AreEqual(result, resultWithId);
	}

	[TestMethod]
	public void Format_ShowsTheUserId_WhenTheMemberLeftTheServer()
	{
		// Act.
		string result = InGameName.Format(null, 42);

		// Assert.
		Assert.AreEqual(@"Onbekend lid \(42\)", result);
	}

	[TestMethod]
	[DataRow("NLBE2", @"\[NLBE2\] Player\_One", DisplayName = "Clan tag")]
	[DataRow("", @"Player\_One", DisplayName = "No clan")]
	[DataRow(null, @"Player\_One", DisplayName = "Unknown clan")]
	[DataRow("@everyone", "\\[@\u200Beveryone\\] Player\\_One", DisplayName = "Mention")]
	public void Format_PutsTheClanTagInFrontOfThePlayerName_WhenThereIsOne(string? clanTag, string expected)
	{
		// Act.
		string result = InGameName.Format(clanTag, "Player_One");

		// Assert.
		Assert.AreEqual(expected, result);
	}

	[TestMethod]
	[DataRow("[NLBE] Player_One", "Player_One", "NLBE", DisplayName = "NLBE")]
	[DataRow("[NLBE2]Player_One", "Player_One", "NLBE2", DisplayName = "NLBE2 without a space")]
	[DataRow("[] Player_One", "Player_One", "", DisplayName = "Empty clan tag")]
	[DataRow("Player_One", "Player_One", "", DisplayName = "No clan tag")]
	public void PlayerNameOfAndClanTagOf_SplitTheDisplayName(string displayName, string expectedPlayer, string expectedTag)
	{
		// Act.
		string playerName = InGameName.PlayerNameOf(displayName);
		string clanTag = InGameName.ClanTagOf(displayName);

		// Assert.
		Assert.AreEqual(expectedPlayer, playerName);
		Assert.AreEqual(expectedTag, clanTag);
	}

	private static IDiscordMember CreateMember(string displayName)
	{
		IDiscordMember member = Substitute.For<IDiscordMember>();
		member.DisplayName.Returns(displayName);
		member.Username.Returns("discord_user");
		return member;
	}
}
