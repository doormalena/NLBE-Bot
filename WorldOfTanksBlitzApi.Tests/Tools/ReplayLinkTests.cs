namespace WorldOfTanksBlitzApi.Tests.Tools;

using Microsoft.VisualStudio.TestTools.UnitTesting;
using WorldOfTanksBlitzApi.Tools;

[TestClass]
public class ReplayLinkTests
{
	private const string Id = "0123456789abcdef0123456789abcdef";
	private const string OtherId = "fedcba9876543210fedcba9876543210";
	private const string Host = "https://replays.wotinspector.com";

	[TestMethod]
	[DataRow(Host + "/en/blitz/view/" + Id + "/?battle_type=1&game_mode=1&vehicle_type=2&map_id=43&vehicle_id=4481", DisplayName = "With the query")]
	[DataRow(Host + "/en/blitz/view/" + Id + "/", DisplayName = "Without the query")]
	[DataRow(Host + "/en/blitz/view/" + Id, DisplayName = "Without the last slash")]
	[DataRow(Host + "/en/view/" + Id, DisplayName = "The older form")]
	[DataRow(Host + "/nl/blitz/view/" + Id + "/", DisplayName = "Another language")]
	[DataRow(Host + "/zh-cn/blitz/view/" + Id + "/", DisplayName = "A language with a region")]
	[DataRow("HTTPS://Replays.WotInspector.com/en/view/0123456789ABCDEF0123456789ABCDEF", DisplayName = "Capitals")]
	[DataRow("Mijn beste battle: " + Host + "/en/view/" + Id + ". Mooi toch?", DisplayName = "In a sentence")]
	[DataRow("<" + Host + "/en/view/" + Id + ">", DisplayName = "Without a Discord preview")]
	[DataRow("[replay](" + Host + "/en/view/" + Id + ")", DisplayName = "In a markdown link")]
	[DataRow("**" + Host + "/en/view/" + Id + "**", DisplayName = "In bold")]
	[DataRow(Host + "/en/view/" + Id + "\n" + Host + "/en/view/" + OtherId, DisplayName = "The first of two")]
	[DataRow(Host + "/en/ " + Host + "/en/view/" + Id, DisplayName = "After another link")]
	public void FindReplayId_ReturnsTheId_OfALinkToAReplay(string text)
	{
		// Act & Assert.
		Assert.AreEqual(Id, ReplayLink.FindReplayId(text));
	}

	[TestMethod]
	[DataRow(null, DisplayName = "No text")]
	[DataRow("", DisplayName = "Empty text")]
	[DataRow("Mooie replay!", DisplayName = "No link")]
	[DataRow("http://replays.wotinspector.com/en/view/" + Id, DisplayName = "Not https")]
	[DataRow("https://wotinspector.com/en/view/" + Id, DisplayName = "Another host")]
	[DataRow("https://replays.wotinspector.com.example.com/en/view/" + Id, DisplayName = "A host that starts the same")]
	[DataRow("https://example-replays.wotinspector.com/en/view/" + Id, DisplayName = "A host that ends the same")]
	[DataRow("https://replays-wotinspector.com/en/view/" + Id, DisplayName = "A host that looks the same")]
	[DataRow("https://user@replays.wotinspector.com/en/view/" + Id, DisplayName = "With a user name")]
	[DataRow("https://replays.wotinspector.com@example.com/en/view/" + Id, DisplayName = "The host as a user name")]
	[DataRow("https://replays.wotinspector.com:8443/en/view/" + Id, DisplayName = "Another port")]
	[DataRow("https://example.com/?u=" + Host + "/en/view/" + Id, DisplayName = "In the query of another site")]
	[DataRow("https://example.com/" + Host + "/en/view/" + Id, DisplayName = "In the path of another site")]
	[DataRow(Host + "/en/blitz/", DisplayName = "Another page")]
	[DataRow(Host + "/en/download/" + Id, DisplayName = "The download")]
	[DataRow(Host + "/en/view/0123456789abcdef", DisplayName = "An ID that is too short")]
	[DataRow(Host + "/en/view/" + Id + "0", DisplayName = "An ID that is too long")]
	[DataRow(Host + "/en/view/../../0123456789abcdef0123456789", DisplayName = "A path as the ID")]
	public void FindReplayId_ReturnsNull_WhenThereIsNoLinkToAReplay(string? text)
	{
		// Act & Assert.
		Assert.IsNull(ReplayLink.FindReplayId(text));
	}
}
