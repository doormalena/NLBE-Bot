namespace NLBE_Bot.Tests.Services;

using Microsoft.Extensions.Logging;
using Newtonsoft.Json;
using NLBE_Bot.Blitzstars;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Services;
using NSubstitute;
using System;
using System.Collections.Generic;
using WorldOfTanksBlitzApi.Interfaces;
using WorldOfTanksBlitzApi.Models;

[TestClass]
public class BlitzstarsServiceTests
{
	private const long AccountId = 123;
	private const string BlitzstarsUrl = "https://www.blitzstars.com/api/tankhistories/for/123";
	private const long SecondsPerDay = 86400;

	/// <summary>
	/// The fixed "now" of the tests, in summer so that a local clock in the Netherlands would be two hours ahead of UTC.
	/// </summary>
	private static readonly DateTimeOffset Now = new(2024, 7, 15, 12, 0, 0, TimeSpan.Zero);

	private IAccountsRepository? _accountsRepositoryMock;
	private IApiRequester? _apiRequesterMock;
	private TimeProvider? _timeProvider;
	private ILogger<BlitzstarsService>? _loggerMock;
	private BlitzstarsService? _service;

	[TestInitialize]
	public void Setup()
	{
		_accountsRepositoryMock = Substitute.For<IAccountsRepository>();
		_apiRequesterMock = Substitute.For<IApiRequester>();
		_timeProvider = new FixedTimeProvider(Now);
		_loggerMock = Substitute.For<ILogger<BlitzstarsService>>();
		_service = new BlitzstarsService(_accountsRepositoryMock, _apiRequesterMock, _timeProvider, _loggerMock);
	}

	[TestMethod]
	public void Constructor_ThrowsArgumentNullException_WhenAnyDependencyIsNull()
	{
		// Act & Assert.
		Assert.ThrowsExactly<ArgumentNullException>(() => new BlitzstarsService(null!, _apiRequesterMock!, _timeProvider!, _loggerMock!));
		Assert.ThrowsExactly<ArgumentNullException>(() => new BlitzstarsService(_accountsRepositoryMock!, null!, _timeProvider!, _loggerMock!));
		Assert.ThrowsExactly<ArgumentNullException>(() => new BlitzstarsService(_accountsRepositoryMock!, _apiRequesterMock!, null!, _loggerMock!));
		Assert.ThrowsExactly<ArgumentNullException>(() => new BlitzstarsService(_accountsRepositoryMock!, _apiRequesterMock!, _timeProvider!, null!));
	}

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
		int[] expectedAccountIds = [1, 2];
		CollectionAssert.AreEquivalent(expectedAccountIds, result.Keys.ToArray());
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
		Assert.IsEmpty(result);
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
		Assert.HasCount(2, list);
		TankHistory synthetic = list[0];
		Assert.AreEqual(recent.last_battle_time - (10 * SecondsPerDay), synthetic.last_battle_time);
		Assert.AreEqual(recent.account_id, synthetic.account_id);
		Assert.AreEqual(recent.region, synthetic.region);
		Assert.AreEqual(recent.tank_id, synthetic.tank_id);
		Assert.AreEqual(0, synthetic.all.battles);
		Assert.IsNull(synthetic._id);
		Assert.AreSame(recent, list[1]);
		Assert.HasCount(1, input, "The input list must not be modified.");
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
		Assert.HasCount(3, list);
		Assert.AreSame(old, list[0]);
		Assert.AreEqual(recent.last_battle_time - (10 * SecondsPerDay), list[1].last_battle_time);
		Assert.AreSame(recent, list[2]);
	}

	#endregion

	#region Get90DayBattles

	[TestMethod]
	public async Task Get90DayBattles_RequestsBlitzstarsHistoriesAndWotbTankStatisticsThroughRepository()
	{
		// Arrange.
		SetupApi([], []);

		// Act.
		await _service!.Get90DayBattles(AccountId);

		// Assert.
		await _apiRequesterMock!.Received(1).GetRequest(BlitzstarsService.TankHistoriesRequest, BlitzstarsUrl, null);
		await _apiRequesterMock!.Received(1).GetRequest(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Dictionary<string, string>>());
		await _accountsRepositoryMock!.Received(1).GetTankStatisticsAsync(AccountId);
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
	public async Task Get90DayBattles_ReturnsZero_WhenAccountHasNoTankStatistics()
	{
		// Arrange.
		_apiRequesterMock!.GetRequest(BlitzstarsService.TankHistoriesRequest, BlitzstarsUrl, Arg.Any<Dictionary<string, string>>()).Returns("[]");
		_accountsRepositoryMock!.GetTankStatisticsAsync(AccountId).Returns([]);

		// Act.
		int result = await _service!.Get90DayBattles(AccountId);

		// Assert.
		Assert.AreEqual(0, result);
	}

	[TestMethod]
	public async Task Get90DayBattles_ReturnsZeroAndLogsInformation_WhenBlitzstarsDoesNotKnowTheAccount()
	{
		// Arrange.
		_apiRequesterMock!.GetRequest(BlitzstarsService.TankHistoriesRequest, BlitzstarsUrl, Arg.Any<Dictionary<string, string>>()).Returns("null");

		// Act.
		int result = await _service!.Get90DayBattles(AccountId);

		// Assert.
		Assert.AreEqual(0, result);
		await _accountsRepositoryMock!.DidNotReceive().GetTankStatisticsAsync(Arg.Any<long>());
		_loggerMock!.Received(1).Log(
			LogLevel.Information,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains("Blitzstars has no tank history")),
			null,
			Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	[DataRow(90 - (0.5 / 24), 50, DisplayName = "Half an hour inside the window")]
	[DataRow(90 + (0.5 / 24), 30, DisplayName = "Half an hour outside the window")]
	public async Task Get90DayBattles_MeasuresWindowFromUtcNow_WhenHistoryIsNearWindowStart(double daysAgo, int expected)
	{
		// Arrange.
		// Timestamps are UTC. A clock that runs on local time (two hours ahead in summer) would move the window
		// and leave out the history from half an hour inside the window.
		SetupApi(
			[History(1, 200, 100, "a"), History(1, daysAgo, 150, "b"), History(1, 85, 170, "c")],
			[CreateVehicle(1, 1, 200)]);

		// Act.
		int result = await _service!.Get90DayBattles(AccountId);

		// Assert.
		Assert.AreEqual(expected, result);
	}

	[TestMethod]
	public async Task Get90DayBattles_PropagatesException_WhenApiRequestFails()
	{
		// Arrange.
		_apiRequesterMock!.GetRequest(BlitzstarsService.TankHistoriesRequest, BlitzstarsUrl, Arg.Any<Dictionary<string, string>>()).Returns(Task.FromException<string>(new HttpRequestException("down")));

		// Act & Assert.
		await Assert.ThrowsExactlyAsync<HttpRequestException>(() => _service!.Get90DayBattles(AccountId));
		await _accountsRepositoryMock!.DidNotReceive().GetTankStatisticsAsync(Arg.Any<long>());
	}

	[TestMethod]
	public void ToVehicle_CopiesStatisticsAndConvertsDatesToUnixTime()
	{
		// Arrange.
		Vehicle original = CreateVehicle(5, 3, 250);
		original.account_id = (int) AccountId;
		original.max_xp = 1500;
		original.mark_of_mastery = 4;
		original.all.wins = 120;
		WotbTankStatistics statistics = ToTankStatistics([original])[0];

		// Act.
		Vehicle result = BlitzstarsService.ToVehicle(statistics);

		// Assert.
		Assert.AreEqual(5, result.tank_id);
		Assert.AreEqual((int) AccountId, result.account_id);
		Assert.AreEqual(original.last_battle_time, result.last_battle_time);
		Assert.AreEqual(1500, result.max_xp);
		Assert.AreEqual(4, result.mark_of_mastery);
		Assert.AreEqual(250, result.all.battles);
		Assert.AreEqual(120, result.all.wins);
	}

	#endregion

	private void SetupApi(List<TankHistory> histories, List<Vehicle> vehicles)
	{
		_apiRequesterMock!.GetRequest(BlitzstarsService.TankHistoriesRequest, BlitzstarsUrl, Arg.Any<Dictionary<string, string>>()).Returns(JsonConvert.SerializeObject(histories));
		_accountsRepositoryMock!.GetTankStatisticsAsync(AccountId).Returns(ToTankStatistics(vehicles));
	}

	/// <summary>
	/// Reads the vehicles as the WotB API returns them into the tank statistics model, like AccountsRepository does.
	/// </summary>
	private static List<WotbTankStatistics> ToTankStatistics(List<Vehicle> vehicles)
	{
		return System.Text.Json.JsonSerializer.Deserialize<List<WotbTankStatistics>>(JsonConvert.SerializeObject(vehicles))!;
	}

	private static long DaysAgo(double days)
	{
		return Now.AddDays(-days).ToUnixTimeSeconds();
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

	/// <summary>
	/// A clock fixed at <paramref name="utcNow"/>, in a time zone two hours ahead of UTC.
	/// </summary>
	private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
	{
		public override TimeZoneInfo LocalTimeZone
		{
			get;
		} = TimeZoneInfo.CreateCustomTimeZone("UTC+2", TimeSpan.FromHours(2), "UTC+2", "UTC+2");

		public override DateTimeOffset GetUtcNow()
		{
			return utcNow;
		}
	}
}
