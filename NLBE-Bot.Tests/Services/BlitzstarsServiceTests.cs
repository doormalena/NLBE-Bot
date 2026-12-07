namespace NLBE_Bot.Tests.Services;

using Microsoft.Extensions.Options;
using Newtonsoft.Json;
using NLBE_Bot.Blitzstars;
using NLBE_Bot.Configuration;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Services;
using NSubstitute;
using System;
using System.Collections.Generic;

[TestClass]
public class BlitzstarsServiceTests
{
	private const long AccountId = 123;
	private const string ApplicationId = "test-app-id";
	private const string BlitzstarsUrl = "https://www.blitzstars.com/api/tankhistories/for/123";
	private const string WotbUrl = "https://api.wotblitz.eu/wotb/tanks/stats/?application_id=test-app-id&account_id=123";
	private const long SecondsPerDay = 86400;

	private IOptions<BotOptions>? _options;
	private IApiRequester? _apiRequesterMock;
	private BlitzstarsService? _service;

	[TestInitialize]
	public void Setup()
	{
		_options = Options.Create(new BotOptions()
		{
			WotbApi = new WotbApiOptions()
			{
				// The service ignores BaseUri and always uses the hard-coded EU endpoint.
				BaseUri = "https://api.example.com",
				ApplicationId = ApplicationId
			}
		});
		_apiRequesterMock = Substitute.For<IApiRequester>();
		_service = new BlitzstarsService(_options, _apiRequesterMock);
	}

	[TestMethod]
	public void Constructor_ThrowsArgumentNullException_WhenAnyDependencyIsNull()
	{
		// Arrange.
		IOptions<BotOptions> optionsWithoutValue = Substitute.For<IOptions<BotOptions>>();
		optionsWithoutValue.Value.Returns((BotOptions) null!);

		// Act & Assert.
		Assert.ThrowsExactly<ArgumentNullException>(() => new BlitzstarsService(null!, _apiRequesterMock!));
		Assert.ThrowsExactly<ArgumentNullException>(() => new BlitzstarsService(optionsWithoutValue, _apiRequesterMock!));
		Assert.ThrowsExactly<ArgumentNullException>(() => new BlitzstarsService(_options!, null!));
	}

	#region Filter*DaysStats (Tank)

	[TestMethod]
	public void Filter90DaysStats_Tank_KeepsTanksPlayedWithin90DaysAndRemovesDuplicateReferences()
	{
		// Arrange.
		Tank day5 = TankPlayed(5), day45 = TankPlayed(45), day75 = TankPlayed(75), day120 = TankPlayed(120);

		// Act.
		List<Tank> result = _service!.Filter90DaysStats([day5, day45, day75, day120, day5]);

		// Assert.
		CollectionAssert.AreEqual(new[] { day5, day45, day75 }, result);
	}

	[TestMethod]
	public void Filter60DaysStats_Tank_KeepsTanksPlayedWithin60DaysAndRemovesDuplicateReferences()
	{
		// Arrange.
		Tank day5 = TankPlayed(5), day45 = TankPlayed(45), day75 = TankPlayed(75), day120 = TankPlayed(120);

		// Act.
		List<Tank> result = _service!.Filter60DaysStats([day5, day45, day75, day120, day45]);

		// Assert.
		CollectionAssert.AreEqual(new[] { day5, day45 }, result);
	}

	[TestMethod]
	public void Filter30DaysStats_Tank_KeepsTanksPlayedWithin30DaysAndRemovesDuplicateReferences()
	{
		// Arrange.
		Tank day5 = TankPlayed(5), day45 = TankPlayed(45), day75 = TankPlayed(75), day120 = TankPlayed(120);

		// Act.
		List<Tank> result = _service!.Filter30DaysStats([day5, day45, day75, day120, day5]);

		// Assert.
		CollectionAssert.AreEqual(new[] { day5 }, result);
	}

	[TestMethod]
	public void Filter30DaysStats_Tank_KeepsEqualButDistinctInstances_WhenValuesAreIdentical()
	{
		// Arrange.
		// Distinct() uses reference equality because Tank does not override Equals.
		int lastBattleTime = (int) DaysAgo(1);
		Tank first = new() { tank_id = 1, last_battle_time = lastBattleTime };
		Tank second = new() { tank_id = 1, last_battle_time = lastBattleTime };

		// Act.
		List<Tank> result = _service!.Filter30DaysStats([first, second]);

		// Assert.
		Assert.AreEqual(2, result.Count);
	}

	[TestMethod]
	public void Filter90DaysStats_Tank_ReturnsEmptyList_WhenInputIsEmpty()
	{
		// Act.
		List<Tank> result = _service!.Filter90DaysStats(new List<Tank>());

		// Assert.
		Assert.AreEqual(0, result.Count);
	}

	#endregion

	#region Filter*DaysStats (TankHistory)

	[TestMethod]
	public void Filter90DaysStats_TankHistory_KeepsHistoriesWithin90DaysAndRemovesDuplicateReferences()
	{
		// Arrange.
		TankHistory day5 = HistoryPlayed(5), day45 = HistoryPlayed(45), day75 = HistoryPlayed(75), day120 = HistoryPlayed(120);

		// Act.
		List<TankHistory> result = _service!.Filter90DaysStats([day5, day45, day75, day120, day75]);

		// Assert.
		CollectionAssert.AreEqual(new[] { day5, day45, day75 }, result);
	}

	[TestMethod]
	public void Filter60DaysStats_TankHistory_KeepsHistoriesWithin60DaysAndRemovesDuplicateReferences()
	{
		// Arrange.
		TankHistory day5 = HistoryPlayed(5), day45 = HistoryPlayed(45), day75 = HistoryPlayed(75), day120 = HistoryPlayed(120);

		// Act.
		List<TankHistory> result = _service!.Filter60DaysStats([day5, day45, day75, day120, day5]);

		// Assert.
		CollectionAssert.AreEqual(new[] { day5, day45 }, result);
	}

	[TestMethod]
	public void Filter30DaysStats_TankHistory_KeepsHistoriesWithin30DaysAndRemovesDuplicateReferences()
	{
		// Arrange.
		TankHistory day5 = HistoryPlayed(5), day45 = HistoryPlayed(45), day75 = HistoryPlayed(75), day120 = HistoryPlayed(120);

		// Act.
		List<TankHistory> result = _service!.Filter30DaysStats([day120, day5, day45, day75, day5]);

		// Assert.
		CollectionAssert.AreEqual(new[] { day5 }, result);
	}

	[TestMethod]
	public void Filter90DaysStats_TankHistory_ThrowsNullReferenceException_WhenInputIsNull()
	{
		// Act & Assert.
		Assert.ThrowsExactly<NullReferenceException>(() => _service!.Filter90DaysStats((List<TankHistory>) null!));
	}

	#endregion

	#region ConvertToDateTime

	[TestMethod]
	[DataRow(2024, 1, 15, 0, DisplayName = "January")]
	[DataRow(2024, 3, 30, 0, DisplayName = "Day before last Sunday of March")]
	[DataRow(2024, 4, 1, 1, DisplayName = "Day after last Sunday of March")]
	[DataRow(2024, 7, 15, 1, DisplayName = "July")]
	[DataRow(2024, 10, 26, 1, DisplayName = "Day before last Sunday of October")]
	[DataRow(2024, 11, 15, 1, DisplayName = "November")]
	[DataRow(2024, 12, 15, 1, DisplayName = "December")]
	public void ConvertToDateTime_AddsOneHourOnlyAfterLastSundayOfMarch(int year, int month, int day, int expectedExtraHours)
	{
		// Arrange.
		long seconds = new DateTimeOffset(year, month, day, 12, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();

		// Act.
		DateTime result = _service!.ConvertToDateTime(seconds);

		// Assert.
		// BUG (current behaviour): IsWinter returns "date >= last Sunday of October || date > last Sunday of March",
		// which is true from April through December (summer included) and false in January-March (real winter).
		// The intended second condition was most likely "date < last Sunday of March".
		Assert.AreEqual(LocalEpochToUtc(seconds).AddHours(expectedExtraHours), result);
	}

	[TestMethod]
	public void ConvertToDateTime_TreatsEpochAsLocalTimeAndReturnsUtcKind()
	{
		// Arrange.
		long seconds = new DateTimeOffset(2024, 1, 15, 12, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();
		DateTime unspecified = new DateTime(1970, 1, 1).AddSeconds(seconds);

		// Act.
		DateTime result = _service!.ConvertToDateTime(seconds);

		// Assert.
		// BUG (current behaviour): the Unix epoch is created with DateTimeKind.Unspecified, so ToUniversalTime()
		// treats it as machine-local time. The result is shifted by the local UTC offset and depends on the host time zone.
		Assert.AreEqual(DateTimeKind.Utc, result.Kind);
		Assert.AreEqual(DateTime.UnixEpoch.AddSeconds(seconds) - TimeZoneInfo.Local.GetUtcOffset(unspecified), result);
	}

	#endregion

	#region Combine

	[TestMethod]
	public void Combine_GroupsHistoriesByTankIdAndAttachesMatchingVehicle()
	{
		// Arrange.
		TankHistory a = History(1, 200, 10, "a");
		TankHistory b = History(1, 150, 20, "b");
		TankHistory c = History(2, 300, 30, "c");
		Vehicle v1 = CreateVehicle(1, 1, 50);
		Vehicle v2 = CreateVehicle(2, 1, 60);
		Vehicle v99 = CreateVehicle(99, 1, 70);

		// Act.
		Dictionary<int, PlayerTankAndTankHistory> result = _service!.Combine([v99, v2, v1], [a, c, b]);

		// Assert.
		// Vehicles without history are ignored.
		CollectionAssert.AreEquivalent(new[] { 1, 2 }, result.Keys.ToArray());
		Assert.AreSame(v1, result[1].PlayerTank);
		CollectionAssert.AreEqual(new[] { a, b }, result[1].TnkHistoryList);
		Assert.AreSame(v2, result[2].PlayerTank);
		CollectionAssert.AreEqual(new[] { c }, result[2].TnkHistoryList);
	}

	[TestMethod]
	public void Combine_CreatesPlaceholderVehicle_WhenNoVehicleMatches()
	{
		// Arrange.
		TankHistory history = History(7, 200, 10, "a");

		// Act.
		Dictionary<int, PlayerTankAndTankHistory> result = _service!.Combine([], [history]);

		// Assert.
		Vehicle placeholder = result[7].PlayerTank;
		Assert.AreEqual(7, placeholder.tank_id);
		Assert.IsNotNull(placeholder.all);
		Assert.AreEqual(0, placeholder.all.battles);
		Assert.AreEqual(0, placeholder.last_battle_time);
	}

	[TestMethod]
	public void Combine_UsesFirstVehicle_WhenMultipleVehiclesHaveSameTankId()
	{
		// Arrange.
		Vehicle first = CreateVehicle(1, 1, 10);
		Vehicle second = CreateVehicle(1, 1, 20);

		// Act.
		Dictionary<int, PlayerTankAndTankHistory> result = _service!.Combine([first, second], [History(1, 200, 5, "a")]);

		// Assert.
		Assert.AreSame(first, result[1].PlayerTank);
	}

	[TestMethod]
	public void Combine_ReturnsEmptyDictionary_WhenThereAreNoHistories()
	{
		// Act.
		Dictionary<int, PlayerTankAndTankHistory> result = _service!.Combine([CreateVehicle(1, 1, 10)], []);

		// Assert.
		Assert.AreEqual(0, result.Count);
	}

	[TestMethod]
	public void Combine_AddsZeroStatsHistoryTenDaysEarlier_WhenFirstHistoryIsWithinLast90Days()
	{
		// Arrange.
		TankHistory recent = History(1, 40, 150, "b");
		List<TankHistory> input = [recent];

		// Act.
		Dictionary<int, PlayerTankAndTankHistory> result = _service!.Combine([CreateVehicle(1, 1, 200)], input);

		// Assert.
		List<TankHistory> list = result[1].TnkHistoryList;
		Assert.AreEqual(2, list.Count);
		TankHistory synthetic = list[0];
		Assert.AreEqual(recent.last_battle_time - (10 * SecondsPerDay), synthetic.last_battle_time);
		Assert.AreEqual(recent.account_id, synthetic.account_id);
		Assert.AreEqual(recent.region, synthetic.region);
		Assert.AreEqual(recent.tank_id, synthetic.tank_id);
		Assert.AreEqual(0, synthetic.all.battles);
		Assert.IsNull(synthetic._id);
		Assert.AreSame(recent, list[1]);
		Assert.AreEqual(1, input.Count, "The input list must not be modified.");
	}

	[TestMethod]
	public void Combine_DoesNotAddZeroStatsHistory_WhenFirstHistoryIsOlderThan90Days()
	{
		// Arrange.
		TankHistory old = History(1, 200, 100, "a");
		TankHistory recent = History(1, 10, 150, "b");

		// Act.
		Dictionary<int, PlayerTankAndTankHistory> result = _service!.Combine([CreateVehicle(1, 1, 200)], [old, recent]);

		// Assert.
		CollectionAssert.AreEqual(new[] { old, recent }, result[1].TnkHistoryList);
	}

	[TestMethod]
	public void Combine_OnlyChecksFirstHistoryInInputOrder_WhenHistoriesAreUnsorted()
	{
		// Arrange.
		TankHistory old = History(1, 200, 100, "a");
		TankHistory recent = History(1, 10, 150, "b");

		// Act.
		Dictionary<int, PlayerTankAndTankHistory> result = _service!.Combine([CreateVehicle(1, 1, 200)], [recent, old]);

		// Assert.
		// Only TnkHistoryList[0] (input order) is checked, so unsorted input gets a synthetic entry even though
		// an older history exists. Blitzstars normally returns histories oldest-first. The list is then re-sorted.
		List<TankHistory> list = result[1].TnkHistoryList;
		Assert.AreEqual(3, list.Count);
		Assert.AreSame(old, list[0]);
		Assert.AreEqual(recent.last_battle_time - (10 * SecondsPerDay), list[1].last_battle_time);
		Assert.AreSame(recent, list[2]);
	}

	#endregion

	#region Get90DayBattles

	[TestMethod]
	public async Task Get90DayBattles_RequestsBlitzstarsAndHardCodedEuWotbEndpoints()
	{
		// Arrange.
		SetupApi([], []);

		// Act.
		await _service!.Get90DayBattles(AccountId);

		// Assert.
		await _apiRequesterMock!.Received(1).GetRequest(BlitzstarsService.TankHistoriesRequest, BlitzstarsUrl, null);
		await _apiRequesterMock!.Received(1).GetRequest(BlitzstarsService.TankStatisticsRequest, WotbUrl, null);
		await _apiRequesterMock!.Received(2).GetRequest(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Dictionary<string, string>>());
	}

	[TestMethod]
	public async Task Get90DayBattles_ReturnsZero_WhenThereAreNoHistories()
	{
		// Arrange.
		SetupApi([], [CreateVehicle(1, 1, 200)]);

		// Act.
		int result = await _service!.Get90DayBattles(AccountId);

		// Assert.
		// Tanks without a Blitzstars history are ignored entirely.
		Assert.AreEqual(0, result);
	}

	[TestMethod]
	public async Task Get90DayBattles_ReturnsDifferenceWithLastHistoryBeforeWindow_WhenTankWasPlayedRecently()
	{
		// Arrange.
		SetupApi(
			[History(1, 200, 100, "a"), History(1, 50, 150, "b")],
			[CreateVehicle(1, 1, 200)]);

		// Act.
		int result = await _service!.Get90DayBattles(AccountId);

		// Assert.
		Assert.AreEqual(100, result);
	}

	[TestMethod]
	public async Task Get90DayBattles_SumsOverTanksAndIgnoresInactiveTanks()
	{
		// Arrange.
		SetupApi(
			[History(1, 200, 100, "a"), History(1, 50, 150, "b"), History(2, 300, 50, "c")],
			[CreateVehicle(1, 1, 200), CreateVehicle(2, 200, 60)]);

		// Act.
		int result = await _service!.Get90DayBattles(AccountId);

		// Assert.
		Assert.AreEqual(100, result);
	}

	[TestMethod]
	public async Task Get90DayBattles_CountsBattles_WhenTankWasOnlyPlayedBetween60And90DaysAgo()
	{
		// Arrange.
		SetupApi(
			[History(1, 200, 100, "a"), History(1, 75, 150, "b")],
			[CreateVehicle(1, 70, 150)]);

		// Act.
		int result = await _service!.Get90DayBattles(AccountId);

		// Assert.
		Assert.AreEqual(50, result);
	}

	[TestMethod]
	public async Task Get90DayBattles_CountsAllBattles_WhenFirstHistoryIsWithinLast90Days()
	{
		// Arrange.
		// Combine inserts a zero-stats history 10 days before the first one, which becomes the 90-day baseline.
		SetupApi(
			[History(1, 40, 150, "b")],
			[CreateVehicle(1, 1, 200)]);

		// Act.
		int result = await _service!.Get90DayBattles(AccountId);

		// Assert.
		Assert.AreEqual(200, result);
	}

	[TestMethod]
	public async Task Get90DayBattles_UsesLatestHistoryAsLive_WhenVehicleIsMissingFromWotbResponse()
	{
		// Arrange.
		SetupApi(
			[History(1, 200, 100, "a"), History(1, 50, 150, "b")],
			[]);

		// Act.
		int result = await _service!.Get90DayBattles(AccountId);

		// Assert.
		Assert.AreEqual(50, result);
	}

	[TestMethod]
	[DataRow(null, 80, DisplayName = "Regular update: first in-window history is the baseline")]
	[DataRow(30, 100, DisplayName = "Update type 30: previous history is the baseline")]
	public async Task Get90DayBattles_ChoosesBaselineBasedOnUpdateType_WhenFirstInWindowHistoryIsNearWindowStart(int? updateType, int expected)
	{
		// Arrange.
		TankHistory nearStart = History(1, 85, 120, "b");
		nearStart.update_type = updateType;
		SetupApi(
			[History(1, 200, 100, "a"), nearStart],
			[CreateVehicle(1, 1, 200)]);

		// Act.
		int result = await _service!.Get90DayBattles(AccountId);

		// Assert.
		Assert.AreEqual(expected, result);
	}

	[TestMethod]
	public async Task Get90DayBattles_ThrowsArgumentNullException_WhenWotbResponseHasNoVehicleData()
	{
		// Arrange.
		_apiRequesterMock!.GetRequest(BlitzstarsService.TankHistoriesRequest, BlitzstarsUrl, Arg.Any<Dictionary<string, string>>()).Returns("[]");
		_apiRequesterMock!.GetRequest(BlitzstarsService.TankStatisticsRequest, WotbUrl, Arg.Any<Dictionary<string, string>>()).Returns("{\"status\":\"ok\",\"meta\":{\"count\":1},\"data\":{\"123\":null}}");

		// Act & Assert.
		// BUG (current behaviour): an account without tank stats (data is null) crashes instead of returning 0.
		await Assert.ThrowsExactlyAsync<ArgumentNullException>(() => _service!.Get90DayBattles(AccountId));
	}

	[TestMethod]
	public async Task Get90DayBattles_ThrowsNullReferenceException_WhenBlitzstarsReturnsNull()
	{
		// Arrange.
		_apiRequesterMock!.GetRequest(BlitzstarsService.TankHistoriesRequest, BlitzstarsUrl, Arg.Any<Dictionary<string, string>>()).Returns("null");
		_apiRequesterMock!.GetRequest(BlitzstarsService.TankStatisticsRequest, WotbUrl, Arg.Any<Dictionary<string, string>>()).Returns(WotbResponse([]));

		// Act & Assert.
		// BUG (current behaviour): an unknown Blitzstars account ("null" body) crashes instead of returning 0.
		await Assert.ThrowsExactlyAsync<NullReferenceException>(() => _service!.Get90DayBattles(AccountId));
	}

	[TestMethod]
	public async Task Get90DayBattles_PropagatesException_WhenApiRequestFails()
	{
		// Arrange.
		_apiRequesterMock!.GetRequest(BlitzstarsService.TankHistoriesRequest, BlitzstarsUrl, Arg.Any<Dictionary<string, string>>()).Returns(Task.FromException<string>(new HttpRequestException("down")));

		// Act & Assert.
		await Assert.ThrowsExactlyAsync<HttpRequestException>(() => _service!.Get90DayBattles(AccountId));
		await _apiRequesterMock!.DidNotReceive().GetRequest(BlitzstarsService.TankStatisticsRequest, WotbUrl, Arg.Any<Dictionary<string, string>>());
	}

	#endregion

	private void SetupApi(List<TankHistory> histories, List<Vehicle> vehicles)
	{
		_apiRequesterMock!.GetRequest(BlitzstarsService.TankHistoriesRequest, BlitzstarsUrl, Arg.Any<Dictionary<string, string>>()).Returns(JsonConvert.SerializeObject(histories));
		_apiRequesterMock!.GetRequest(BlitzstarsService.TankStatisticsRequest, WotbUrl, Arg.Any<Dictionary<string, string>>()).Returns(WotbResponse(vehicles));
	}

	private static string WotbResponse(List<Vehicle> vehicles)
	{
		return "{\"status\":\"ok\",\"meta\":{\"count\":1},\"data\":{\"" + AccountId + "\":" + JsonConvert.SerializeObject(vehicles) + "}}";
	}

	private static long DaysAgo(double days)
	{
		return DateTimeOffset.UtcNow.AddDays(-days).ToUnixTimeSeconds();
	}

	private static DateTime LocalEpochToUtc(long seconds)
	{
		return new DateTime(1970, 1, 1).AddSeconds(seconds).ToUniversalTime();
	}

	private static Tank TankPlayed(double daysAgo)
	{
		return new Tank() { tank_id = 1, last_battle_time = (int) DaysAgo(daysAgo) };
	}

	private static TankHistory HistoryPlayed(double daysAgo)
	{
		return new TankHistory() { tank_id = 1, last_battle_time = DaysAgo(daysAgo) };
	}

	private static TankHistory History(int tankId, double daysAgo, int battles, string id)
	{
		return new TankHistory()
		{
			_id = id,
			tank_id = tankId,
			account_id = AccountId,
			region = "eu",
			last_battle_time = DaysAgo(daysAgo),
			all = new All() { battles = battles }
		};
	}

	private static Vehicle CreateVehicle(int tankId, double daysAgo, int battles)
	{
		return new Vehicle()
		{
			tank_id = tankId,
			account_id = (int) AccountId,
			last_battle_time = (int) DaysAgo(daysAgo),
			all = new All() { battles = battles }
		};
	}
}
