namespace NLBE_Bot.Tests.Models;

using DSharpPlus.Entities;
using Newtonsoft.Json;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Models;
using NSubstitute;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

[TestClass]
public class WeeklyEventTests
{
	[TestMethod]
	[DataRow("2025-06-23T12:00:00", "2025-06-23T12:00:00", DisplayName = "At the reset")]
	[DataRow("2025-06-23T11:59:59", "2025-06-16T12:00:00", DisplayName = "Monday just before the reset")]
	[DataRow("2025-06-25T08:00:00", "2025-06-23T12:00:00", DisplayName = "Wednesday")]
	[DataRow("2025-06-29T23:30:00", "2025-06-23T12:00:00", DisplayName = "Sunday night (Monday 01:30 Dutch time)")]
	[DataRow("2026-01-01T00:00:00", "2025-12-29T12:00:00", DisplayName = "Across the turn of the year")]
	public void LastWeeklyReset_ReturnsMonday12Utc_AtOrBeforeTheGivenTime(string utc, string expected)
	{
		// Arrange.
		DateTime time = DateTime.SpecifyKind(DateTime.Parse(utc, CultureInfo.InvariantCulture), DateTimeKind.Utc);

		// Act.
		DateTime reset = WeeklyEvent.LastWeeklyReset(time);

		// Assert.
		Assert.AreEqual(DateTime.Parse(expected, CultureInfo.InvariantCulture), reset);
		Assert.AreEqual(DateTimeKind.Utc, reset.Kind);
	}

	[TestMethod]
	public void Constructor_StartsAtTheLastWeeklyReset_WhenReadFromAMessage()
	{
		// Arrange.
		IDiscordEmbed embed = Substitute.For<IDiscordEmbed>();
		embed.Title.Returns("Leo");
		embed.Fields.Returns([]);
		IDiscordMessage message = Substitute.For<IDiscordMessage>();
		message.Embeds.Returns([embed]);
		message.CreationTimestamp.Returns(new DateTimeOffset(2025, 6, 24, 1, 30, 0, TimeSpan.FromHours(2))); // Tuesday 01:30 Dutch summer time.

		// Act.
		WeeklyEvent weeklyEvent = new(message);

		// Assert.
		Assert.AreEqual("Leo", weeklyEvent.Tank);
		Assert.AreEqual(new DateTime(2025, 6, 23, 12, 0, 0, DateTimeKind.Utc), weeklyEvent.StartDate);
	}

	[TestMethod]
	public void Constructor_ReadsAnEventWithoutScores_WhenDiscordSendsNoFields()
	{
		// Arrange.
		// Discord leaves the fields out of an embed that has none, and DSharpPlus then has no list at all.
		DiscordEmbed embed = JsonConvert.DeserializeObject<DiscordEmbed>("{\"title\":\"Tiger II\",\"description\":\"Germany\\nVan maandag\"}")!;
		Assert.IsNull(embed.Fields);

		// Act.
		WeeklyEvent weeklyEvent = new(MessageOf(new DiscordEmbedWrapper(embed)));

		// Assert.
		Assert.AreEqual("Tiger II", weeklyEvent.Tank);
		Assert.IsEmpty(weeklyEvent.TopDamage);
		Assert.HasCount(Enum.GetValues<WeeklyEventType>().Length, weeklyEvent.WeeklyEventItems);
	}

	[TestMethod]
	public void GenerateEmbed_ShowsTheEventPeriodInLocalTime()
	{
		// Arrange.
		DateTime start = new(2025, 6, 23, 12, 0, 0, DateTimeKind.Utc);
		WeeklyEvent weeklyEvent = new("Leo", [new WeeklyEventItem(WeeklyEventType.Most_damage)])
		{
			StartDate = start
		};

		// Act.
		IDiscordEmbed embed = weeklyEvent.GenerateEmbed();

		// Assert.
		CultureInfo dutch = CultureInfo.GetCultureInfo("nl-NL");
		Assert.StartsWith("Van " + start.ToLocalTime().ToString("dddd d MMMM HH:mm", dutch) + " tot " + start.AddDays(7).ToLocalTime().ToString("dddd d MMMM HH:mm", dutch) + ".", embed.Description);
		Assert.Contains("maandag 23 juni", embed.Description);
		Assert.IsEmpty(embed.Fields);
		Assert.Contains("Nog geen replays ingestuurd. Wees de eerste!", embed.Description);
		Assert.Contains("De speler met de meeste damage in \u00E9\u00E9n battle wint", embed.Description);
	}

	[TestMethod]
	public void GenerateEmbed_ShowsTheTankCard_WhenTheEventHasOne()
	{
		// Arrange.
		TankCard card = new("WZ-120", "https://tank.example/page", "https://tank.example/image.webp", "China \u00B7 Medium Tank \u00B7 Tier IX \u00B7 Tech tree");
		WeeklyEvent weeklyEvent = new("WZ-120", AllItems(), card);

		// Act.
		IDiscordEmbed embed = weeklyEvent.GenerateEmbed();

		// Assert.
		Assert.AreEqual("WZ-120", embed.Title);
		Assert.AreEqual("https://tank.example/page", embed.Inner.Url.ToString());
		Assert.AreEqual("https://tank.example/image.webp", embed.Thumbnail.Url.ToString());
		Assert.StartsWith("China \u00B7 Medium Tank \u00B7 Tier IX \u00B7 Tech tree\nVan ", embed.Description);
	}

	[TestMethod]
	public void GenerateEmbed_ShowsTopTenInTwoFieldsAndTheRecords_WhenThereAreScores()
	{
		// Arrange.
		WeeklyEvent weeklyEvent = new("WZ-120", AllItems());

		for (int i = 1; i <= 7; i++)
		{
			weeklyEvent.UpdateTopDamage(1000 + i, "Player" + i, "https://replay/" + i);
		}

		weeklyEvent.WeeklyEventItems[(int) WeeklyEventType.Most_exp] = new WeeklyEventItem(1520, "Player2", "https://replay/2", WeeklyEventType.Most_exp);
		weeklyEvent.WeeklyEventItems[(int) WeeklyEventType.Most_hits] = new WeeklyEventItem(14, "Player4", "https://replay/4", WeeklyEventType.Most_hits);

		// Act.
		IDiscordEmbed embed = weeklyEvent.GenerateEmbed();

		// Assert.
		Assert.HasCount(3, embed.Fields);
		Assert.AreEqual("\uD83C\uDFC6 Top 10 meeste damage", embed.Fields[0].Name);
		Assert.AreEqual("1. [Player7](https://replay/7) `1007` damage\n2. [Player6](https://replay/6) `1006` damage\n3. [Player5](https://replay/5) `1005` damage\n4. [Player4](https://replay/4) `1004` damage\n5. [Player3](https://replay/3) `1003` damage", embed.Fields[0].Value);
		Assert.AreEqual("\uD83C\uDFC6 Top 10 (vervolg)", embed.Fields[1].Name);
		Assert.AreEqual("6. [Player2](https://replay/2) `1002` damage\n7. [Player1](https://replay/1) `1001` damage", embed.Fields[1].Value);
		Assert.AreEqual("\uD83C\uDF96\uFE0F Records (voor de eer)", embed.Fields[2].Name);
		Assert.AreEqual("XP: [Player2](https://replay/2) `1520` \u00B7 Penetraties: [Player4](https://replay/4) `14`", embed.Fields[2].Value);
		Assert.DoesNotContain("Nog geen replays", embed.Description);
	}

	[TestMethod]
	public void Constructor_ReadsTheTopTenRecordsAndCardBack_WhenReadFromAMessageWeGenerated()
	{
		// Arrange.
		TankCard card = new("WZ-120", "https://tank.example/page", "https://tank.example/image.webp", "China \u00B7 Medium Tank \u00B7 Tier IX \u00B7 Tech tree");
		WeeklyEvent original = new("WZ-120", AllItems(), card);

		for (int i = 1; i <= 8; i++)
		{
			original.UpdateTopDamage(1000 + i, "Player" + i, "https://replay/" + i);
		}

		original.WeeklyEventItems[(int) WeeklyEventType.Most_credits] = new WeeklyEventItem(98000, "Player3", "https://replay/3", WeeklyEventType.Most_credits);

		// Act.
		WeeklyEvent read = new(MessageOf(original.GenerateEmbed()));

		// Assert.
		Assert.AreEqual("WZ-120", read.Tank);
		Assert.HasCount(8, read.TopDamage);
		Assert.AreEqual("Player8", read.TopDamage[0].Player);
		Assert.AreEqual("Player1", read.TopDamage[7].Player);
		Assert.AreEqual(1008, read.WeeklyEventItems[(int) WeeklyEventType.Most_damage].Value);
		Assert.AreEqual("Player8", read.WeeklyEventItems[(int) WeeklyEventType.Most_damage].Player);
		Assert.AreEqual(98000, read.WeeklyEventItems[(int) WeeklyEventType.Most_credits].Value);
		Assert.AreEqual(0, read.WeeklyEventItems[(int) WeeklyEventType.Most_exp].Value);
		Assert.AreEqual("https://tank.example/page", read.Card!.Url);
		Assert.AreEqual("https://tank.example/image.webp", read.Card.ImageUrl);
		Assert.AreEqual(card.Details, read.Card.Details);
	}

	[TestMethod]
	public void Constructor_ReadsTheEvent_WhenPostedInTheFormatBeforeTheTop10()
	{
		// Arrange.
		DiscordEmbedBuilder builder = new()
		{
			Title = "Leo",
			Description = "Van maandag 8 december 14:00 tot maandag 15 december 14:00.\nSpeel met deze tank, stuur je replays in en pak de topscores! De winnaar mag de tank van volgende week kiezen. \uD83C\uDFC6"
		};
		builder.AddField("Meeste damage:", "[Player1](https://replay/1) `2345` damage");
		builder.AddField("Meeste XP:", "Nog geen topscore. Pak jij hem? \uD83D\uDCAA");
		builder.AddField("Meeste credits:", "[Player2](https://replay/2) `9000` credits");

		// Act.
		WeeklyEvent read = new(MessageOf(new DiscordEmbedWrapper(builder.Build())));

		// Assert.
		Assert.HasCount(Enum.GetValues<WeeklyEventType>().Length, read.WeeklyEventItems);
		Assert.HasCount(1, read.TopDamage);
		Assert.AreEqual("Player1", read.TopDamage[0].Player);
		Assert.AreEqual(2345, read.TopDamage[0].Value);
		Assert.AreEqual("Player2", read.WeeklyEventItems[(int) WeeklyEventType.Most_credits].Player);
		Assert.AreEqual(string.Empty, read.WeeklyEventItems[(int) WeeklyEventType.Most_exp].Player);
		Assert.AreEqual(string.Empty, read.Card!.Details);

		// The first edit turns it into the current format.
		IDiscordEmbed embed = read.GenerateEmbed();
		Assert.AreEqual("\uD83C\uDFC6 Top 10 meeste damage", embed.Fields[0].Name);
		Assert.AreEqual("1. [Player1](https://replay/1) `2345` damage", embed.Fields[0].Value);
	}

	[TestMethod]
	public void UpdateTopDamage_PutsPlayersInOrderAndKeepsTheBestPerPlayer_WhenScoresComeIn()
	{
		// Arrange.
		WeeklyEvent weeklyEvent = new("Leo", AllItems());

		// Act and assert.
		Assert.AreEqual(1, weeklyEvent.UpdateTopDamage(2000, "Player1", "https://replay/1"));
		Assert.AreEqual(2, weeklyEvent.UpdateTopDamage(1500, "Player2", "https://replay/2"));
		Assert.AreEqual(1, weeklyEvent.UpdateTopDamage(2500, "Player2", "https://replay/3"));
		Assert.IsNull(weeklyEvent.UpdateTopDamage(1000, "player2", "https://replay/4"), "A lower score of the same player does not count, whatever the case.");
		Assert.IsNull(weeklyEvent.UpdateTopDamage(2500, "Player2", "https://replay/5"), "The same score does not count.");
		Assert.AreEqual(3, weeklyEvent.UpdateTopDamage(2000, "Player3", "https://replay/6"), "A tie goes behind the first player with the score.");
		Assert.IsNull(weeklyEvent.UpdateTopDamage(0, "Player4", "https://replay/7"));
		CollectionAssert.AreEqual(ExpectedOrder, weeklyEvent.TopDamage.ConvertAll(item => item.Player));
		Assert.AreEqual("Player2", weeklyEvent.WeeklyEventItems[(int) WeeklyEventType.Most_damage].Player);
		Assert.AreEqual(2500, weeklyEvent.WeeklyEventItems[(int) WeeklyEventType.Most_damage].Value);
		Assert.AreEqual("https://replay/3", weeklyEvent.WeeklyEventItems[(int) WeeklyEventType.Most_damage].Url);
	}

	[TestMethod]
	public void UpdateTopDamage_DropsTheLastPlayer_WhenTheTopTenIsFullAndAScoreIsHigher()
	{
		// Arrange.
		WeeklyEvent weeklyEvent = new("Leo", AllItems());

		for (int i = 1; i <= WeeklyEvent.TopSize; i++)
		{
			weeklyEvent.UpdateTopDamage(1000 + i, "Player" + i, "https://replay/" + i);
		}

		// Act and assert.
		Assert.IsNull(weeklyEvent.UpdateTopDamage(1001, "Player11", "https://replay/11"), "Not higher than the number 10.");
		Assert.AreEqual(6, weeklyEvent.UpdateTopDamage(1006, "Player12", "https://replay/12"));
		Assert.HasCount(WeeklyEvent.TopSize, weeklyEvent.TopDamage);
		Assert.IsFalse(weeklyEvent.TopDamage.Exists(item => item.Player == "Player1"));
		Assert.AreEqual("Player2", weeklyEvent.TopDamage[^1].Player);
	}

	[TestMethod]
	public void GenerateEmbed_FitsInTheFields_WhenEveryPlaceAndRecordIsTakenWithRealLinks()
	{
		// Arrange: links as WotInspector returns them and the longest player name and clan tag the game allows.
		WeeklyEvent original = new("AMX 50 B", AllItems());

		for (int i = 0; i < WeeklyEvent.TopSize; i++)
		{
			original.UpdateTopDamage(99990 + i, LongPlayer(i), RealLink(i), "NLBE2");
		}

		SetAllRecords(original, RealLink);

		// Act.
		IDiscordEmbed embed = original.GenerateEmbed();
		WeeklyEvent read = new(MessageOf(embed));

		// Assert: nothing is lost when the message is read back.
		Assert.IsTrue(embed.Fields.All(field => field.Value.Length <= 1024));
		Assert.HasCount(WeeklyEvent.TopSize, read.TopDamage);
		Assert.IsTrue(read.TopDamage.All(item => item.ClanTag == "NLBE2" && item.Player.Length == 24));

		foreach (WeeklyEventType type in RecordTypes)
		{
			Assert.AreEqual(100000 + (int) type, read.WeeklyEventItems[(int) type].Value, type.ToString());
			Assert.AreEqual(LongPlayer((int) type), read.WeeklyEventItems[(int) type].Player, type.ToString());
			Assert.AreEqual("NLBE2", read.WeeklyEventItems[(int) type].ClanTag, type.ToString());
		}
	}

	[TestMethod]
	public void GenerateEmbed_ShowsTheRecordsUnderOneHeading_WhenEveryCategoryHasOne()
	{
		// Arrange.
		WeeklyEvent weeklyEvent = new("WZ-120", AllItems());
		SetAllRecords(weeklyEvent, RealLink);

		// Act.
		IDiscordEmbed embed = weeklyEvent.GenerateEmbed();

		// Assert.
		Assert.HasCount(1, embed.Fields);
		Assert.AreEqual("\uD83C\uDF96\uFE0F Records (voor de eer)", embed.Fields[0].Name);
		Assert.HasCount(6, embed.Fields[0].Value.Split(" \u00B7 "));
	}

	[TestMethod]
	public void GenerateEmbed_ContinuesTheRecordsWithoutAHeading_WhenTheyDoNotFitInOneField()
	{
		// Arrange: links that are long without a query.
		WeeklyEvent original = new("WZ-120", AllItems());
		SetAllRecords(original, number => "https://replays.wotinspector.com/" + new string('a', 200) + number);

		// Act.
		IDiscordEmbed embed = original.GenerateEmbed();
		WeeklyEvent read = new(MessageOf(embed));

		// Assert.
		Assert.HasCount(2, embed.Fields);
		Assert.AreEqual("\u200B", embed.Fields[1].Name);
		Assert.IsTrue(RecordTypes.All(type => read.WeeklyEventItems[(int) type].Value == 100000 + (int) type));
	}

	[TestMethod]
	public void Constructor_ReadsAllRecords_WhenPostedUnderTwoHeadings()
	{
		// Arrange.
		DiscordEmbedBuilder builder = new()
		{
			Title = "Leo",
			Description = "Van maandag 21 december 13:00 tot maandag 28 december 13:00."
		};
		builder.AddField("\uD83C\uDF96\uFE0F Records (voor de eer)", "XP: [Player1](https://replay/1) `1344`");
		builder.AddField("\uD83C\uDF96\uFE0F Records (vervolg)", "Assist: [Player2](https://replay/2) `386`");

		// Act.
		WeeklyEvent read = new(MessageOf(new DiscordEmbedWrapper(builder.Build())));

		// Assert.
		Assert.AreEqual(1344, read.WeeklyEventItems[(int) WeeklyEventType.Most_exp].Value);
		Assert.AreEqual(386, read.WeeklyEventItems[(int) WeeklyEventType.Most_assist_damage].Value);
	}

	[TestMethod]
	public void Constructor_ShortensTheReplayLinks_WhenPostedInTheFormatBeforeTheTop10()
	{
		// Arrange: a running event of the version before the top 10, with a score in every category.
		DiscordEmbedBuilder builder = new()
		{
			Title = "AMX 50 B",
			Description = "Van maandag 21 december 13:00 tot maandag 28 december 13:00."
		};

		foreach (WeeklyEventType type in Enum.GetValues<WeeklyEventType>())
		{
			builder.AddField(WeeklyEventItem.GetName(type) + ":", "[" + LongPlayer(1) + "](" + RealLink(1) + ") `4242` punten");
		}

		// Act.
		WeeklyEvent read = new(MessageOf(new DiscordEmbedWrapper(builder.Build())));
		WeeklyEvent edited = new(MessageOf(read.GenerateEmbed()));

		// Assert.
		foreach (WeeklyEventItem item in edited.WeeklyEventItems)
		{
			Assert.AreEqual(4242, item.Value, item.WeeklyEventType.ToString());
			Assert.AreEqual("https://replays.wotinspector.com/en/blitz/view/00000000000000000000000000000001/", item.Url);
		}
	}

	[TestMethod]
	public void UpdateTopDamage_KeepsOnePlacePerPlayer_WhenThePlayerChangesClan()
	{
		// Arrange.
		WeeklyEvent original = new("Leo", AllItems());
		original.UpdateTopDamage(2000, "Player1", "https://replay/1", "NLBE");
		original.UpdateTopDamage(1500, "Player2", "https://replay/2");
		WeeklyEvent read = new(MessageOf(original.GenerateEmbed()));

		// Act.
		int? lower = read.UpdateTopDamage(1900, "Player1", "https://replay/3", "NLBE2");
		int? higher = read.UpdateTopDamage(2500, "Player1", "https://replay/4", "NLBE2");

		// Assert.
		Assert.IsNull(lower);
		Assert.AreEqual(1, higher);
		Assert.HasCount(2, read.TopDamage);
		Assert.AreEqual("NLBE2", read.TopDamage[0].ClanTag);
		WeeklyEventItem winner = read.WeeklyEventItems[(int) WeeklyEventType.Most_damage];
		Assert.AreEqual("Player1", winner.Player);
		Assert.AreEqual("NLBE2", winner.ClanTag);
	}

	[TestMethod]
	public void UpdateTopDamage_ReplacesTheScoreWithoutATag_WhenTheEventStartedBeforeTheTagsWereShown()
	{
		// Arrange: a message of the version before the clan tags.
		DiscordEmbedBuilder builder = new()
		{
			Title = "Leo",
			Description = "Van maandag 21 december 13:00 tot maandag 28 december 13:00."
		};
		builder.AddField("\uD83C\uDFC6 Top 10 meeste damage", "1. [Player1](https://replay/1) `2000` damage\n2. [Player2](https://replay/2) `1500` damage");
		builder.AddField("\uD83C\uDF96\uFE0F Records (voor de eer)", "XP: [Player2](https://replay/2) `900`");
		WeeklyEvent read = new(MessageOf(new DiscordEmbedWrapper(builder.Build())));

		// Act.
		int? place = read.UpdateTopDamage(2500, "Player2", "https://replay/3", "NLBE");
		IDiscordEmbed embed = read.GenerateEmbed();

		// Assert.
		Assert.AreEqual(1, place);
		Assert.AreEqual("1. [[NLBE] Player2](https://replay/3) `2500` damage\n2. [Player1](https://replay/1) `2000` damage", embed.Fields[0].Value);
		Assert.AreEqual("XP: [Player2](https://replay/2) `900`", embed.Fields[1].Value);
	}

	private static readonly string[] ExpectedOrder = ["Player2", "Player1", "Player3"];

	private static IEnumerable<WeeklyEventType> RecordTypes => Enum.GetValues<WeeklyEventType>().Where(WeeklyEventItem.IsRecordType);

	private static void SetAllRecords(WeeklyEvent weeklyEvent, Func<int, string> link)
	{
		foreach (WeeklyEventType type in RecordTypes)
		{
			weeklyEvent.WeeklyEventItems[(int) type] = new WeeklyEventItem(100000 + (int) type, LongPlayer((int) type), link((int) type), type, "NLBE2");
		}
	}

	private static string LongPlayer(int number)
	{
		return "Player".PadRight(23, 'x') + number;
	}

	private static string RealLink(int number)
	{
		return "https://replays.wotinspector.com/en/blitz/view/" + number.ToString("D32") + "/?battle_type=1&game_mode=1&vehicle_type=2&map_id=20&vehicle_id=6209";
	}

	private static List<WeeklyEventItem> AllItems()
	{
		return [.. Enum.GetValues<WeeklyEventType>().Select(type => new WeeklyEventItem(type))];
	}

	private static IDiscordMessage MessageOf(IDiscordEmbed embed)
	{
		IDiscordMessage message = Substitute.For<IDiscordMessage>();
		message.Embeds.Returns([embed]);
		message.CreationTimestamp.Returns(new DateTimeOffset(2025, 6, 24, 1, 30, 0, TimeSpan.FromHours(2)));
		return message;
	}
}
