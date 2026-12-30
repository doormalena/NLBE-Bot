namespace WorldOfTanksBlitzApi.Models;

using System.Text.Json.Serialization;

/// <summary>
/// The numbers of teams of a tournament. Wargaming leaves a number empty (<c>null</c>) when it is not set.
/// </summary>
public class WotbTournamentTeams
{
	[JsonInclude, JsonPropertyName("confirmed")]
	public int? Confirmed
	{
		get; internal set;
	}

	[JsonInclude, JsonPropertyName("max")]
	public int? Max
	{
		get; internal set;
	}

	[JsonInclude, JsonPropertyName("min")]
	public int? Min
	{
		get; internal set;
	}

	[JsonInclude, JsonPropertyName("total")]
	public int? Total
	{
		get; internal set;
	}
}
