namespace NLBE_Bot.Interfaces;

using System;
using System.Threading.Tasks;

/// <summary>
/// Catches up on what the bot missed while it was offline, hung or ignoring events.
/// </summary>
internal interface ICatchUpService
{
	/// <summary>
	/// Checks missed registrations, rules acceptances and replay uploads of the configured server. Does nothing for another
	/// guild, or when the previous catch-up is still running. Errors are logged, not thrown, so it can run in the background.
	/// </summary>
	public Task CatchUpAsync(IDiscordClient discordClient, IDiscordGuild guild, DateTimeOffset now);
}
