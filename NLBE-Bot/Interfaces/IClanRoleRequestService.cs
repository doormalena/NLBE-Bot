namespace NLBE_Bot.Interfaces;

using System.Threading.Tasks;

/// <summary>
/// Gives new members their clan role after a deputy of that clan confirmed them. The bot can't verify that a member owns the WoTB
/// account they named, so it never decides that itself.
/// </summary>
internal interface IClanRoleRequestService
{
	/// <summary>
	/// Asks the deputies of the clan to confirm a new member, when the WoTB player in their nickname is in one of the NLBE clans and
	/// they do not have a clan role yet. When the clan has no deputy role, nobody can confirm: the message then asks a Discord admin
	/// to give the role. A failure is logged, never thrown: the caller goes on without the request.
	/// </summary>
	/// <returns>Whether the request was posted in the Deputies channel.</returns>
	public Task<bool> RequestClanRoleAsync(IDiscordGuild guild, IDiscordMember member);

	/// <summary>
	/// Handles a reaction in the Deputies channel. On an open request, the answer of a deputy of that clan gives or refuses the role,
	/// and any other reaction is removed. Reactions on other messages are left alone.
	/// </summary>
	public Task HandleReactionAddedAsync(IDiscordGuild guild, ulong messageId, IDiscordUser user, IDiscordEmoji emoji);

	/// <summary>
	/// Checks a request again on which deputies gave both answers: when one of them took their answer back, the other counts.
	/// </summary>
	public Task HandleReactionRemovedAsync(IDiscordGuild guild, ulong messageId);

	/// <summary>
	/// Handles the answers on the open requests that were given while the bot was offline or hung.
	/// </summary>
	public Task CatchUpAnswersAsync(IDiscordGuild guild);
}
