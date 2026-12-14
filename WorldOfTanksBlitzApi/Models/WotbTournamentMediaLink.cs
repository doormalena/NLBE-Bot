namespace WorldOfTanksBlitzApi.Models;

using System.Text.Json.Serialization;

public class WotbTournamentMediaLink
{
	[JsonInclude, JsonPropertyName("id")]
	public string? Id
	{
		get; internal set;
	}

	[JsonInclude, JsonPropertyName("image")]
	public string? Image
	{
		get; internal set;
	}

	[JsonInclude, JsonPropertyName("kind")]
	public string? Kind
	{
		get; internal set;
	}

	[JsonInclude, JsonPropertyName("url")]
	public string? Url
	{
		get; internal set;
	}
}
