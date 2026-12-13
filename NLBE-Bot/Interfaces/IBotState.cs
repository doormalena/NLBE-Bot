namespace NLBE_Bot.Interfaces;

using NLBE_Bot.Models;
using System;
using System.Collections.Generic;

internal interface IBotState
{
	public bool IgnoreCommands
	{
		get; set;
	}

	public bool IgnoreEvents
	{
		get; set;
	}

	public WeeklyEventWinner? WeeklyEventWinner
	{
		get; set;
	}

	public DateTime? LasTimeServerNicknamesWereVerified
	{
		get; set;
	}

	public DateTime? LastWeeklyWinnerAnnouncement
	{
		get; set;
	}

	/// <summary>
	/// When the mastery replays channel was last checked for uploads the bot missed; <c>null</c> before the first check.
	/// </summary>
	public DateTimeOffset? LastMissedUploadsCheck
	{
		get; set;
	}

	/// <summary>
	/// The members whose registration stopped after too many attempts; a moderator helps them, so the bot does not ask them again.
	/// </summary>
	/// <returns>A copy of the list, so it can be enumerated while it changes.</returns>
	public IReadOnlyCollection<ulong> GetMembersWaitingForModerator();

	public void SetWaitingForModerator(ulong memberId, bool isWaiting);
}
