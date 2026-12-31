namespace WorldOfTanksBlitzApi.Tests.Models;

using Microsoft.VisualStudio.TestTools.UnitTesting;
using NSubstitute;
using System.Text.Json;
using WorldOfTanksBlitzApi.Models;

[TestClass]
public class WotInspectorBattleTests
{
	private static WotInspectorBattle CreateModel(int battleType = -1, int roomType = -1, int battleResult = -1)
	{
		WotInspectorBattle model = Substitute.For<WotInspectorBattle>();
		model.BattleType = battleType;
		model.RoomType = roomType;
		model.BattleResult = battleResult;
		return model;
	}

	[TestMethod]
	[DataRow("https://replays.wotinspector.com/en/blitz/view/833246b4e310af8087f9bafd38f539f5/?battle_type=1&map_id=20", "https://replays.wotinspector.com/en/blitz/view/833246b4e310af8087f9bafd38f539f5/")]
	[DataRow("https://replays.wotinspector.com/en/view/833246b4e310af8087f9bafd38f539f5", "https://replays.wotinspector.com/en/view/833246b4e310af8087f9bafd38f539f5")]
	[DataRow("", "")]
	public void DetailsUrl_LeavesOutTheQuery_WhenReadFromWotInspector(string url, string expected)
	{
		// Act.
		WotInspectorBattle battle = JsonSerializer.Deserialize<WotInspectorBattle>(JsonSerializer.Serialize(new
		{
			details_url = url
		}))!;

		// Assert.
		Assert.AreEqual(expected, battle.DetailsUrl);
	}

	[TestMethod]
	[DataRow("""{"mastery_badge":0}""", MasteryBadge.None)]
	[DataRow("""{"mastery_badge":1}""", MasteryBadge.ThirdClass)]
	[DataRow("""{"mastery_badge":2}""", MasteryBadge.SecondClass)]
	[DataRow("""{"mastery_badge":3}""", MasteryBadge.FirstClass)]
	[DataRow("""{"mastery_badge":4}""", MasteryBadge.AceTanker)]
	[DataRow("""{"mastery_badge":null}""", null)]
	[DataRow("{}", null)]
	public void MasteryBadge_IsRead_AndIsNullWhenWotInspectorDoesNotSay(string json, MasteryBadge? expected)
	{
		// Act.
		WotInspectorBattle battle = JsonSerializer.Deserialize<WotInspectorBattle>(json)!;

		// Assert.
		Assert.AreEqual(expected, battle.MasteryBadge);
	}

	[TestMethod]
	[DataRow(0, "Encounter")]
	[DataRow(1, "Supremacy")]
	[DataRow(-1, "")]
	[DataRow(99, "")]
	public void BattleTypeAsString_ShouldReturnExpected(int input, string expected)
	{
		WotInspectorBattle model = CreateModel(battleType: input);
		Assert.AreEqual(expected, model.BattleTypeAsString);
	}

	[TestMethod]
	[DataRow(1, "Normal")]
	[DataRow(2, "Training")]
	[DataRow(4, "Tournament")]
	[DataRow(5, "Tournament")]
	[DataRow(7, "Rating")]
	[DataRow(8, "Mad Games")]
	[DataRow(22, "Realistic")]
	[DataRow(23, "Uprising")]
	[DataRow(24, "Gravity Force")]
	[DataRow(25, "Skirmish")]
	[DataRow(26, "Burning")]
	[DataRow(27, "Boss Fight")]
	[DataRow(0, "")]
	[DataRow(3, "")]
	[DataRow(6, "")]
	[DataRow(99, "")]
	public void RoomTypeAsString_ShouldReturnExpected(int input, string expected)
	{
		WotInspectorBattle model = CreateModel(roomType: input);
		Assert.AreEqual(expected, model.RoomTypeAsString);
	}

	[TestMethod]
	[DataRow(1, "Victory")]
	[DataRow(2, "Defeat")]
	[DataRow(0, "Draw")]
	[DataRow(3, "Draw")]
	[DataRow(99, "Draw")]
	public void BattleResultAsString_ShouldReturnExpected(int input, string expected)
	{
		WotInspectorBattle model = CreateModel(battleResult: input);
		Assert.AreEqual(expected, model.BattleResultAsString);
	}
}
