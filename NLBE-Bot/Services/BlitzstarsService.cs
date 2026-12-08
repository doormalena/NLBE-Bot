namespace NLBE_Bot.Services;

using Microsoft.Extensions.Logging;
using Newtonsoft.Json;
using NLBE_Bot.Blitzstars;
using NLBE_Bot.Interfaces;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using WorldOfTanksBlitzApi.Interfaces;
using WorldOfTanksBlitzApi.Models;

internal class BlitzstarsService(IAccountsRepository accountsRepository,
								 IApiRequester apiRequester,
								 TimeProvider timeProvider,
								 ILogger<BlitzstarsService> logger) : IBlitzstarsService
{
	internal const string TankHistoriesRequest = "Blitzstars tank histories";
	private const string TankHistoriesUrl = "https://www.blitzstars.com/api/tankhistories/for/";

	private readonly IAccountsRepository _accountsRepository = accountsRepository ?? throw new ArgumentNullException(nameof(accountsRepository));
	private readonly IApiRequester _apiRequester = apiRequester ?? throw new ArgumentNullException(nameof(apiRequester));
	private readonly TimeProvider _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
	private readonly ILogger<BlitzstarsService> _logger = logger ?? throw new ArgumentNullException(nameof(logger));

	public Dictionary<int, PlayerTankAndTankHistory> Combine(List<Vehicle> vehicleOfPlayers, List<TankHistory> tankHistoryList)
	{
		Dictionary<int, PlayerTankAndTankHistory> ptathList = [];
		foreach (int tankId in tankHistoryList.Select(tankHistory => tankHistory.tank_id).Distinct())
		{
			PlayerTankAndTankHistory ptath = new()
			{
				PlayerTank = vehicleOfPlayers.FirstOrDefault(vop => vop.tank_id == tankId) ?? new Vehicle() { tank_id = tankId, all = new All() },
				TnkHistoryList = [.. tankHistoryList.Where(thl => thl.tank_id == tankId)]
			};
			ptathList.Add(tankId, ptath);
		}
		return H(ptathList);
	}

	private Dictionary<int, PlayerTankAndTankHistory> H(Dictionary<int, PlayerTankAndTankHistory> dict)
	{
		const long a = 1525392024000;
		double t = (DateTimeNow() / 1E3) - 864E4;
		if (a / 1E3 > t - 864E3)
		{
			return dict;
		}
		foreach (PlayerTankAndTankHistory i in dict.Values)
		{
			if (i.TnkHistoryList[0].last_battle_time > t + 864E3)
			{
				i.TnkHistoryList.Add(new TankHistory()
				{
					account_id = i.TnkHistoryList[0].account_id,
					last_battle_time = (long) Math.Round(i.TnkHistoryList[0].last_battle_time - 864E3),
					region = i.TnkHistoryList[0].region,
					tank_id = i.TnkHistoryList[0].tank_id,
					all = new All()
				});
				i.TnkHistoryList = i.TnkHistoryList.OrderBy(x => x.last_battle_time).ThenByDescending(x => x._id).ToList();
			}
		}
		return dict;
	}

	/// <summary>
	/// Finds the record the statistics of the last <paramref name="days"/> days start from.
	/// </summary>
	private TankHistory? N(int days, TankHistory[] histories)
	{
		double now = DateTimeNow() / 1E3;
		double periodStart = now - (24 * days * 60 * 60);
		TankHistory? returnTankHistory = null;
		for (int index = 0; index < histories.Length; index++)
		{
			bool inPeriod = histories[index].last_battle_time > periodStart && histories[index].last_battle_time < now;

			if (!inPeriod)
			{
				returnTankHistory ??= new TankHistory()
				{
					last_battle_time = (long) now
				};
			}
			else if (returnTankHistory == null || returnTankHistory.tank_id == 0)
			{
				returnTankHistory = histories[StartRecordIndex(histories, index, periodStart)];
			}
		}
		return returnTankHistory;
	}

	/// <summary>
	/// Uses the previous record as the start when the record at <paramref name="index"/> is more than a day (after an update) or a week into the period.
	/// </summary>
	private static int StartRecordIndex(TankHistory[] histories, int index, double periodStart)
	{
		if (index == 0)
		{
			return index;
		}

		long dayBefore = histories[index].last_battle_time - 86400;
		long weekBefore = histories[index].last_battle_time - 604800;
		bool updated = 30 == histories[index].update_type || 30 == histories[index - 1].update_type;
		return (dayBefore > periodStart && updated) || weekBefore > periodStart ? index - 1 : index;
	}

	public async Task<int> Get90DayBattles(long accountId)
	{
		string response = await _apiRequester.GetRequest(TankHistoriesRequest, TankHistoriesUrl + accountId);
		List<TankHistory>? tankHistories = JsonConvert.DeserializeObject<List<TankHistory>>(response);

		if (tankHistories == null)
		{
			// Blitzstars answers "null" for an account it doesn't track (yet).
			_logger.LogInformation("Blitzstars has no tank history for the account, so it has 0 battles in the last 90 days.");
			return 0;
		}

		IReadOnlyList<WotbTankStatistics> tankStatistics = await _accountsRepository.GetTankStatisticsAsync(accountId);
		Dictionary<int, PlayerTankAndTankHistory> combined = Combine([.. tankStatistics.Select(ToVehicle)], tankHistories);
		Dictionary<int, TankHistory[]> dict = combined.ToDictionary(
			pair => pair.Key,
			pair => pair.Value.TnkHistoryList
				.Prepend(new TankHistory(pair.Value.PlayerTank))
				.OrderBy(x => x.last_battle_time)
				.ThenByDescending(x => x._id)
				.ToArray());

		return V(dict).Values.Sum(tankInfo => tankInfo.Period90d?.all.battles ?? 0);
	}

	private Dictionary<int, TankInfo> V(Dictionary<int, TankHistory[]> e)
	{
		Dictionary<int, TankInfo> t = [];
		foreach (KeyValuePair<int, TankHistory[]> s in e)
		{
			t.Add(s.Key, R(s.Value));
		}
		return t;
	}
	private TankInfo R(TankHistory[] e)
	{
		return new TankInfo()
		{
			Live = e[e.Length - 1],
			Period30d = D(e[e.Length - 1], N(30, e)),
			Period60d = D(e[e.Length - 1], N(60, e)),
			Period90d = D(e[e.Length - 1], N(90, e)),
			History = e
		};
	}
	private static TankHistory? D(TankHistory e, TankHistory? a)
	{
		if (e == null || e.tank_id == 0 || a == null || a.tank_id == 0)
		{
			return null;
		}

		TankHistory l = new()
		{
			last_battle_time = e.last_battle_time,
			battle_life_time = e.battle_life_time - a.battle_life_time,
			tier = e.tier,
			tank_id = e.tank_id,
			all = new All(),
			start_record = a,
			end_record = e,
			start_date = a.last_battle_time,
			end_date = e.last_battle_time
		};
		l.all.spotted = e.all.spotted - a.all.spotted;
		l.all.hits = e.all.hits - a.all.hits;
		l.all.wins = e.all.wins - a.all.wins;
		l.all.win_and_survived = e.all.win_and_survived - a.all.win_and_survived;
		l.all.losses = e.all.losses - a.all.losses;
		l.all.capture_points = e.all.capture_points - a.all.capture_points;
		l.all.battles = e.all.battles - a.all.battles;
		l.all.damage_dealt = e.all.damage_dealt - a.all.damage_dealt;
		l.all.damage_received = e.all.damage_received - a.all.damage_received;
		l.all.shots = e.all.shots - a.all.shots;
		l.all.xp = e.all.xp - a.all.xp;
		l.all.survived_battles = e.all.survived_battles - a.all.survived_battles;
		l.all.frags = e.all.frags - a.all.frags;
		l.all.frags8p = e.all.frags8p - a.all.frags8p;
		l.all.dropped_capture_points = e.all.dropped_capture_points - a.all.dropped_capture_points;
		return l;
	}
	/// <summary>
	/// The current time in Unix milliseconds. Blitzstars and WotB timestamps are UTC, so this must be too.
	/// </summary>
	private long DateTimeNow()
	{
		return _timeProvider.GetUtcNow().ToUnixTimeMilliseconds();
	}

	/// <summary>
	/// Converts the WotB tank statistics to the Blitzstars vehicle model used by the 90-day calculation.
	/// </summary>
	internal static Vehicle ToVehicle(WotbTankStatistics statistics)
	{
		WotbAccountStatisticsDetails? all = statistics.All;

		return new Vehicle
		{
			tank_id = (int) statistics.TankId,
			account_id = (int) statistics.AccountId,
			last_battle_time = ToUnixTime(statistics.LastBattleTime),
			in_garage_updated = ToUnixTime(statistics.InGarageUpdated),
			in_garage = statistics.InGarage?.ToString().ToLowerInvariant(),
			battle_life_time = (int) statistics.BattleLifeTime,
			max_xp = statistics.MaxXp,
			max_frags = statistics.MaxFrags,
			mark_of_mastery = statistics.MarkOfMastery,
			all = all == null ? new All() : new All
			{
				spotted = all.Spotted,
				hits = all.Hits,
				frags = all.Frags,
				max_xp = all.MaxXp,
				wins = all.Wins,
				losses = all.Losses,
				capture_points = all.CapturePoints,
				battles = all.Battles,
				damage_dealt = all.DamageDealt,
				damage_received = all.DamageReceived,
				max_frags = all.MaxFrags,
				shots = all.Shots,
				frags8p = all.Frags8p,
				xp = all.Xp,
				win_and_survived = all.WinAndSurvived,
				survived_battles = all.SurvivedBattles,
				dropped_capture_points = all.DroppedCapturePoints
			}
		};
	}

	private static int ToUnixTime(DateTime? dateTime)
	{
		return dateTime.HasValue ? (int) new DateTimeOffset(dateTime.Value, TimeSpan.Zero).ToUnixTimeSeconds() : 0;
	}
}
