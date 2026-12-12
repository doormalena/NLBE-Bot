namespace WorldOfTanksBlitzApi.Models;

using System;
using System.Text.Json.Serialization;
using WorldOfTanksBlitzApi.Tools;

/// <summary>
/// A tournament as returned by <c>tournaments/list/</c>. Dates are in UTC.
/// </summary>
public class WotbTournament
{
	[JsonInclude, JsonPropertyName("tournament_id")]
	public long TournamentId
	{
		get; internal set;
	}

	[JsonInclude, JsonPropertyName("title")]
	public string Title
	{
		get; internal set;
	} = string.Empty;

	[JsonInclude, JsonPropertyName("description")]
	public string? Description
	{
		get; internal set;
	}

	[JsonInclude, JsonPropertyName("status")]
	public string Status
	{
		get; internal set;
	} = string.Empty;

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

	[JsonInclude, JsonPropertyName("matches_start_at")]
	[JsonConverter(typeof(UnixTimestampConverter))]
	public DateTime? MatchesStartAt
	{
		get; internal set;
	}

	[JsonInclude, JsonPropertyName("registration_start_at")]
	[JsonConverter(typeof(UnixTimestampConverter))]
	public DateTime? RegistrationStartAt
	{
		get; internal set;
	}

	[JsonInclude, JsonPropertyName("registration_end_at")]
	[JsonConverter(typeof(UnixTimestampConverter))]
	public DateTime? RegistrationEndAt
	{
		get; internal set;
	}

	[JsonInclude, JsonPropertyName("award")]
	public WotbTournamentAmount? Award
	{
		get; internal set;
	}

	[JsonInclude, JsonPropertyName("fee")]
	public WotbTournamentAmount? Fee
	{
		get; internal set;
	}

	[JsonInclude, JsonPropertyName("winner_award")]
	public WotbTournamentAmount? WinnerAward
	{
		get; internal set;
	}

	[JsonInclude, JsonPropertyName("logo")]
	public WotbTournamentLogo? Logo
	{
		get; internal set;
	}
}
