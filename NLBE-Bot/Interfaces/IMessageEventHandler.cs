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
	/// Handles the answers of deputies on the clan role requests that were given while the bot was offline or hung.
	/// </summary>
	public Task CatchUpClanRoleAnswers(IDiscordGuild guild);

	/// <summary>
	/// Checks the replay uploads in the mastery replays channel that were missed while the bot was offline or hung.
	/// </summary>
	/// <param name="now">When the check started; uploads from then on are handled as they come in.</param>
	public Task CatchUpUploads(IDiscordGuild guild, DateTimeOffset now);

	/// <summary>
	/// Posts the results of the replays outside the Hall of Fame that were missed while the bot was offline or hung, and counts them for the weekly event.
	/// </summary>
	/// <param name="now">When the check started; replays from then on are handled as they come in.</param>
	public Task CatchUpReplayResults(IDiscordGuild guild, DateTimeOffset now);

	/// <summary>
	/// Handles the private messages in which the weekly event winner chose a tank while the bot was offline or hung.
	/// </summary>
	/// <param name="now">When the check started; messages from then on are handled as they come in.</param>
	public Task CatchUpWeeklyEventChoice(IDiscordGuild guild, DateTimeOffset now);

	/// <summary>
	/// Logs the tournament sign-ups that were made while the bot was offline or events were ignored (only when the Tournaments feature is on).
	/// </summary>
	public Task CatchUpTournamentSignUps(IDiscordGuild guild);
}
