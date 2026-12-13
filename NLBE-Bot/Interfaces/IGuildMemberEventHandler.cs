namespace NLBE_Bot.Interfaces;

using System.Threading.Tasks;

internal interface IGuildMemberEventHandler
{
	public void Register(IDiscordClient client, IBotState botState);

	/// <summary>
	/// Starts the registration of the members whose registration was missed or interrupted while the bot was offline, hung or
	/// restarted. Returns once they are started: a registration waits days for an answer.
	/// </summary>
	public Task CatchUpRegistrations(IDiscordClient client, IDiscordGuild guild);
}
