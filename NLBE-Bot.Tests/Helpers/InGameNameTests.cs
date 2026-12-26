namespace NLBE_Bot.Tests.Helpers;

using NLBE_Bot.Helpers;
using NLBE_Bot.Interfaces;
using NSubstitute;

[TestClass]
public class InGameNameTests
{
	[TestMethod]
	[DataRow("[TAG] Player_One", "Player_One", DisplayName = "Clan tag")]
	[DataRow("[TAG]Player_One", "Player_One", DisplayName = "Clan tag without a space")]
	[DataRow("[] Player_One", "Player_One", DisplayName = "Empty clan tag")]
	[DataRow("Player_One", "Player_One", DisplayName = "No clan tag")]
	[DataRow("[TAG] ", "[TAG] ", DisplayName = "No player name: the display name")]
	public void Of_ReturnsThePlayerName_OrElseTheDisplayName(string displayName, string expected)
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
		IDiscordMember member = CreateMember("[TAG] Player_One");

		// Act.
		string result = InGameName.Format(member);
		string resultWithId = InGameName.Format(member, 42);

		// Assert.
		Assert.AreEqual(@"Player\_One", result);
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

	private static IDiscordMember CreateMember(string displayName)
	{
		IDiscordMember member = Substitute.For<IDiscordMember>();
		member.DisplayName.Returns(displayName);
		member.Username.Returns("discord_user");
		return member;
	}
}
