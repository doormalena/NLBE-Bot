namespace WorldOfTanksBlitzApi.Models;

using System;
using System.Text.Json.Serialization;
using WorldOfTanksBlitzApi.Tools;

public class WotbAccountInfo : WotbAccountListItem
{
	[JsonInclude, JsonPropertyName("created_at")]
	[JsonConverter(typeof(UnixTimestampConverter))]
	public DateTime? CreatedAt
	{
		get; internal set;
	}

	[JsonInclude, JsonPropertyName("last_battle_time")]
	[JsonConverter(typeof(UnixTimestampConverter))]
	public DateTime? LastBattleTime
	{
		get; internal set;
	}

	[JsonInclude, JsonPropertyName("updated_at")]
	[JsonConverter(typeof(UnixTimestampConverter))]
	public DateTime? UpdatedAt
	{
		get; internal set;
	}

	[JsonInclude, JsonPropertyName("statistics")]
	public WotbAccountStatistics Statistics
	{
		get; internal set;
	} = new();

	/// <summary>
	/// The address of the picture Blitzstars makes of the statistics of the player, not of their page.
	/// </summary>
	public string BlitzStars => AccountId > 0 ? $"https://www.blitzstars.com/sigs/{AccountId}" : string.Empty;
}
