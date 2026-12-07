namespace NLBE_Bot.Services;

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
								 IApiRequester apiRequester) : IBlitzstarsService
{
	internal const string TankHistoriesRequest = "Blitzstars tank histories";

	private readonly IAccountsRepository _accountsRepository = accountsRepository ?? throw new ArgumentNullException(nameof(accountsRepository));
	private readonly IApiRequester _apiRequester = apiRequester ?? throw new ArgumentNullException(nameof(apiRequester));

	public List<Tank> Filter90DaysStats(List<Tank> tankHistories)
	{
		List<Tank> list = [];
		foreach (Tank tankHistory in tankHistories)
		{
			DateTime dateTime = ConvertToDateTime(tankHistory.last_battle_time);
			TimeSpan diff = DateTime.Now - dateTime;
			if (diff.TotalDays < 91)
			{
				list.Add(tankHistory);
			}
		}
		return list.Distinct().ToList();
	}

	public List<Tank> Filter60DaysStats(List<Tank> tankHistories)
	{
		var list = new List<Tank>();
		foreach (var tankHistory in tankHistories)
		{
			var dateTime = ConvertToDateTime(tankHistory.last_battle_time);
			var diff = DateTime.Now - dateTime;
			if (diff.TotalDays < 61)
			{
				list.Add(tankHistory);
			}
		}
		return list.Distinct().ToList();
	}
	public List<Tank> Filter30DaysStats(List<Tank> tankHistories)
	{
		var list = new List<Tank>();
		foreach (var tankHistory in tankHistories)
		{
			var dateTime = ConvertToDateTime(tankHistory.last_battle_time);
			var diff = DateTime.Now - dateTime;
			if (diff.TotalDays < 31)
			{
				list.Add(tankHistory);
			}
		}
		return list.Distinct().ToList();
	}
	public List<TankHistory> Filter90DaysStats(List<TankHistory> tankHistories)
	{
		var list = new List<TankHistory>();
		foreach (var tankHistory in tankHistories)
		{
			var dateTime = ConvertToDateTime(tankHistory.last_battle_time);
			var diff = DateTime.Now - dateTime;
			if (diff.TotalDays < 91)
			{
				list.Add(tankHistory);
			}
		}
		return list.Distinct().ToList();
	}
	public List<TankHistory> Filter60DaysStats(List<TankHistory> tankHistories)
	{
		var list = new List<TankHistory>();
		foreach (var tankHistory in tankHistories)
		{
			var dateTime = ConvertToDateTime(tankHistory.last_battle_time);
			var diff = DateTime.Now - dateTime;
			if (diff.TotalDays < 61)
			{
				list.Add(tankHistory);
			}
		}
		return list.Distinct().ToList();
	}
	public List<TankHistory> Filter30DaysStats(List<TankHistory> tankHistories)
	{
		var list = new List<TankHistory>();
		foreach (var tankHistory in tankHistories)
		{
			var dateTime = ConvertToDateTime(tankHistory.last_battle_time);
			var diff = DateTime.Now - dateTime;
			if (diff.TotalDays < 31)
			{
				list.Add(tankHistory);
			}
		}
		return list.Distinct().ToList();
	}
	public DateTime ConvertToDateTime(long tankHistoryLastBattleTime)
	{
		DateTime aDatetime = new DateTime(1970, 1, 1).AddSeconds(tankHistoryLastBattleTime).ToUniversalTime();
		if (IsWinter(aDatetime))
		{
			aDatetime = aDatetime.AddHours(1.0);
		}

		return aDatetime;
	}
	private bool IsWinter(DateTime aDatetime)
	{
		DateTime dateTime1 = new(aDatetime.Year, 10, 1);
		List<DateTime> dateTimeList1 = [];
		for (int index = 0; index < 31; ++index)
		{
			if (dateTime1.DayOfWeek == DayOfWeek.Sunday)
			{
				dateTimeList1.Add(dateTime1);
			}

			dateTime1 = dateTime1.AddDays(1.0);
		}
		dateTime1 = dateTimeList1[dateTimeList1.Count - 1];
		DateTime dateTime2 = new(aDatetime.Year, 3, 1);
		List<DateTime> dateTimeList2 = [];
		for (int index = 0; index < 31; ++index)
		{
			if (dateTime2.DayOfWeek == DayOfWeek.Sunday)
			{
				dateTimeList2.Add(dateTime2);
			}

			dateTime2 = dateTime2.AddDays(1.0);
		}
		dateTime2 = dateTimeList2[dateTimeList2.Count - 1];
		return aDatetime >= dateTime1 || dateTime2 < aDatetime;
	}

	public Dictionary<int, PlayerTankAndTankHistory> Combine(List<Vehicle> vehicleOfPlayers, List<TankHistory> tankHistoryList)
	{
		var ptathList = new Dictionary<int, PlayerTankAndTankHistory>();
		foreach (var tankHistory in tankHistoryList)
		{
			if (!ptathList.Keys.Contains(tankHistory.tank_id))
			{
				var single = vehicleOfPlayers.Where(vop => vop.tank_id == tankHistory.tank_id);
				var x = tankHistoryList.Where(thl => thl.tank_id == tankHistory.tank_id);
				var ptath = new PlayerTankAndTankHistory()
				{
					PlayerTank = single.Count() > 0 ? single.ElementAt(0) : new Vehicle() { tank_id = x.ElementAt(0).tank_id, all = new All() },
					TnkHistoryList = x.ToList()
				};
				ptathList.Add(tankHistory.tank_id, ptath);
			}
		}
		return H(ptathList);
	}

	private static Dictionary<int, PlayerTankAndTankHistory> H(Dictionary<int, PlayerTankAndTankHistory> dict)
	{
		const long a = 1525392024000;
		var t = DateTimeNow() / 1E3 - 864E4;
		if (a / 1E3 > t - 864E3)
		{
			return dict;
		}
		foreach (var i in dict.Values)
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

	private static TankHistory N(int e, TankHistory[] a)
	{
		var t = DateTimeNow() / 1E3;
		var i = t - 24 * e * 60 * 60;
		var accumulated = t;
		TankHistory returnTankHistory = null;
		for (var index = 0; index < a.Length; index++)
		{
			if (a[index].last_battle_time > i && a[index].last_battle_time < accumulated)
			{
				if (index > 0 && a[index - 1] != null)
				{
					var e2 = a[index].last_battle_time - 86400;
					var l = a[index].last_battle_time - 604800;
					var n = 30 == a[index].update_type || 30 == a[index - 1].update_type;
					if (e2 > i && n || l > i)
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
			if (returnTankHistory == null)
			{
				returnTankHistory = new TankHistory()
				{
					last_battle_time = (long) t
				};
			}
		}
		return returnTankHistory;
	}
	public async Task<int> Get90DayBattles(long accountId)
	{
		var response = await _apiRequester.GetRequest(TankHistoriesRequest, "https://www.blitzstars.com/api/tankhistories/for/" + accountId);
		var tankHistories = JsonConvert.DeserializeObject<List<TankHistory>>(response);
		IReadOnlyList<WotbTankStatistics> tankStatistics = await _accountsRepository.GetTankStatisticsAsync(accountId);
		var combined = Combine([.. tankStatistics.Select(ToVehicle)], tankHistories);
		var dict = new Dictionary<int, TankHistory[]>();

		while (combined.Count > 0)
		{
			var firstValue = combined.First().Value;
			List<TankHistory> fullArray = [];
			fullArray.Add(new TankHistory(firstValue.PlayerTank));
			for (var i = 0; i < firstValue.TnkHistoryList.Count; i++)
			{
				fullArray.Add(firstValue.TnkHistoryList[i]);
			}
			// fullArray.Sort((e,a)=>e.last_battle_time > a.last_battle_time ? 1 : -1);
			fullArray = fullArray.OrderBy(x => x.last_battle_time).ThenByDescending(x => x._id).ToList();
			dict.Add(fullArray[0].tank_id, fullArray.ToArray());
			combined.Remove(firstValue.PlayerTank.tank_id);
		}

		var v = V(dict);
		v = v.OrderBy(x => x.Key).ToDictionary((keyItem) => keyItem.Key, (valueItem) => valueItem.Value);
		var battles30d = 0;
		var battles60d = 0;
		var battles90d = 0;
		var tankInfoList = new List<TankInfo>();
		var tankInfoList30 = new Dictionary<int, TankInfo>();
		var tankInfoList60 = new Dictionary<int, TankInfo>();
		var tankInfoList90 = new Dictionary<int, TankInfo>();
		foreach (var tankInfo in v.Values)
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
	private static Dictionary<int, TankInfo> V(Dictionary<int, TankHistory[]> e)
	{
		var t = new Dictionary<int, TankInfo>();
		foreach (var s in e)
		{
			t.Add(s.Key, R(s.Value));
		}
		return t;
	}
	private static TankInfo R(TankHistory[] e)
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
	private static TankHistory D(TankHistory e, TankHistory a)
	{
		if (e == null || e.tank_id == 0 || a == null || a.tank_id == 0)
		{
			return null;
		}

		var l = new TankHistory()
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
	private static long DateTimeNow()
	{
		// return DateTimeOffset.Now.ToUnixTimeMilliseconds();
		var datum = new DateTime(1970, 1, 1);
		return (long) DateTime.Now.Subtract(datum).TotalMilliseconds;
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
