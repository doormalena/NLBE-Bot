namespace NLBE_Bot.Interfaces;

using System;
using System.Threading.Tasks;

internal interface IMessageEventHandler
{
	public void Register(IDiscordClient client, IBotState botState);

	/// <summary>
	/// Accepts the rules for the members whose reaction on the rules message was missed while the bot was offline or hung.
	/// </summary>
	public Task CatchUpRulesAcceptances(IDiscordGuild guild);

	/// <summary>
	/// Checks the replay uploads in the mastery replays channel that were missed while the bot was offline or hung.
	/// </summary>
	/// <param name="now">When the check started; uploads from then on are handled as they come in.</param>
	public Task CatchUpUploads(IDiscordGuild guild, DateTimeOffset now);

	/// <summary>
	/// Logs the tournament sign-ups that were made while the bot was offline or events were ignored (only when the Tournaments feature is on).
	/// </summary>
	public Task CatchUpTournamentSignUps(IDiscordGuild guild);
}
