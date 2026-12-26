namespace NLBE_Bot.Interfaces;

using System;
using System.Threading.Tasks;

/// <summary>
/// Catches up on what the bot missed while it was offline, hung or ignoring events.
/// </summary>
internal interface ICatchUpService
{
	/// <summary>
	/// Whether a catch-up is running. The weekly winner job waits for it, so missed replays and a missed tank choice count.
	/// </summary>
	public bool IsRunning
	{
		get;
	}

	/// <summary>
	/// Checks missed registrations, rules acceptances, tank choices, replays and tournament sign-ups of the configured server. Does nothing for another
	/// guild, or when the previous catch-up is still running. Errors are logged, not thrown, so it can run in the background.
	/// </summary>
	public Task CatchUpAsync(IDiscordClient discordClient, IDiscordGuild guild, DateTimeOffset now);
}
