namespace WorldOfTanksBlitzApi.Models;

using System.Collections.Generic;
using System.Text.Json.Serialization;
using WorldOfTanksBlitzApi.Tools;

/// <summary>
/// The details of a tournament as returned by <c>tournaments/info/</c>, with its stages from <c>tournaments/stages/</c>.
/// </summary>
public class WotbTournamentInfo : WotbTournament
{
	[JsonInclude, JsonPropertyName("rules")]
	public string? Rules
	{
		get; internal set;
	}

	[JsonInclude, JsonPropertyName("other_rules")]
	public string? OtherRules
	{
		get; internal set;
	}

	[JsonInclude, JsonPropertyName("prize_description")]
	public string? PrizeDescription
	{
		get; internal set;
	}

	[JsonInclude, JsonPropertyName("min_players_count")]
	public int? MinPlayersCount
	{
		get; internal set;
	}

	[JsonInclude, JsonPropertyName("max_players_count")]
	public int? MaxPlayersCount
	{
		get; internal set;
	}

	[JsonInclude, JsonPropertyName("teams")]
	public WotbTournamentTeams? Teams
	{
		get; internal set;
	}

	[JsonInclude, JsonPropertyName("media_links")]
	[JsonConverter(typeof(SingleOrArrayConverter<WotbTournamentMediaLink>))]
	public List<WotbTournamentMediaLink> MediaLinks
	{
		get; internal set;
	} = [];

	/// <summary>
	/// The stages of the tournament; loaded separately from <c>tournaments/stages/</c>.
	/// </summary>
	[JsonIgnore]
	public List<WotbTournamentStage> Stages
	{
		get; internal set;
	} = [];
}
