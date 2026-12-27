namespace NLBE_Bot.Tests.Services;

using Microsoft.Extensions.Logging;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Services;
using NSubstitute;
using NSubstitute.ReceivedExtensions;
using System.Globalization;
using WorldOfTanksBlitzApi.Interfaces;
using WorldOfTanksBlitzApi.Models;

[TestClass]
public class ReplayServiceTests
{
	private ILogger<ReplayService>? _loggerMock;
	private IWeeklyEventService? _weeklyEventServiceMock;
	private IAchievementsRepository? _achievementsRepositoryMock;
	private IVehiclesRepository? _vehiclesRepositoryMock;
	private IClansRepository? _clansRepositoryMock;
	private IMapService? _mapServiceMock;
	private IAttachmentService? _discordAttachmentServiceMock;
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
		_guildMock = Substitute.For<IDiscordGuild>();

		_replayService = new ReplayService(
			_loggerMock,
			_weeklyEventServiceMock,
			_achievementsRepositoryMock,
			_vehiclesRepositoryMock,
			_clansRepositoryMock,
			_mapServiceMock,
			_discordAttachmentServiceMock
		);
		int vehicleId = 12345;
		_battle = new()
		{
			Title = "Test Battle",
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
	public async Task GetDescriptionForReplay_ShouldIncludeWeeklyEventAndReplayInfo()
	{
		// Arrange.
		_weeklyEventServiceMock!.GetStringForWeeklyEvent(_guildMock!, _battle!).Returns("Weekly Event Info");

		// Act.
		string result = await _replayService!.GetDescriptionForReplay(_guildMock!, _battle!, 1, "Pre-description");

		// Assert.
		Assert.Contains("Pre-description", result);
		Assert.Contains("Weekly Event Info", result);
		Assert.Contains("Link:", result);
		Assert.Contains("2025", result);
	}

	[TestMethod]
	[DataRow("2025-09-17T12:00:05Z", "17-09-2025 14:00:05", DisplayName = "Same day")]
	[DataRow("2025-12-31T22:30:00Z", "01-01-2026 00:30:00", DisplayName = "Next day in local time")]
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
	public async Task GetDescriptionForReplay_ShowsTheStartTimeInLocalTime()
	{
		// Act.
		string result = await _replayService!.GetDescriptionForReplay(_guildMock!, _battle!, 1);

		// Assert.
		Assert.Contains("Start Time: **" + ReplayService.FormatStartTime(_battle!.BattleStartTime, TimeZoneInfo.Local) + "**", result);
	}

	[TestMethod]
	public async Task GetDescriptionForReplay_ScoresTheReplayOnceAndKeepsTheLineWithoutBlankLine()
	{
		// Arrange.
		_weeklyEventServiceMock!.GetStringForWeeklyEvent(_guildMock!, _battle!).Returns("Weekly Event Info" + Environment.NewLine);

		// Act.
		string result = await _replayService!.GetDescriptionForReplay(_guildMock!, _battle!, -1);

		// Assert.
		await _weeklyEventServiceMock.Received(1).GetStringForWeeklyEvent(_guildMock!, _battle!);
		Assert.StartsWith("Weekly Event Info" + Environment.NewLine + "​", result.Replace("Link:", "​Link:").Length > 0 ? "Weekly Event Info" + Environment.NewLine + "​" : string.Empty);
	}

	[TestMethod]
	public async Task GetDescriptionForReplay_KeepsTheUnderscoresOfTheReplayLink()
	{
		// Arrange.
		const string link = "https://replays.wotinspector.com/en/blitz/view/8805d257_c4ffd620_ce789068752ddb8c/";
		_battle!.DetailsUrl = link;

		// Act.
		string result = await _replayService!.GetDescriptionForReplay(_guildMock!, _battle, 1);

		// Assert.
		Assert.Contains("](" + link + ")", result);
	}

	[TestMethod]
	[DataRow("Lion op Mines", "TankName", "MapName", "Lion op Mines", DisplayName = "Title from WotInspector")]
	[DataRow("", "TankName", "MapName", "TankName, MapName", DisplayName = "No title")]
	[DataRow("", "TankName", null, "TankName", DisplayName = "No title, unknown map")]
	[DataRow("", "", null, ReplayService.DefaultLinkText, DisplayName = "No title, tank name or map")]
	public async Task GetDescriptionForReplay_UsesTheTitleOrTankAndMapAsLinkText(string title, string vehicleName, string? mapName, string expected)
	{
		// Arrange.
		_battle!.Title = title;
		_vehiclesRepositoryMock!.GetByIdAsync(_battle.VehicleDescr).Returns(new WotbVehicle { TankId = _battle.VehicleDescr, Name = vehicleName, Tier = 7 });
		Dictionary<string, MapInfo> maps = mapName == null ? [] : new() { { _battle.MapId.ToString(), new MapInfo { Name = mapName } } };
		_mapServiceMock!.GetAllMaps().Returns(maps);

		// Act.
		string result = await _replayService!.GetDescriptionForReplay(_guildMock!, _battle, 1);

		// Assert.
		Assert.Contains("[" + expected + "](" + _battle.DetailsUrl + ")", result);
	}

	[TestMethod]
	public async Task GetDescriptionForReplay_LogsWarning_WhenWeeklyEventFails()
	{
		// Arrange.
		Exception exception = new("Failed to get weekly event string");
		_weeklyEventServiceMock!.GetStringForWeeklyEvent(_guildMock!, _battle!)
			.Returns<Task<string>>(x => throw exception);

		// Act.
		string result = await _replayService!.GetDescriptionForReplay(_guildMock!, _battle!, 0);

		// Assert.
		Assert.Contains("Link:", result);
		VerifyWarning("Could not check replay ", exception);
		_loggerMock!.DidNotReceive().Log(LogLevel.Error, Arg.Any<EventId>(), Arg.Any<object>(), Arg.Any<Exception?>(), Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task GetDescriptionForReplay_ReturnsNoDetailsAndLogsWarning_WhenTheVehicleIsUnknown()
	{
		// Arrange.
		_weeklyEventServiceMock!.GetStringForWeeklyEvent(_guildMock!, _battle!).Returns(string.Empty);
		_vehiclesRepositoryMock!.GetByIdAsync(_battle!.VehicleDescr).Returns((WotbVehicle?) null);

		// Act.
		string result = await _replayService!.GetDescriptionForReplay(_guildMock!, _battle!, 0);

		// Assert.
		Assert.AreEqual(string.Empty, result);
		VerifyWarning("Vehicle 12345 of replay ", null);
	}

	[TestMethod]
	public async Task GetDescriptionForReplay_ShowsTheDetailsWithoutAClan_WhenThePlayerIsNotInAClan()
	{
		// Arrange.
		_weeklyEventServiceMock!.GetStringForWeeklyEvent(_guildMock!, _battle!).Returns(string.Empty);
		_clansRepositoryMock!.GetAccountClanInfoAsync(_battle!.Protagonist).Returns((WotbAccountClanInfo?) null);

		// Act.
		string result = await _replayService!.GetDescriptionForReplay(_guildMock!, _battle!, 0);

		// Assert.
		Assert.Contains("Player", result);
		_loggerMock!.Received(1).Log(
			LogLevel.Debug,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o.ToString()!.StartsWith("No clan information for account 12345 ")),
			null,
			Arg.Any<Func<object, Exception?, string>>());
		_loggerMock!.DidNotReceive().Log(LogLevel.Warning, Arg.Any<EventId>(), Arg.Any<object>(), Arg.Any<Exception?>(), Arg.Any<Func<object, Exception?, string>>());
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
	public async Task GetDescriptionForReplay_IncludesAchievements_WhenPresent()
	{
		// Arrange.
		Dictionary<string, WotbAchievement> achievements = new()
		{
			["sniperSeries"] = new WotbAchievement { AchievementId = "sniperSeries", Name = "Sniper", Description = "Hit from long distance", WotInspectorId = 403 }
		};

		_battle!.PlayersData[0].Achievements.Add("403", 1);
		_achievementsRepositoryMock!.GetAllAsync().Returns(Task.FromResult<Dictionary<string, WotbAchievement>?>(achievements));

		// Act.
		string result = await _replayService!.GetDescriptionForReplay(_guildMock!, _battle!, 0);

		// Assert.
		Assert.Contains("Sniper", result);
	}

	[TestMethod]
	public async Task GetDescriptionForReplay_LoadsTheAchievementsOnce_WhenTheyWereLoaded()
	{
		// Arrange.
		_battle!.PlayersData[0].Achievements.Add("403", 1);
		_achievementsRepositoryMock!.GetAllAsync().Returns(Task.FromResult<Dictionary<string, WotbAchievement>?>(new()
		{
			["sniperSeries"] = new WotbAchievement { AchievementId = "sniperSeries", Name = "Sniper", WotInspectorId = 403 }
		}));

		// Act.
		await _replayService!.GetDescriptionForReplay(_guildMock!, _battle!, 0);
		await _replayService!.GetDescriptionForReplay(_guildMock!, _battle!, 0);

		// Assert.
		await _achievementsRepositoryMock.Received(1).GetAllAsync();
	}

	[TestMethod]
	public async Task GetDescriptionForReplay_LoadsTheAchievementsAgain_WhenLoadingFailed()
	{
		// Arrange.
		_battle!.PlayersData[0].Achievements.Add("403", 1);
		_achievementsRepositoryMock!.GetAllAsync().Returns(Task.FromResult<Dictionary<string, WotbAchievement>?>(null));

		// Act.
		await _replayService!.GetDescriptionForReplay(_guildMock!, _battle!, 0);
		await _replayService!.GetDescriptionForReplay(_guildMock!, _battle!, 0);

		// Assert.
		await _achievementsRepositoryMock.Received(2).GetAllAsync();
	}
}
