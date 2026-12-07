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

	private readonly IAccountsRepository _accountsRepository = accountsRepository ?? throw new ArgumentNullException(nameof(accountsRepository));
	private readonly IApiRequester _apiRequester = apiRequester ?? throw new ArgumentNullException(nameof(apiRequester));
	private readonly TimeProvider _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
	private readonly ILogger<BlitzstarsService> _logger = logger ?? throw new ArgumentNullException(nameof(logger));

	public Dictionary<int, PlayerTankAndTankHistory> Combine(List<Vehicle> vehicleOfPlayers, List<TankHistory> tankHistoryList)
	{
		Dictionary<int, PlayerTankAndTankHistory> ptathList = [];
		foreach (TankHistory tankHistory in tankHistoryList)
		{
			if (!ptathList.Keys.Contains(tankHistory.tank_id))
			{
				IEnumerable<Vehicle> single = vehicleOfPlayers.Where(vop => vop.tank_id == tankHistory.tank_id);
				IEnumerable<TankHistory> x = tankHistoryList.Where(thl => thl.tank_id == tankHistory.tank_id);
				PlayerTankAndTankHistory ptath = new()
				{
					PlayerTank = single.Count() > 0 ? single.ElementAt(0) : new Vehicle() { tank_id = x.ElementAt(0).tank_id, all = new All() },
					TnkHistoryList = x.ToList()
				};
				ptathList.Add(tankHistory.tank_id, ptath);
			}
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

	private TankHistory? N(int e, TankHistory[] a)
	{
		double t = DateTimeNow() / 1E3;
		double i = t - (24 * e * 60 * 60);
		double accumulated = t;
		TankHistory? returnTankHistory = null;
		for (int index = 0; index < a.Length; index++)
		{
			if (a[index].last_battle_time > i && a[index].last_battle_time < accumulated)
			{
				if (index > 0 && a[index - 1] != null)
				{
					long e2 = a[index].last_battle_time - 86400;
					long l = a[index].last_battle_time - 604800;
					bool n = 30 == a[index].update_type || 30 == a[index - 1].update_type;
					if ((e2 > i && n) || l > i)
					{
						if (returnTankHistory == null || returnTankHistory.tank_id == 0)
						{
							returnTankHistory = a[index - 1];
						}
						continue;
					}
				}
				if (returnTankHistory == null || returnTankHistory.tank_id == 0)
				{
					returnTankHistory = a[index];
				}
				continue;
			}
			returnTankHistory ??= new TankHistory()
			{
				last_battle_time = (long) t
			};
		}
		return returnTankHistory;
	}
	public async Task<int> Get90DayBattles(long accountId)
	{
		string response = await _apiRequester.GetRequest(TankHistoriesRequest, "https://www.blitzstars.com/api/tankhistories/for/" + accountId);
		List<TankHistory>? tankHistories = JsonConvert.DeserializeObject<List<TankHistory>>(response);

		if (tankHistories == null)
		{
			// Blitzstars answers "null" for an account it doesn't track (yet).
			_logger.LogInformation("Blitzstars has no tank history for the account, so it has 0 battles in the last 90 days.");
			return 0;
		}

		IReadOnlyList<WotbTankStatistics> tankStatistics = await _accountsRepository.GetTankStatisticsAsync(accountId);
		Dictionary<int, PlayerTankAndTankHistory> combined = Combine([.. tankStatistics.Select(ToVehicle)], tankHistories);
		Dictionary<int, TankHistory[]> dict = [];

		while (combined.Count > 0)
		{
			PlayerTankAndTankHistory firstValue = combined.First().Value;
			List<TankHistory> fullArray = [];
			fullArray.Add(new TankHistory(firstValue.PlayerTank));
			for (int i = 0; i < firstValue.TnkHistoryList.Count; i++)
			{
				fullArray.Add(firstValue.TnkHistoryList[i]);
			}
			// fullArray.Sort((e,a)=>e.last_battle_time > a.last_battle_time ? 1 : -1);
			fullArray = fullArray.OrderBy(x => x.last_battle_time).ThenByDescending(x => x._id).ToList();
			dict.Add(fullArray[0].tank_id, fullArray.ToArray());
			combined.Remove(firstValue.PlayerTank.tank_id);
		}

		Dictionary<int, TankInfo> v = V(dict);
		v = v.OrderBy(x => x.Key).ToDictionary((keyItem) => keyItem.Key, (valueItem) => valueItem.Value);
		int battles30d = 0;
		int battles60d = 0;
		int battles90d = 0;
		List<TankInfo> tankInfoList = [];
		Dictionary<int, TankInfo> tankInfoList30 = [];
		Dictionary<int, TankInfo> tankInfoList60 = [];
		Dictionary<int, TankInfo> tankInfoList90 = [];
		foreach (TankInfo tankInfo in v.Values)
		{
			bool added = false;
			if (tankInfo.Period30d != null)
			{
				battles30d += tankInfo.Period30d.all.battles;
				tankInfoList.Add(tankInfo);
				tankInfoList30.Add(tankInfo.Live.tank_id, tankInfo);
				added = true;
			}
			if (tankInfo.Period60d != null)
			{
				battles60d += tankInfo.Period60d.all.battles;
				tankInfoList60.Add(tankInfo.Live.tank_id, tankInfo);
				if (!added)
				{
					tankInfoList.Add(tankInfo);
					added = true;
				}
			}
			if (tankInfo.Period90d != null)
			{
				battles90d += tankInfo.Period90d.all.battles;
				tankInfoList90.Add(tankInfo.Live.tank_id, tankInfo);
				if (!added)
				{
					tankInfoList.Add(tankInfo);
				}
			}
		}
		return battles90d;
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
			in_garage = statistics.InGarage?.ToString().ToLowerInvariant()!,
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
