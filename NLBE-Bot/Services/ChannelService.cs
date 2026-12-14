namespace NLBE_Bot.Services;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NLBE_Bot.Configuration;
using NLBE_Bot.Interfaces;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

internal class ChannelService(ILogger<ChannelService> logger, IOptions<BotOptions> options) : IChannelService
{
	private readonly ILogger<ChannelService> _logger = logger ?? throw new ArgumentNullException(nameof(logger));
	private readonly BotOptions _options = options?.Value ?? throw new ArgumentNullException(nameof(options));

	public Task CleanChannelAsync(IDiscordChannel channel, IDiscordMember member)
	{
		return CleanChannelAsync(channel, [member.Id]);
	}

	public async Task CleanChannelAsync(IDiscordChannel channel, IReadOnlyCollection<ulong> userIds)
	{
		channel = channel ?? throw new ArgumentNullException(nameof(channel));

		// Discord writes a mention as <@id>, or as <@!id> for a member with a server nickname.
		string[] mentions = [.. userIds.SelectMany(id => new[] { $"<@{id}>", $"<@!{id}>" })];

		// Note: 100 is the max page limit, normally this amount should be sufficient.
		IReadOnlyList<IDiscordMessage> messages = await channel.GetMessagesAsync(100);

		int deleted = 0;

		foreach (IDiscordMessage message in messages.Where(message => !message.Pinned && IsAbout(message, userIds, mentions)))
		{
			_logger.LogDebug("Deleting message {MessageId} in channel {ChannelId}", message.Id, channel.Id);
			await channel.DeleteMessageAsync(message);
			deleted++;
		}

		_logger.LogInformation("Deleted {Count} message(s) in channel {ChannelName}.", deleted, channel.Name);
	}

	private bool IsAbout(IDiscordMessage message, IReadOnlyCollection<ulong> userIds, string[] mentions)
	{
		return userIds.Contains(message.Author.Id) ||
			   (message.Author.Id == _options.BotUserId && mentions.Any(mention => message.Content.Contains(mention, StringComparison.Ordinal)));
	}
}
