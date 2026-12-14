namespace WorldOfTanksBlitzApi.Models;

using System.Text.Json.Serialization;

public class WotbTournamentTeams
{
	[JsonInclude, JsonPropertyName("confirmed")]
	public int Confirmed
	{
		get; internal set;
	}

	[JsonInclude, JsonPropertyName("max")]
	public int Max
	{
		get; internal set;
	}

	[JsonInclude, JsonPropertyName("min")]
	public int Min
	{
		get; internal set;
	}

	[JsonInclude, JsonPropertyName("total")]
	public int Total
	{
		get; internal set;
	}
}
