namespace WorldOfTanksBlitzApi.Models;

using System.Text.Json.Serialization;

/// <summary>
/// The totals of a <see cref="BlitzstarsTankHistory"/> snapshot. Only the fields the bot uses are mapped.
/// </summary>
public class BlitzstarsTankHistoryStatistics
{
	[JsonInclude, JsonPropertyName("battles")]
	public int Battles
	{
		get; internal set;
	}
}
