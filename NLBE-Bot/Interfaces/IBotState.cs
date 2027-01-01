namespace NLBE_Bot.Interfaces;

using NLBE_Bot.Models;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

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
	/// The ID of the last deployment (<c>deploy-status.json</c>) reported in Bot Notifications, so a deployment is reported once, also after a restart.
	/// </summary>
	public string? LastReportedDeploymentId
	{
		get; set;
	}

	/// <summary>
	/// The ID of the deployment for which the warning about outdated deployment scripts still has to be posted in Bot Notifications;
	/// <c>null</c> when there is none. Set when the deployment is reported, so the warning also survives a restart.
	/// </summary>
	public string? PendingScriptsWarningDeploymentId
	{
		get; set;
	}

	/// <summary>
	/// Identifies the problems of the daily tier check of the Hall of Fame that were reported in Bot Notifications and still exist;
	/// <c>null</c> when there are none. So a problem is reported once, also after a restart, and again when it changed.
	/// </summary>
	public string? ReportedHofTierProblems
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
	/// When the replays outside the Hall of Fame were last checked for ones the bot missed; <c>null</c> when never (or in a state saved by older versions).
	/// </summary>
	public DateTimeOffset? LastMissedReplayResultsCheck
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

	/// <returns>How long the nickname of the member has matched no WoTB player; <c>null</c> when it matches.</returns>
	public NicknameProblem? GetNicknameProblem(ulong memberId);

	/// <returns>A copy of the IDs of the members whose nickname matches no WoTB player.</returns>
	public IReadOnlyCollection<ulong> GetMembersWithNicknameProblem();

	/// <param name="problem">The problem; <c>null</c> when the nickname matches again.</param>
	public void SetNicknameProblem(ulong memberId, NicknameProblem? problem);

	/// <summary>
	/// Since when the bot records when members are online (<see cref="SetLastOnline"/>); <c>null</c> before the first record.
	/// </summary>
	public DateTimeOffset? LastOnlineRecordedSince
	{
		get;
	}

	/// <returns>When the member was last seen online (online, idle or do not disturb); <c>null</c> when not since <see cref="LastOnlineRecordedSince"/>.</returns>
	public DateTimeOffset? GetLastOnline(ulong memberId);

	/// <summary>
	/// Records that the member was online at <paramref name="time"/>. Presence updates come often, so this saves the state at
	/// most every few minutes; <see cref="SaveAsync"/> on shutdown saves the rest.
	/// </summary>
	public void SetLastOnline(ulong memberId, DateTimeOffset time);

	/// <summary>
	/// Forgets what the bot keeps about a member who left: when they were last online, their nickname problem, and a refused clan role.
	/// </summary>
	public void ForgetMember(ulong memberId);

	/// <returns>The open request to confirm a member that is in this message in the Deputies channel; <c>null</c> when there is none (any more).</returns>
	public ClanRoleRequest? GetClanRoleRequest(ulong messageId);

	/// <returns>A copy of the open requests to confirm a member.</returns>
	public IReadOnlyCollection<ClanRoleRequest> GetClanRoleRequests();

	/// <summary>Stores an open request by its <see cref="ClanRoleRequest.MessageId"/>.</summary>
	public void SetClanRoleRequest(ClanRoleRequest request);

	/// <summary>Forgets a request that is handled, so nobody can answer it again.</summary>
	public void RemoveClanRoleRequest(ulong messageId);

	/// <returns>The tag of the clan whose role a deputy refused to this member; <c>null</c> when nobody did.</returns>
	public string? GetRefusedClanRole(ulong memberId);

	/// <param name="clanTag">The tag of the clan; <c>null</c> to forget the refusal.</param>
	public void SetRefusedClanRole(ulong memberId, string? clanTag);

	public Task SaveAsync();
}
