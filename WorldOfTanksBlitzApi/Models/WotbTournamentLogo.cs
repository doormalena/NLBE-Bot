namespace WorldOfTanksBlitzApi.Models;

using System.Text.Json.Serialization;

public class WotbTournamentLogo
{
	[JsonInclude, JsonPropertyName("original")]
	public string? Original
	{
		get; internal set;
	}

	[JsonInclude, JsonPropertyName("preview")]
	public string? Preview
	{
		get; internal set;
	}
}
