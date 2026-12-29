namespace NLBE_Bot.Helpers;

using NLBE_Bot.Interfaces;
using System;

internal static class DiscordMessageUtilsExtensions
{
	/// <summary>
	/// Gets an emoji the bot itself uses; it always exists, so a missing one is a bug.
	/// </summary>
	public static IDiscordEmoji GetRequiredEmoji(this IDiscordMessageUtils discordMessageUtils, string name)
	{
		return discordMessageUtils.GetDiscordEmoji(name) ?? throw new InvalidOperationException($"Emoji {name} does not exist.");
	}
}
