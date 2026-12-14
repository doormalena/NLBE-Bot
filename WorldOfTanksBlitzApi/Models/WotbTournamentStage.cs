namespace WorldOfTanksBlitzApi.Models;

using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using WorldOfTanksBlitzApi.Tools;

/// <summary>
/// A stage of a tournament as returned by <c>tournaments/stages/</c>. Dates are in UTC.
/// </summary>
public class WotbTournamentStage
{
	[JsonInclude, JsonPropertyName("stage_id")]
	public long StageId
	{
		get; internal set;
	}

	[JsonInclude, JsonPropertyName("tournament_id")]
	public long TournamentId
	{
		get; internal set;
	}

	[JsonInclude, JsonPropertyName("title")]
	public string? Title
	{
		get; internal set;
	}

	[JsonInclude, JsonPropertyName("description")]
	public string? Description
	{
		get; internal set;
	}

	/// <summary>
	/// The bracket type: <c>RR</c> (round robin), <c>SE</c> (single elimination) or <c>DE</c> (double elimination).
	/// </summary>
	[JsonInclude, JsonPropertyName("type")]
	public string? Type
	{
		get; internal set;
	}

	[JsonInclude, JsonPropertyName("state")]
	public string? State
	{
		get; internal set;
	}

	[JsonInclude, JsonPropertyName("min_tier")]
	public int MinTier
	{
		get; internal set;
	}

	[JsonInclude, JsonPropertyName("max_tier")]
	public int MaxTier
	{
		get; internal set;
	}

	[JsonInclude, JsonPropertyName("battle_limit")]
	public int BattleLimit
	{
		get; internal set;
	}

	[JsonInclude, JsonPropertyName("victory_limit")]
	public int VictoryLimit
	{
		get; internal set;
	}

	[JsonInclude, JsonPropertyName("groups_count")]
	public int GroupsCount
	{
		get; internal set;
	}

	[JsonInclude, JsonPropertyName("rounds_count")]
	public int RoundsCount
	{
		get; internal set;
	}

	[JsonInclude, JsonPropertyName("rounds")]
	public List<int> Rounds
	{
		get; internal set;
	} = [];

	[JsonInclude, JsonPropertyName("start_at")]
	[JsonConverter(typeof(UnixTimestampConverter))]
	public DateTime? StartAt
	{
		get; internal set;
	}

	[JsonInclude, JsonPropertyName("end_at")]
	[JsonConverter(typeof(UnixTimestampConverter))]
	public DateTime? EndAt
	{
		get; internal set;
	}
}
