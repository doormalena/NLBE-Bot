namespace NLBE_Bot.Services;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NLBE_Bot.Configuration;
using NLBE_Bot.Interfaces;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

internal class ChannelService(ILogger<ChannelService> logger, IOptions<BotOptions> options) : IChannelService
{
	private readonly ILogger<ChannelService> _logger = logger ?? throw new ArgumentNullException(nameof(logger));
	private readonly BotOptions _options = options?.Value ?? throw new ArgumentNullException(nameof(options));

	public Task CleanChannelAsync(IDiscordChannel channel)
	{
		return CleanChannelInternalAsync(channel, m => true);
	}

	public Task CleanChannelAsync(IDiscordChannel channel, IDiscordMember member)
	{
		return CleanChannelInternalAsync(
			channel,
			m =>
				(m.Author.Id == _options.BotUserId && m.Content.Contains($"<@{member.Id}>")) ||
				m.Author.Id == member.Id
		);
	}

	private async Task CleanChannelInternalAsync(IDiscordChannel channel, Func<IDiscordMessage, bool> shouldDelete)
	{
		channel = channel ?? throw new ArgumentNullException(nameof(channel));

		// Note: 100 is the max page limit, normally this amount should be sufficient.
		IReadOnlyList<IDiscordMessage> messages = await channel.GetMessagesAsync(100);

		int deleted = 0;

		foreach (IDiscordMessage message in messages)
		{
			if (!message.Pinned && shouldDelete(message))
			{
				_logger.LogDebug("Deleting message {MessageId} in channel {ChannelId}", message.Id, channel.Id);
				await channel.DeleteMessageAsync(message);
				deleted++;
			}
		}

		_logger.LogInformation("Deleted {Count} message(s) in channel {ChannelName}.", deleted, channel.Name);
	}
}
