namespace WorldOfTanksBlitzApi.Models;

using System;
using System.Text.Json.Serialization;
using WorldOfTanksBlitzApi.Tools;

/// <summary>
/// The statistics of a player in one tank, as returned by <c>tanks/stats/</c>. Dates are in UTC.
/// </summary>
public class WotbTankStatistics
{
	[JsonInclude, JsonPropertyName("tank_id")]
	public long TankId
	{
		get; internal set;
	}

	[JsonInclude, JsonPropertyName("account_id")]
	public long AccountId
	{
		get; internal set;
	}

	[JsonInclude, JsonPropertyName("last_battle_time")]
	[JsonConverter(typeof(UnixTimestampConverter))]
	public DateTime? LastBattleTime
	{
		get; internal set;
	}

	/// <summary>
	/// The time spent in battle, in seconds.
	/// </summary>
	[JsonInclude, JsonPropertyName("battle_life_time")]
	public long BattleLifeTime
	{
		get; internal set;
	}

	[JsonInclude, JsonPropertyName("max_xp")]
	public int MaxXp
	{
		get; internal set;
	}

	[JsonInclude, JsonPropertyName("max_frags")]
	public int MaxFrags
	{
		get; internal set;
	}

	[JsonInclude, JsonPropertyName("mark_of_mastery")]
	public int MarkOfMastery
	{
		get; internal set;
	}

	[JsonInclude, JsonPropertyName("in_garage")]
	public bool? InGarage
	{
		get; internal set;
	}

	[JsonInclude, JsonPropertyName("in_garage_updated")]
	[JsonConverter(typeof(UnixTimestampConverter))]
	public DateTime? InGarageUpdated
	{
		get; internal set;
	}

	[JsonInclude, JsonPropertyName("all")]
	public WotbAccountStatisticsDetails? All
	{
		get; internal set;
	}
}
