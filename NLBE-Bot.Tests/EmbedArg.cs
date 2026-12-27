namespace NLBE_Bot.Tests;

using NLBE_Bot.Helpers;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Models;
using NSubstitute;
using System.Linq;

/// <summary>
/// NSubstitute argument matchers for a message without a title (<see cref="MessageStyle.CreateEmbed(MessageSeverity, string)"/>).
/// </summary>
internal static class EmbedArg
{
	/// <summary>An embed in the colour of the severity, with exactly this text after its symbol.</summary>
	public static IDiscordEmbed Is(MessageSeverity severity, string text)
	{
		return Arg.Is<IDiscordEmbed>(embed => HasColor(embed, severity) && embed!.Description == MessageStyle.AddSymbol(severity, text));
	}

	/// <summary>An embed in the colour of the severity, whose text contains all <paramref name="parts"/>.</summary>
	public static IDiscordEmbed Contains(MessageSeverity severity, params string[] parts)
	{
		return Arg.Is<IDiscordEmbed>(embed => HasColor(embed, severity) && parts.All(part => embed!.Description.Contains(part)));
	}

	private static bool HasColor(IDiscordEmbed? embed, MessageSeverity severity)
	{
		return embed?.Inner?.Color.HasValue == true && embed.Inner.Color.Value.Value == MessageStyle.GetColor(severity).Value;
	}
}
