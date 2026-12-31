namespace NLBE_Bot.Interfaces;

using System.Threading.Tasks;

internal interface IClanRoleRequestService
{
	/// <summary>
	/// Asks the deputies to check a new member and the Discord admins to give them the clan role after that, when the WoTB player in their nickname is in one of the
	/// NLBE clans and they do not have a clan role yet. The bot can't verify that the member owns that account, so it never gives the
	/// role itself. A failure is logged, never thrown: the caller goes on without the request.
	/// </summary>
	/// <returns>Whether the request was posted in the Deputies channel.</returns>
	public Task<bool> RequestClanRoleAsync(IDiscordGuild guild, IDiscordMember member);
}
