namespace WorldOfTanksBlitzApi.Models;

using System;
using System.Text.Json.Serialization;
using WorldOfTanksBlitzApi.Tools;

/// <summary>
/// A snapshot of the statistics of a player in one tank, as kept by Blitzstars (<c>tankhistories/for/{accountId}</c>).
/// Only the fields the bot uses are mapped. Dates are in UTC.
/// </summary>
public class BlitzstarsTankHistory
{
	[JsonInclude, JsonPropertyName("_id")]
	public string? Id
	{
		get; internal set;
	}

	[JsonInclude, JsonPropertyName("account_id")]
	public long AccountId
	{
		get; internal set;
	}

	[JsonInclude, JsonPropertyName("tank_id")]
	public long TankId
	{
		get; internal set;
	}

	[JsonInclude, JsonPropertyName("last_battle_time")]
	[JsonConverter(typeof(UnixTimestampConverter))]
	public DateTime LastBattleTime
	{
		get; internal set;
	}

	/// <summary>
	/// How Blitzstars recorded the snapshot; 30 marks a snapshot taken after a game update.
	/// </summary>
	[JsonInclude, JsonPropertyName("update_type")]
	public int? UpdateType
	{
		get; internal set;
	}

	[JsonInclude, JsonPropertyName("all")]
	public BlitzstarsTankHistoryStatistics? All
	{
		get; internal set;
	}
}
