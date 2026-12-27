namespace NLBE_Bot.Models;

using System;

internal class WeeklyEventWinner
{
	private DateTime _lastEventDate;

	public ulong UserId
	{
		get; set;
	}

	/// <summary>
	/// The winner's in-game player name, as in the weekly event; null when a moderator took over the choice, or in a state saved by older versions.
	/// </summary>
	public string? PlayerName
	{
		get; set;
	}

	/// <summary>
	/// The winner's clan tag when they won, without brackets; null or empty without a clan, or in a state saved by older versions.
	/// </summary>
	public string? ClanTag
	{
		get; set;
	}

	/// <summary>
	/// Whether a moderator took over the choice with <c>nlbe weekly</c>, instead of the winner being asked; it decides how the new event is announced.
	/// </summary>
	public bool AskedByModerator
	{
		get; set;
	}

	/// <summary>
	/// When the winner was asked to choose a tank, in UTC. A value that is not marked as UTC (as saved by older versions, in local time) is converted from local time.
	/// </summary>
	public DateTime LastEventDate
	{
		get => _lastEventDate;
		set => _lastEventDate = value.Kind == DateTimeKind.Utc ? value : DateTime.SpecifyKind(value, DateTimeKind.Local).ToUniversalTime();
	}
}
