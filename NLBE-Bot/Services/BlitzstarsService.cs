namespace NLBE_Bot.Services;

using Microsoft.Extensions.Logging;
using NLBE_Bot.Interfaces;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using WorldOfTanksBlitzApi.Interfaces;
using WorldOfTanksBlitzApi.Models;

/// <summary>
/// Calculates the battles of a player in the last 90 days the way Blitzstars does: per tank, the difference between
/// the current statistics and the snapshot Blitzstars took at the start of the period.
/// </summary>
internal class BlitzstarsService(IAccountsRepository accountsRepository,
								 IBlitzstarsRepository blitzstarsRepository,
								 TimeProvider timeProvider,
								 ILogger<BlitzstarsService> logger) : IBlitzstarsService
{
	private const int PeriodInDays = 90;

	/// <summary>
	/// The <see cref="BlitzstarsTankHistory.UpdateType"/> of a snapshot taken after a game update.
	/// </summary>
	private const int SnapshotAfterUpdate = 30;

	/// <summary>
	/// A tank Blitzstars started to track within the period counts from zero battles this long before its first snapshot.
	/// </summary>
	private static readonly TimeSpan FirstSnapshotLead = TimeSpan.FromDays(10);

	private readonly IAccountsRepository _accountsRepository = accountsRepository ?? throw new ArgumentNullException(nameof(accountsRepository));
	private readonly IBlitzstarsRepository _blitzstarsRepository = blitzstarsRepository ?? throw new ArgumentNullException(nameof(blitzstarsRepository));
	private readonly TimeProvider _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
	private readonly ILogger<BlitzstarsService> _logger = logger ?? throw new ArgumentNullException(nameof(logger));

	public async Task<int> Get90DayBattles(long accountId)
	{
		IReadOnlyList<BlitzstarsTankHistory>? histories = await _blitzstarsRepository.GetTankHistoriesAsync(accountId);

		if (histories == null)
		{
			_logger.LogInformation("Blitzstars has no tank history for account {AccountId}, so it has 0 battles in the last 90 days.", accountId);
			return 0;
		}

		IReadOnlyList<WotbTankStatistics> tankStatistics = await _accountsRepository.GetTankStatisticsAsync(accountId);

		// Blitzstars and WotB timestamps are UTC, so the period must be measured in UTC too.
		DateTime now = _timeProvider.GetUtcNow().UtcDateTime;
		DateTime periodStart = now.AddDays(-PeriodInDays);

		// Tanks without a Blitzstars history are ignored.
		return histories
			.GroupBy(history => history.TankId)
			.Sum(tank => GetBattlesInPeriod(GetSnapshots([.. tank], tankStatistics, periodStart), now, periodStart));
	}

	/// <summary>
	/// The snapshots of one tank, oldest first, ending with its current statistics.
	/// </summary>
	private static TankSnapshot[] GetSnapshots(List<BlitzstarsTankHistory> histories, IReadOnlyList<WotbTankStatistics> tankStatistics, DateTime periodStart)
	{
		long tankId = histories[0].TankId;
		List<TankSnapshot> snapshots = [.. histories.Select(history => new TankSnapshot(history.LastBattleTime, history.All?.Battles ?? 0, history.Id, history.UpdateType))];

		// Blitzstars returns the snapshots oldest first, so this is the first one it took.
		if (histories[0].LastBattleTime > periodStart)
		{
			snapshots.Add(new TankSnapshot(histories[0].LastBattleTime - FirstSnapshotLead, 0));
		}

		// A tank missing from the WotB statistics gets an empty snapshot at the Unix epoch, so its latest Blitzstars snapshot counts as current.
		WotbTankStatistics? current = tankStatistics.FirstOrDefault(statistics => statistics.TankId == tankId);
		snapshots.Add(new TankSnapshot(current?.LastBattleTime ?? DateTime.UnixEpoch, current?.All?.Battles ?? 0));

		return [.. snapshots.OrderBy(snapshot => snapshot.LastBattleTime).ThenByDescending(snapshot => snapshot.Id, StringComparer.Ordinal)];
	}

	private static int GetBattlesInPeriod(TankSnapshot[] snapshots, DateTime now, DateTime periodStart)
	{
		int first = Array.FindIndex(snapshots, snapshot => snapshot.LastBattleTime > periodStart && snapshot.LastBattleTime < now);

		// A tank without snapshots in the period wasn't played in it.
		return first < 0 ? 0 : snapshots[^1].Battles - snapshots[StartSnapshotIndex(snapshots, first, periodStart)].Battles;
	}

	/// <summary>
	/// Uses the previous snapshot as the start when the first snapshot in the period is more than a day (after a game
	/// update) or a week into the period.
	/// </summary>
	private static int StartSnapshotIndex(TankSnapshot[] snapshots, int first, DateTime periodStart)
	{
		if (first == 0)
		{
			return first;
		}

		DateTime lastBattleTime = snapshots[first].LastBattleTime;
		bool afterUpdate = snapshots[first].UpdateType == SnapshotAfterUpdate || snapshots[first - 1].UpdateType == SnapshotAfterUpdate;
		bool moreThanADayIn = lastBattleTime.AddDays(-1) > periodStart;
		bool moreThanAWeekIn = lastBattleTime.AddDays(-7) > periodStart;

		return (moreThanADayIn && afterUpdate) || moreThanAWeekIn ? first - 1 : first;
	}

	private sealed record TankSnapshot(DateTime LastBattleTime, int Battles, string? Id = null, int? UpdateType = null);
}
