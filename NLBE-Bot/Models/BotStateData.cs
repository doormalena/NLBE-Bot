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

	public string? LastReportedDeploymentId
	{
		get; set;
	}

	public string? PendingScriptsWarningDeploymentId
	{
		get; set;
	}

	public string? ReportedHofTierProblems
	{
		get; set;
	}

	public DateTimeOffset? LastMissedUploadsCheck
	{
		get; set;
	}

	public DateTimeOffset? LastMissedReplayResultsCheck
	{
		get; set;
	}

	public List<ulong> MembersWaitingForModerator
	{
		get; set;
	} = [];

	/// <summary>
	/// When the registration of each member who has not finished it started, by member ID.
	/// </summary>
	public Dictionary<ulong, DateTimeOffset> RegistrationsStarted
	{
		get; set;
	} = [];

	/// <summary>
	/// How long the nickname of each member has matched no WoTB player, by member ID.
	/// </summary>
	public Dictionary<ulong, NicknameProblem> NicknameProblems
	{
		get; set;
	} = [];

	/// <summary>
	/// When each member was last seen online, by member ID; recorded since <see cref="LastOnlineRecordedSince"/>.
	/// </summary>
	public Dictionary<ulong, DateTimeOffset> LastOnline
	{
		get; set;
	} = [];

	public DateTimeOffset? LastOnlineRecordedSince
	{
		get; set;
	}

	/// <summary>
	/// The open requests in the Deputies channel to confirm a member, by message ID.
	/// </summary>
	public Dictionary<ulong, ClanRoleRequest> ClanRoleRequests
	{
		get; set;
	} = [];

	/// <summary>
	/// The tag of the clan whose role a deputy refused, by member ID.
	/// </summary>
	public Dictionary<ulong, string> RefusedClanRoles
	{
		get; set;
	} = [];
}
