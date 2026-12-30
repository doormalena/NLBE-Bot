namespace WorldOfTanksBlitzApi.Models;

using System.Text.Json.Serialization;

public class WotbAccountStatistics
{
	[JsonInclude, JsonPropertyName("all")]
	public WotbAccountStatisticsDetails All
	{
		get; internal set;
	} = new();

	[JsonInclude, JsonPropertyName("clan")]
	public WotbAccountStatisticsDetails Clan
	{
		get; internal set;
	} = new();

	[JsonInclude, JsonPropertyName("rating")]
	public WotbAccountStatisticsRating Rating
	{
		get; internal set;
	} = new();

	/// <summary>
	/// The regular and the rating battles together, as the game counts them in the profile of a player.
	/// </summary>
	public int TotalBattles => (All?.Battles ?? 0) + (Rating?.Battles ?? 0);
}
