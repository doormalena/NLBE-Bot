namespace NLBE_Bot.Tests.Services;

using Microsoft.Extensions.Logging;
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

	/// <summary>
	/// The fixed "now" of the tests, in summer so that a local clock in the Netherlands would be two hours ahead of UTC.
	/// </summary>
	private static readonly DateTimeOffset Now = new(2024, 7, 15, 12, 0, 0, TimeSpan.Zero);

	private IAccountsRepository? _accountsRepositoryMock;
	private IBlitzstarsRepository? _blitzstarsRepositoryMock;
	private TimeProvider? _timeProvider;
	private ILogger<BlitzstarsService>? _loggerMock;
	private BlitzstarsService? _service;

	[TestInitialize]
	public void Setup()
	{
		_accountsRepositoryMock = Substitute.For<IAccountsRepository>();
		_blitzstarsRepositoryMock = Substitute.For<IBlitzstarsRepository>();
		_timeProvider = new FixedTimeProvider(Now);
		_loggerMock = Substitute.For<ILogger<BlitzstarsService>>();
		_service = new BlitzstarsService(_accountsRepositoryMock, _blitzstarsRepositoryMock, _timeProvider, _loggerMock);
	}

	[TestMethod]
	public void Constructor_ThrowsArgumentNullException_WhenAnyDependencyIsNull()
	{
		// Act & Assert.
		Assert.ThrowsExactly<ArgumentNullException>(() => new BlitzstarsService(null!, _blitzstarsRepositoryMock!, _timeProvider!, _loggerMock!));
		Assert.ThrowsExactly<ArgumentNullException>(() => new BlitzstarsService(_accountsRepositoryMock!, null!, _timeProvider!, _loggerMock!));
		Assert.ThrowsExactly<ArgumentNullException>(() => new BlitzstarsService(_accountsRepositoryMock!, _blitzstarsRepositoryMock!, null!, _loggerMock!));
		Assert.ThrowsExactly<ArgumentNullException>(() => new BlitzstarsService(_accountsRepositoryMock!, _blitzstarsRepositoryMock!, _timeProvider!, null!));
	}

	[TestMethod]
	public async Task Get90DayBattles_RequestsBlitzstarsHistoriesAndWotbTankStatisticsThroughRepositories()
	{
		// Arrange.
		Setup([], []);

		// Act.
		await _service!.Get90DayBattles(AccountId);

		// Assert.
		await _blitzstarsRepositoryMock!.Received(1).GetTankHistoriesAsync(AccountId);
		await _accountsRepositoryMock!.Received(1).GetTankStatisticsAsync(AccountId);
	}

	[TestMethod]
	public async Task Get90DayBattles_ReturnsZero_WhenThereAreNoHistories()
	{
		// Arrange.
		Setup([], [Statistics(1, 1, 200)]);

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
		Setup(
			[History(1, 200, 100, "a"), History(1, 50, 150, "b")],
			[Statistics(1, 1, 200)]);

		// Act.
		int result = await _service!.Get90DayBattles(AccountId);

		// Assert.
		Assert.AreEqual(100, result);
	}

	[TestMethod]
	public async Task Get90DayBattles_SumsOverTanksAndIgnoresInactiveTanks()
	{
		// Arrange.
		Setup(
			[History(1, 200, 100, "a"), History(2, 300, 50, "c"), History(1, 50, 150, "b"), History(3, 200, 10, "d"), History(3, 30, 20, "e")],
			[Statistics(1, 1, 200), Statistics(2, 200, 60), Statistics(3, 2, 40)]);

		// Act.
		int result = await _service!.Get90DayBattles(AccountId);

		// Assert.
		Assert.AreEqual(100 + 30, result);
	}

	[TestMethod]
	public async Task Get90DayBattles_CountsBattles_WhenTankWasOnlyPlayedBetween60And90DaysAgo()
	{
		// Arrange.
		Setup(
			[History(1, 200, 100, "a"), History(1, 75, 150, "b")],
			[Statistics(1, 70, 150)]);

		// Act.
		int result = await _service!.Get90DayBattles(AccountId);

		// Assert.
		Assert.AreEqual(50, result);
	}

	[TestMethod]
	public async Task Get90DayBattles_CountsAllBattles_WhenFirstHistoryIsWithinLast90Days()
	{
		// Arrange.
		// A zero-battles snapshot 10 days before the first history becomes the 90-day baseline.
		Setup(
			[History(1, 40, 150, "b")],
			[Statistics(1, 1, 200)]);

		// Act.
		int result = await _service!.Get90DayBattles(AccountId);

		// Assert.
		Assert.AreEqual(200, result);
	}

	[TestMethod]
	public async Task Get90DayBattles_UsesLatestHistoryAsCurrent_WhenTankIsMissingFromWotbStatistics()
	{
		// Arrange.
		Setup(
			[History(1, 200, 100, "a"), History(1, 50, 150, "b")],
			[]);

		// Act.
		int result = await _service!.Get90DayBattles(AccountId);

		// Assert.
		Assert.AreEqual(50, result);
	}

	[TestMethod]
	public async Task Get90DayBattles_CountsMissingStatisticsAsZeroBattles_WhenHistoryOrWotbStatisticsHaveNoTotals()
	{
		// Arrange.
		Setup(
			[History(1, 200, 0, "a", withTotals: false), History(1, 50, 150, "b")],
			[new WotbTankStatistics { TankId = 1, AccountId = AccountId }]);

		// Act.
		int result = await _service!.Get90DayBattles(AccountId);

		// Assert.
		// The WotB statistics have no last battle time and no totals, so the latest history is the current one.
		Assert.AreEqual(150, result);
	}

	[TestMethod]
	[DataRow(null, 80, DisplayName = "Regular update: first in-window history is the baseline")]
	[DataRow(30, 100, DisplayName = "Update type 30: previous history is the baseline")]
	public async Task Get90DayBattles_ChoosesBaselineBasedOnUpdateType_WhenFirstInWindowHistoryIsNearWindowStart(int? updateType, int expected)
	{
		// Arrange.
		Setup(
			[History(1, 200, 100, "a"), History(1, 85, 120, "b", updateType)],
			[Statistics(1, 1, 200)]);

		// Act.
		int result = await _service!.Get90DayBattles(AccountId);

		// Assert.
		Assert.AreEqual(expected, result);
	}

	[TestMethod]
	public async Task Get90DayBattles_ReturnsZero_WhenAccountHasNoTankStatistics()
	{
		// Arrange.
		Setup([], []);

		// Act.
		int result = await _service!.Get90DayBattles(AccountId);

		// Assert.
		Assert.AreEqual(0, result);
	}

	[TestMethod]
	public async Task Get90DayBattles_ReturnsZeroAndLogsInformation_WhenBlitzstarsDoesNotKnowTheAccount()
	{
		// Arrange.
		_blitzstarsRepositoryMock!.GetTankHistoriesAsync(AccountId).Returns((IReadOnlyList<BlitzstarsTankHistory>?) null);

		// Act.
		int result = await _service!.Get90DayBattles(AccountId);

		// Assert.
		Assert.AreEqual(0, result);
		await _accountsRepositoryMock!.DidNotReceive().GetTankStatisticsAsync(Arg.Any<long>());
		_loggerMock!.Received(1).Log(
			LogLevel.Information,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains("Blitzstars has no tank history for the account,")),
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
		Setup(
			[History(1, 200, 100, "a"), History(1, daysAgo, 150, "b"), History(1, 85, 170, "c")],
			[Statistics(1, 1, 200)]);

		// Act.
		int result = await _service!.Get90DayBattles(AccountId);

		// Assert.
		Assert.AreEqual(expected, result);
	}

	[TestMethod]
	public async Task Get90DayBattles_PropagatesException_WhenBlitzstarsRequestFails()
	{
		// Arrange.
		_blitzstarsRepositoryMock!.GetTankHistoriesAsync(AccountId).Returns(Task.FromException<IReadOnlyList<BlitzstarsTankHistory>?>(new HttpRequestException("down")));

		// Act & Assert.
		await Assert.ThrowsExactlyAsync<HttpRequestException>(() => _service!.Get90DayBattles(AccountId));
		await _accountsRepositoryMock!.DidNotReceive().GetTankStatisticsAsync(Arg.Any<long>());
	}

	private void Setup(List<BlitzstarsTankHistory> histories, List<WotbTankStatistics> statistics)
	{
		_blitzstarsRepositoryMock!.GetTankHistoriesAsync(AccountId).Returns(histories);
		_accountsRepositoryMock!.GetTankStatisticsAsync(AccountId).Returns(statistics);
	}

	/// <summary>
	/// A time <paramref name="days"/> ago, rounded to whole seconds like the Unix timestamps of the APIs.
	/// </summary>
	private static DateTime DaysAgo(double days)
	{
		return DateTimeOffset.FromUnixTimeSeconds(Now.AddDays(-days).ToUnixTimeSeconds()).UtcDateTime;
	}

	private static BlitzstarsTankHistory History(long tankId, double daysAgo, int battles, string id, int? updateType = null, bool withTotals = true)
	{
		return new BlitzstarsTankHistory()
		{
			Id = id,
			TankId = tankId,
			AccountId = AccountId,
			LastBattleTime = DaysAgo(daysAgo),
			UpdateType = updateType,
			All = withTotals ? new BlitzstarsTankHistoryStatistics() { Battles = battles } : null
		};
	}

	private static WotbTankStatistics Statistics(long tankId, double daysAgo, int battles)
	{
		return new WotbTankStatistics()
		{
			TankId = tankId,
			AccountId = AccountId,
			LastBattleTime = DaysAgo(daysAgo),
			All = new WotbAccountStatisticsDetails() { Battles = battles }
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
