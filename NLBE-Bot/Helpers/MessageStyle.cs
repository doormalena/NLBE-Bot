namespace NLBE_Bot.Helpers;

using DSharpPlus.Entities;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Models;

/// <summary>
/// The only place that defines how a <see cref="MessageSeverity"/> looks: the colour of the embed, and a symbol for warnings and
/// errors, so they can be told apart without seeing the difference between orange and red.
/// </summary>
internal static class MessageStyle
{
	internal static readonly DiscordColor InformationColor = new(0x3498DB);
	internal static readonly DiscordColor WarningColor = new(0xE67E22);
	internal static readonly DiscordColor ErrorColor = new(0xE74C3C);

	private const string WarningSymbol = "\u26A0\uFE0F ";
	private const string ErrorSymbol = "\u274C ";

	public static DiscordColor GetColor(MessageSeverity severity)
	{
		return severity switch
		{
			MessageSeverity.Error => ErrorColor,
			MessageSeverity.Warning => WarningColor,
			_ => InformationColor
		};
	}

	/// <summary>
	/// The title (or the text of a message without a title) with the symbol of its severity in front; information has none.
	/// </summary>
	public static string AddSymbol(MessageSeverity severity, string text)
	{
		return severity switch
		{
			MessageSeverity.Error => ErrorSymbol + text,
			MessageSeverity.Warning => WarningSymbol + text,
			_ => text
		};
	}

	/// <summary>
	/// A message with only a text. A mention in an embed notifies nobody: when it has to, put it in the content next to the embed.
	/// </summary>
	public static IDiscordEmbed CreateEmbed(MessageSeverity severity, string description)
	{
		return new DiscordEmbedWrapper(new DiscordEmbedBuilder
		{
			Description = AddSymbol(severity, description),
			Color = GetColor(severity)
		}.Build());
	}

	/// <summary>
	/// A message with a title and a text.
	/// </summary>
	public static IDiscordEmbed CreateEmbed(MessageSeverity severity, string title, string description)
	{
		return new DiscordEmbedWrapper(new DiscordEmbedBuilder
		{
			Title = AddSymbol(severity, title),
			Description = description,
			Color = GetColor(severity)
		}.Build());
	}
}
