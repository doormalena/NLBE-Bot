namespace NLBE_Bot.Helpers;

using NLBE_Bot.Interfaces;
using NLBE_Bot.Models;
using System;
using System.Linq;

/// <summary>
/// Writes tiers as Roman numerals (<c>Tier IX</c>), the same way in every message, and reads them back from the messages of the bot.
/// </summary>
internal static class TierText
{
	private const string Label = "Tier ";
	private static readonly string[] Numerals = ["I", "II", "III", "IV", "V", "VI", "VII", "VIII", "IX", "X"];

	/// <returns>The Roman numeral, e.g. <c>IX</c>, or the number itself when it is not a tier from 1 to 10.</returns>
	public static string ToRoman(int tier)
	{
		return tier >= 1 && tier <= Numerals.Length ? Numerals[tier - 1] : tier.ToString();
	}

	/// <returns>The tier with its label, e.g. <c>Tier IX</c>.</returns>
	public static string Format(int tier)
	{
		return Label + ToRoman(tier);
	}

	/// <summary>
	/// Whether a title starts like the title of a Hall of Fame tier message.
	/// </summary>
	public static bool HasLabel(string? title)
	{
		return title?.StartsWith(Label, StringComparison.Ordinal) == true;
	}

	/// <summary>
	/// Reads the tier from the title of a Hall of Fame message. The whole title has to match, because <c>Tier I</c> is also the start of <c>Tier II</c>.
	/// </summary>
	/// <returns>The tier, or 0 when it is not the title of a tier message.</returns>
	public static int ReadTitle(string? title, IDiscordMessageUtils discordMessageUtils)
	{
		return HasLabel(title) ? Read(title![Label.Length..], discordMessageUtils) : 0;
	}

	/// <summary>
	/// Finds the tier in the details line of a tank card, e.g. <c>China · Medium Tank · Tier IX · Tech tree</c>.
	/// </summary>
	/// <returns>The tier as written, without its label, or empty when the line has none.</returns>
	public static string FindInDetails(string details)
	{
		string? part = details.Split(TankCard.DetailsSeparator).FirstOrDefault(HasLabel);
		return part?[Label.Length..].Trim() ?? string.Empty;
	}

	/// <summary>
	/// Reads a tier without its label: a Roman numeral, or the number emoji that older messages of the bot still have.
	/// </summary>
	/// <returns>The tier, or 0 when the text is not a tier.</returns>
	public static int Read(string text, IDiscordMessageUtils discordMessageUtils)
	{
		string value = text.Trim();
		int index = Array.IndexOf(Numerals, value);
		return index >= 0 ? index + 1 : Emoj.GetIndex(discordMessageUtils.GetEmojiAsString(value));
	}
}
