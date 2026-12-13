namespace NLBE_Bot.Models;

using System;
using System.Collections.Generic;

internal class BotStateData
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

	public DateTimeOffset? LastMissedUploadsCheck
	{
		get; set;
	}

	public List<ulong> MembersWaitingForModerator
	{
		get; set;
	} = [];
}
