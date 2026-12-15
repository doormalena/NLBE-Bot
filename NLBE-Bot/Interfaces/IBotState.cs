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
	/// The ID of the last deployment (<c>deploy-status.json</c>) reported in Bot Test, so a deployment is reported once, also after a restart.
	/// </summary>
	public string? LastReportedDeploymentId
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

	/// <summary>
	/// When the registration of a member who has not finished it started, so that after a restart the bot neither asks them again
	/// nor gives them a new deadline; <c>null</c> when the bot did not start a registration for them.
	/// </summary>
	public DateTimeOffset? GetRegistrationStarted(ulong memberId);

	/// <returns>A copy of the IDs of the members whose registration started and has not finished.</returns>
	public IReadOnlyCollection<ulong> GetMembersRegistering();

	/// <param name="started">When the registration started; <c>null</c> when it finished or stopped.</param>
	public void SetRegistrationStarted(ulong memberId, DateTimeOffset? started);
}
