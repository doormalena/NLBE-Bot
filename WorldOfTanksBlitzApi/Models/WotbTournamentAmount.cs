namespace WorldOfTanksBlitzApi.Models;

using System.Text.Json.Serialization;

/// <summary>
/// An amount with its currency, used for a tournament's award, fee and winner award.
/// </summary>
public class WotbTournamentAmount
{
	[JsonInclude, JsonPropertyName("amount")]
	public int? Amount
	{
		get; internal set;
	}

	[JsonInclude, JsonPropertyName("currency")]
	public string? Currency
	{
		get; internal set;
	}
}
