namespace NLBE_Bot.Helpers;

using DSharpPlus.Entities;
using System.Collections.Generic;
using System.Linq;

/// <summary>
/// The length of a message as Discord limits it: the title, description, field names and values, footer and author of all its
/// embeds together. Links count in full, white space around a text does not. See
/// https://docs.discord.com/developers/resources/message#embed-object-embed-limits.
/// </summary>
internal static class EmbedLength
{
	/// <summary>
	/// Discord refuses a message with more characters.
	/// </summary>
	public const int Max = 6000;

	/// <summary>
	/// Discord refuses an embed with a longer description.
	/// </summary>
	public const int MaxDescription = 4096;

	/// <summary>
	/// From this length on, a message is almost full.
	/// </summary>
	public const int AlmostFull = Max * 9 / 10;

	/// <summary>
	/// Discord does not say how it counts a character outside the basic plane, such as an emoji. This counts it as two (UTF-16), so the
	/// result is never less than the number of characters.
	/// </summary>
	public static int Of(IEnumerable<string?> texts)
	{
		return texts.Sum(text => text?.Trim().Length ?? 0);
	}

	public static int Of(DiscordEmbed embed)
	{
		return Of([embed.Title, embed.Description, embed.Footer?.Text, embed.Author?.Name,
			.. (embed.Fields ?? []).SelectMany(field => new[] { field.Name, field.Value })]);
	}
}
