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
	/// When the winner was asked to choose a tank, in UTC. A value that is not marked as UTC (as saved by older versions, in local time) is converted from local time.
	/// </summary>
	public DateTime LastEventDate
	{
		get => _lastEventDate;
		set => _lastEventDate = value.Kind == DateTimeKind.Utc ? value : DateTime.SpecifyKind(value, DateTimeKind.Local).ToUniversalTime();
	}
}
