namespace NLBE_Bot.Tests.Services;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NLBE_Bot.Configuration;
using NLBE_Bot.Helpers;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Models;
using NLBE_Bot.Services;
using NSubstitute;
using NSubstitute.ReceivedExtensions;
using System.Globalization;
using WorldOfTanksBlitzApi.Interfaces;
using WorldOfTanksBlitzApi.Models;

[TestClass]
public class ReplayServiceTests
{
	private const string TankDetails = "<:nation_china:123456789012345678> China \u00B7 Medium Tank \u00B7 Tier IX \u00B7 Tech tree";

	private ILogger<ReplayService>? _loggerMock;
	private IWeeklyEventService? _weeklyEventServiceMock;
	private IAchievementsRepository? _achievementsRepositoryMock;
	private IVehiclesRepository? _vehiclesRepositoryMock;
	private IClansRepository? _clansRepositoryMock;
	private IMapService? _mapServiceMock;
	private IAttachmentService? _discordAttachmentServiceMock;
	private ITankCardService? _tankCardServiceMock;
	private BotOptions _botOptions = null!;
	private WotInspectorBattle? _battle;
	private IDiscordGuild? _guildMock;

	private ReplayService? _replayService;

	[TestInitialize]
	public void Setup()
	{
		_loggerMock = Substitute.For<ILogger<ReplayService>>();
		_weeklyEventServiceMock = Substitute.For<IWeeklyEventService>();
		_achievementsRepositoryMock = Substitute.For<IAchievementsRepository>();
		_vehiclesRepositoryMock = Substitute.For<IVehiclesRepository>();
		_clansRepositoryMock = Substitute.For<IClansRepository>();
		_mapServiceMock = Substitute.For<IMapService>();
		_discordAttachmentServiceMock = Substitute.For<IAttachmentService>();
		_tankCardServiceMock = Substitute.For<ITankCardService>();
		_tankCardServiceMock.GetCardAsync(Arg.Any<WotbVehicle>()).Returns(callInfo => TankCard.Unknown(callInfo.Arg<WotbVehicle>().Name) with { Details = "Tier VII" });
		_botOptions = new BotOptions();
		_guildMock = Substitute.For<IDiscordGuild>();

		_replayService = new ReplayService(
			_loggerMock,
			_weeklyEventServiceMock,
			_achievementsRepositoryMock,
			_vehiclesRepositoryMock,
			_clansRepositoryMock,
			_mapServiceMock,
			_discordAttachmentServiceMock,
			_tankCardServiceMock,
			Options.Create(_botOptions)
		);
		int vehicleId = 12345;
		_battle = new()
		{
			PlayerName = "Bob_1",
			DamageMade = 1500,
			ExpBase = 1450,
			BattleType = 1,
			RoomType = 1,
			BattleResult = 1,
			DetailsUrl = "http://example.com/replay.wotbreplay",
			Protagonist = 12345,
			BattleStartTime = new DateTime(2025, 9, 17, 12, 0, 0, DateTimeKind.Utc),
			VehicleDescr = vehicleId,
			PlayersData =
			[
				new WotInspectorPlayerData
				{
					DbId = 12345,
					Team = 1,
					VehicleDescr = vehicleId,
					DamageMade = 1500
				}
			]
		};
		_vehiclesRepositoryMock!.GetByIdAsync(vehicleId).Returns(new WotbVehicle { TankId = vehicleId, Name = "TankName", Tier = 7 });
		_clansRepositoryMock!.GetAccountClanInfoAsync(_battle.Protagonist).Returns(new WotbAccountClanInfo { Clan = new WotbClanInfo { Tag = "CLAN" } });
		_mapServiceMock!.GetAllMaps().Returns(new Dictionary<string, MapInfo> { { _battle.MapId.ToString(), new MapInfo { Name = "MapName" } } });
	}

	[TestMethod]
	[DataRow("2025-09-17T12:00:05Z", "17-09-2025 14:00", DisplayName = "Same day")]
	[DataRow("2025-12-31T22:30:00Z", "01-01-2026 00:30", DisplayName = "Next day in local time")]
	public void FormatStartTime_ConvertsToTheTimeZone_WhenTheStartTimeIsInUtc(string startTimeUtc, string expected)
	{
		// Arrange. A fixed time zone (UTC+2), whatever the time zone of this computer is.
		DateTime startTime = DateTimeOffset.Parse(startTimeUtc, CultureInfo.InvariantCulture).UtcDateTime;
		TimeZoneInfo timeZone = new FixedTimeProvider(DateTimeOffset.UnixEpoch).LocalTimeZone;

		// Act.
		string result = ReplayService.FormatStartTime(startTime, timeZone);

		// Assert.
		Assert.AreEqual(expected, result);
	}

	[TestMethod]
	public async Task GetReplayCard_ShowsTheTankCardAndEverythingOfTheBattle()
	{
		// Arrange.
		SetupCard("https://tank.example/wz-120");
		SetupMap(new MapInfo { Name = "Himmelsdorf", Image = "himmelsdorf.png", ImageUrl = "https://map.example/himmelsdorf.png" });
		_botOptions.MapImages.Emojis["himmelsdorf"] = 42;
		WotInspectorPlayerData player = _battle!.PlayersData[0];
		player.DamageBlocked = 400;
		player.EnemiesDestroyed = 4;
		player.ShotsPen = 11;
		SetupAchievements(2);

		// Act.
		EmbedOptions card = await _replayService!.GetReplayCard(_guildMock!, _battle, HofResultText.Added(1));

		// Assert.
		Assert.AreEqual("WZ-120", card.Title);
		Assert.AreEqual("https://tank.example/wz-120", card.Url);
		Assert.AreEqual("https://tank.example/1841.webp", card.Thumbnail);
		Assert.AreEqual(TankDetails + "\n" + HofResultText.Added(1) + "\n[\\[CLAN\\] Bob\\_1](http://example.com/replay.wotbreplay) `1500` damage", card.Description);
		Assert.HasCount(3, card.Fields);
		Assert.IsFalse(card.Fields.Exists(field => field.Inline));
		Assert.EndsWith(" Scores", card.Fields[0].Name);
		Assert.AreEqual("XP: `1450` \u00B7 Assist: `0` \u00B7 Geblokkeerd: `400` \u00B7 Vernietigd: `4` \u00B7 Penetraties: `11`", card.Fields[0].Value);
		Assert.EndsWith(" Battle", card.Fields[1].Name);
		Assert.AreEqual("Map: <:himmelsdorf:42> [Himmelsdorf](https://map.example/himmelsdorf.png) \u00B7 Type: Supremacy \u00B7 Mode: Normal \u00B7 Resultaat: Victory \u00B7 Gestart: " +
						ReplayService.FormatStartTime(_battle.BattleStartTime, TimeZoneInfo.Local), card.Fields[1].Value);
		Assert.EndsWith(" Achievements", card.Fields[2].Name);
		Assert.AreEqual("Achievement with a long name 1 \u00B7 Achievement with a long name 2", card.Fields[2].Value);
	}

	[TestMethod]
	[DataRow("https://map.example/mines.png", "Map: [Mines](https://map.example/mines.png)", DisplayName = "No emoji")]
	[DataRow(null, "Map: Mines", DisplayName = "No picture")]
	public async Task GetReplayCard_ShowsTheMapName_WhenItHasNoEmoji(string? imageUrl, string expected)
	{
		// Arrange.
		SetupMap(new MapInfo { Name = "Mines", Image = imageUrl == null ? string.Empty : "mines.png", ImageUrl = imageUrl });

		// Act.
		EmbedOptions card = await _replayService!.GetReplayCard(_guildMock!, _battle!);

		// Assert.
		Assert.StartsWith(expected + " \u00B7 Type: ", GetField(card, "Battle"));
	}

	[TestMethod]
	public async Task GetReplayCard_LeavesOutTheMap_WhenItIsUnknown()
	{
		// Arrange.
		_mapServiceMock!.GetAllMaps().Returns([]);

		// Act.
		EmbedOptions card = await _replayService!.GetReplayCard(_guildMock!, _battle!);

		// Assert.
		Assert.StartsWith("Type: Supremacy", GetField(card, "Battle"));
	}

	[TestMethod]
	public async Task GetReplayCard_ShowsTheWeeklyEventLineAboveThePlayer_WhenTheReplayCounts()
	{
		// Arrange.
		_weeklyEventServiceMock!.GetStringForWeeklyEvent(_guildMock!, _battle!).Returns("Weekly Event Info" + Environment.NewLine);

		// Act.
		EmbedOptions card = await _replayService!.GetReplayCard(_guildMock!, _battle!);

		// Assert.
		await _weeklyEventServiceMock.Received(1).GetStringForWeeklyEvent(_guildMock!, _battle!);
		Assert.Contains("\nWeekly Event Info\n[", card.Description);
	}

	[TestMethod]
	public async Task GetReplayCard_ShowsTheReplayAndLogsWarning_WhenTheWeeklyEventFails()
	{
		// Arrange.
		Exception exception = new("Failed to get weekly event string");
		_weeklyEventServiceMock!.GetStringForWeeklyEvent(_guildMock!, _battle!).Returns<Task<string>>(_ => throw exception);

		// Act.
		EmbedOptions card = await _replayService!.GetReplayCard(_guildMock!, _battle!);

		// Assert.
		Assert.Contains("`1500` damage", card.Description);
		VerifyWarning("Could not check replay ", exception);
	}

	[TestMethod]
	public async Task GetReplayCard_ShowsTheRestAndLogsWarning_WhenTheTankIsUnknown()
	{
		// Arrange.
		_vehiclesRepositoryMock!.GetByIdAsync(_battle!.VehicleDescr).Returns((WotbVehicle?) null);

		// Act.
		EmbedOptions card = await _replayService!.GetReplayCard(_guildMock!, _battle);

		// Assert.
		Assert.AreEqual("Onbekende tank", card.Title);
		Assert.StartsWith("[\\[CLAN\\] Bob\\_1](", card.Description);
		VerifyWarning("Vehicle 12345 of replay ", null);
	}

	[TestMethod]
	public async Task GetReplayCard_ShowsTheNameAndTierAndLogsWarning_WhenTheTankCardCannotBeBuilt()
	{
		// Arrange.
		InvalidOperationException exception = new("BlitzKit failed");
		_tankCardServiceMock!.GetCardAsync(Arg.Any<WotbVehicle>()).Returns<Task<TankCard>>(_ => throw exception);

		// Act.
		EmbedOptions card = await _replayService!.GetReplayCard(_guildMock!, _battle!);

		// Assert.
		Assert.AreEqual("TankName", card.Title);
		Assert.StartsWith("Tier VII\n", card.Description);
		VerifyWarning("The tank card of TankName could not be built", exception);
	}

	[TestMethod]
	[DataRow("Bob_1", "[Bob\\_1](http", DisplayName = "No clan")]
	[DataRow("", "[" + ReplayService.DefaultLinkText + "](http", DisplayName = "No clan and no player name")]
	[DataRow("@everyone](x)", "[@\u200Beveryone\\]\\(x\\)](http", DisplayName = "Name that is not a player name")]
	public async Task GetReplayCard_LinksThePlayerToTheReplay_WhenThePlayerIsNotInAClan(string playerName, string expected)
	{
		// Arrange.
		_battle!.PlayerName = playerName;
		_clansRepositoryMock!.GetAccountClanInfoAsync(_battle.Protagonist).Returns((WotbAccountClanInfo?) null);

		// Act.
		EmbedOptions card = await _replayService!.GetReplayCard(_guildMock!, _battle);

		// Assert.
		Assert.Contains("\n" + expected, card.Description);
		_loggerMock!.Received(1).Log(
			LogLevel.Debug,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o.ToString()!.StartsWith("No clan information for account 12345 ")),
			null,
			Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task GetReplayCard_LeavesOutTheScores_WhenTheReplayHasNoPlayerData()
	{
		// Arrange.
		_battle!.PlayersData = [];

		// Act.
		EmbedOptions card = await _replayService!.GetReplayCard(_guildMock!, _battle);

		// Assert.
		Assert.HasCount(1, card.Fields);
		Assert.EndsWith(" Battle", card.Fields[0].Name);
	}

	[TestMethod]
	public async Task GetReplayCard_CanBeReadBack_WhenTheReplayIsInTheHallOfFame()
	{
		// Arrange.
		SetupCard("https://tank.example/wz-120");
		_weeklyEventServiceMock!.GetStringForWeeklyEvent(_guildMock!, _battle!).Returns("Je staat nu op plek 2 voor de meeste damage!");
		EmbedOptions card = await _replayService!.GetReplayCard(_guildMock!, _battle!, HofResultText.Added(2));

		// Act.
		ParsedReplayResult? result = ReplayResultParser.Parse(card.Title, card.Description, tier => TierText.Read(tier, Substitute.For<IDiscordMessageUtils>()));

		// Assert.
		Assert.IsNotNull(result?.Entry);
		Assert.AreEqual(2, result.Position);
		Assert.AreEqual("WZ-120", result.Entry.Tank);
		Assert.AreEqual(9, result.Entry.Tier);
		Assert.AreEqual("Bob_1", result.Entry.Speler);
		Assert.AreEqual(1500, result.Entry.Damage);
		Assert.AreEqual(_battle!.DetailsUrl, result.Entry.Link);
	}

	[TestMethod]
	public async Task GetReplayCard_LeavesOutAchievements_WhenTheyDoNotFitInAField()
	{
		// Arrange.
		SetupAchievements(200);

		// Act.
		EmbedOptions card = await _replayService!.GetReplayCard(_guildMock!, _battle!);

		// Assert. Discord allows 1024 characters in the value of a field.
		string value = GetField(card, "Achievements");
		Assert.IsLessThanOrEqualTo(1024, value.Length);
		Assert.StartsWith("Achievement with a long name 1 \u00B7 ", value);
		Assert.MatchesRegex(@" \u00B7 en \d+ meer$", value);
	}

	[TestMethod]
	public async Task GetReplayInfo_ReturnsTheBattleOfTheAttachment()
	{
		// Arrange.
		IDiscordAttachment attachment = Substitute.For<IDiscordAttachment>();
		IDiscordMember member = Substitute.For<IDiscordMember>();
		_discordAttachmentServiceMock!.ReadReplayAsync(attachment, member, "title")
			.Returns(Task.FromResult<WotInspectorBattle?>(new WotInspectorBattle { Title = "title" }));

		// Act.
		WotInspectorBattle? result = await _replayService!.GetReplayInfo("title", attachment, member);

		// Assert.
		Assert.IsNotNull(result);
		Assert.AreEqual("title", result.Title);
	}

	[TestMethod]
	public async Task GetReplayCard_LoadsTheAchievementsOnce_WhenTheyWereLoaded()
	{
		// Arrange.
		_battle!.PlayersData[0].Achievements.Add("403", 1);
		_achievementsRepositoryMock!.GetAllAsync().Returns(Task.FromResult<Dictionary<string, WotbAchievement>?>(new()
		{
			["sniperSeries"] = new WotbAchievement { AchievementId = "sniperSeries", Name = "Sniper", WotInspectorId = 403 }
		}));

		// Act.
		await _replayService!.GetReplayCard(_guildMock!, _battle!);
		await _replayService!.GetReplayCard(_guildMock!, _battle!);

		// Assert.
		await _achievementsRepositoryMock.Received(1).GetAllAsync();
	}

	[TestMethod]
	public async Task GetReplayCard_LoadsTheAchievementsAgain_WhenLoadingFailed()
	{
		// Arrange.
		_battle!.PlayersData[0].Achievements.Add("403", 1);
		_achievementsRepositoryMock!.GetAllAsync().Returns(Task.FromResult<Dictionary<string, WotbAchievement>?>(null));

		// Act.
		await _replayService!.GetReplayCard(_guildMock!, _battle!);
		await _replayService!.GetReplayCard(_guildMock!, _battle!);

		// Assert.
		await _achievementsRepositoryMock.Received(2).GetAllAsync();
	}

	private void SetupCard(string url)
	{
		_tankCardServiceMock!.GetCardAsync(Arg.Any<WotbVehicle>()).Returns(new TankCard("WZ-120", url, "https://tank.example/1841.webp", TankDetails));
	}

	private void SetupMap(MapInfo map)
	{
		_mapServiceMock!.GetAllMaps().Returns(new Dictionary<string, MapInfo> { [_battle!.MapId.ToString()] = map });
	}

	private void SetupAchievements(int count)
	{
		Dictionary<string, WotbAchievement> achievements = [];

		for (int i = 1; i <= count; i++)
		{
			achievements["a" + i] = new WotbAchievement { AchievementId = "a" + i, Name = "Achievement with a long name " + i, WotInspectorId = i, Order = i };
			_battle!.PlayersData[0].Achievements.Add(i.ToString(), 1);
		}

		_achievementsRepositoryMock!.GetAllAsync().Returns(achievements);
	}

	private static string GetField(EmbedOptions card, string name)
	{
		return card.Fields.Find(field => field.Name.EndsWith(" " + name))?.Value ?? string.Empty;
	}

	private void VerifyWarning(string start, Exception? exception)
	{
		_loggerMock!.Received(1).Log(
			LogLevel.Warning,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o.ToString()!.StartsWith(start)),
			exception,
			Arg.Any<Func<object, Exception?, string>>());
	}
}
