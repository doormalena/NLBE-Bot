namespace NLBE_Bot.Interfaces;

using DSharpPlus.Entities;
using NLBE_Bot.Models;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

internal interface IMessageService
{
	/// <summary>
	/// Answers in the channel with an embed in the colour of <paramref name="severity"/>. Mentions in the message notify nobody.
	/// </summary>
	public Task<IDiscordMessage?> SendMessage(IDiscordChannel channel, IDiscordMember? member, string guildName, string message, MessageSeverity severity);

	public Task<IDiscordMessage?> SendPrivateMessage(IDiscordMember member, string guildName, string message);

	public Task SayTheUserIsNotAllowed(IDiscordChannel channel);

	public Task SayBotNotAuthorized(IDiscordChannel channel);

	/// <param name="mentionedUser">Who the message is for: mentioned next to it, so <see cref="IChannelService"/> can clean it up. <c>null</c> in a command.</param>
	public Task SayNumberTooSmall(IDiscordChannel channel, IDiscordUser? mentionedUser = null);

	/// <param name="mentionedUser">Who the message is for: mentioned next to it, so <see cref="IChannelService"/> can clean it up. <c>null</c> in a command.</param>
	public Task SayNumberTooBig(IDiscordChannel channel, IDiscordUser? mentionedUser = null);

	public Task SayMustBeNumber(IDiscordChannel channel);

	public Task SayBeMoreSpecific(IDiscordChannel channel);

	public Task SayNoResults(IDiscordChannel channel, string description);

	/// <param name="mentionedUser">Who the message is for: mentioned next to it, so <see cref="IChannelService"/> can clean it up. <c>null</c> in a command.</param>
	public Task SayNoResponse(IDiscordChannel channel, IDiscordUser? mentionedUser = null);

	/// <param name="mentionedUser">Who the message is for: mentioned next to it, so <see cref="IChannelService"/> can clean it up. <c>null</c> in a command.</param>
	public Task<IDiscordMessage?> SayMultipleResults(IDiscordChannel channel, string description, IDiscordUser? mentionedUser = null);

	public Task SaySomethingWentWrong(IDiscordChannel channel, IDiscordMember member, string guildName);

	public Task<IDiscordMessage?> SaySomethingWentWrong(IDiscordChannel channel, IDiscordMember member, string guildName, string text, MessageSeverity severity);

	public Task<IDiscordMessage?> SayCannotBePlayedAt(IDiscordChannel channel, IDiscordMember member, string guildName, string roomType);

	/// <summary>
	/// Shows a numbered list of choices and waits for the user to answer with a number or a name from the list, or with a number reaction.
	/// </summary>
	/// <param name="names">The names in the list, in order; an answer matching one (ignoring case) chooses it.</param>
	/// <param name="mentionUser">Whether to mention the user next to the list and the messages about their answer, so <see cref="IChannelService"/>
	/// can clean them up: for the registration in the welcome channel, not for a command.</param>
	/// <returns>The index of the choice, or -1 when there was no valid answer.</returns>
	public Task<int> WaitForReply(IDiscordChannel channel, IDiscordUser user, string description, IReadOnlyList<string> names, bool mentionUser = false);

	/// <summary>
	/// Asks the user a question in the channel and returns their answer, or <c>null</c> when they did not answer within <paramref name="timeout"/>.
	/// The user is mentioned next to the question, so they are notified and <see cref="IChannelService"/> can clean it up.
	/// </summary>
	public Task<string?> AskQuestion(IDiscordChannel channel, IDiscordUser user, string question, TimeSpan timeout, MessageSeverity severity);

	/// <summary>
	/// Waits for the user's next message in the channel, without asking anything, for example after a restart when the question
	/// was already asked. Returns <c>null</c> when they did not answer within <paramref name="timeout"/>.
	/// </summary>
	public Task<string?> WaitForAnswer(IDiscordChannel channel, IDiscordUser user, TimeSpan timeout);

	public Task ConfirmCommandExecuted(IDiscordMessage message);

	/// <summary>
	/// Replaces the in-progress reaction on the command message by the error reaction, for a command that did not do what was asked.
	/// </summary>
	public Task ConfirmCommandFailed(IDiscordMessage message);

	public Task ConfirmCommandExecuting(IDiscordMessage message);

	public IDiscordEmbed CreateStandardEmbed(string title, string description, DiscordColor color);

	public Task<IDiscordMessage> CreateEmbed(IDiscordChannel channel, EmbedOptions options, IDiscordMessage? lastCreatedDiscordMessage = null);
}
