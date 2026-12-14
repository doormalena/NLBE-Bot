namespace NLBE_Bot.Interfaces;

using System.Collections.Generic;
using System.Threading.Tasks;

internal interface IChannelService
{
	/// <summary>
	/// Deletes the member's messages and the bot's messages that mention them, among the latest 100 unpinned messages.
	/// </summary>
	public Task CleanChannelAsync(IDiscordChannel channel, IDiscordMember member);

	/// <summary>
	/// Deletes the messages of these users and the bot's messages that mention one of them (as <c>&lt;@id&gt;</c> or
	/// <c>&lt;@!id&gt;</c>), among the latest 100 unpinned messages. Messages about anyone else stay.
	/// </summary>
	public Task CleanChannelAsync(IDiscordChannel channel, IReadOnlyCollection<ulong> userIds);
}
