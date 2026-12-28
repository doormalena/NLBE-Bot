namespace NLBE_Bot.Helpers;

using NLBE_Bot.Models;
using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

/// <summary>
/// A replay result posted by the bot, read back from its description.
/// </summary>
/// <param name="Position">The Hall of Fame position the result reports.</param>
/// <param name="Entry">The Hall of Fame entry, or <c>null</c> when the description misses the link, player, tank, tier or damage.</param>
internal sealed record ParsedReplayResult(int Position, TankHof? Entry);

/// <summary>
/// Reads the Hall of Fame entry from a replay card (see <c>ReplayService.GetReplayCard</c>): the title is the tank, the first line has
/// the tier, and the last line the player, the damage and the link. Results of older versions, with a line per value, are read too:
/// both the first format (<c>Speler</c>, <c>Tank</c>, <c>Positie in HOF</c>) and the one after it (<c>Player</c>,
/// <c>Vehicle</c>, <c>Hall of Fame position</c>) are read. There every line is <c>Key: value</c>, with the value in bold.
/// </summary>
internal static class ReplayResultParser
{
	private static readonly Regex LinkRegex = new(@"\]\((?<url>https?://[^)\s]+)\)", RegexOptions.NonBacktracking);
	private static readonly Regex ScoreLineRegex = new(@"^\[?(\[[^\]]+\] )?(?<player>[^\[\]]+)(\]\([^)\s]+\))? `(?<damage>\d{1,9})` damage \u00B7 \[[^\]]+\]\((?<url>https?://[^)\s]+)\)$", RegexOptions.NonBacktracking | RegexOptions.ExplicitCapture);
	private static readonly string[] LinkKeys = ["Link"];
	private static readonly string[] PlayerKeys = ["Player", "Speler"];
	private static readonly string[] TankKeys = ["Vehicle", "Tank"];
	private static readonly string[] TierKeys = ["Tier"];
	private static readonly string[] DamageKeys = ["Damage"];
	private static readonly string[] PositionKeys = ["Hall of Fame position", "Positie in HOF"];

	/// <param name="title">The title of the result; for a replay card, the tank.</param>
	/// <param name="tierFromText">Converts the tier as written in the result (a number emoji or a Roman numeral) to the tier number, or 0.</param>
	/// <returns>The result, or <c>null</c> when the description reports no Hall of Fame position.</returns>
	public static ParsedReplayResult? Parse(string? title, string? description, Func<string, int> tierFromText)
	{
		if (string.IsNullOrEmpty(description))
		{
			return null;
		}

		int cardPosition = HofResultText.ReadPosition(description);

		if (cardPosition > 0)
		{
			return new ParsedReplayResult(cardPosition, ReadCard(title, description, tierFromText));
		}

		Dictionary<string, string> values = ReadValues(description);

		if (!int.TryParse(GetValue(values, PositionKeys), out int position) || position <= 0)
		{
			return null;
		}

		string link = ReadLink(GetValue(values, LinkKeys));
		string player = GetValue(values, PlayerKeys);
		string tank = GetValue(values, TankKeys);
		int tier = ReadTier(GetValue(values, TierKeys), tierFromText);
		bool hasDamage = int.TryParse(GetValue(values, DamageKeys), out int damage);

		if (link.Length == 0 || player.Length == 0 || tank.Length == 0 || tier <= 0 || !hasDamage)
		{
			return new ParsedReplayResult(position, null);
		}

		return new ParsedReplayResult(position, new TankHof(link, player, tank, damage, tier));
	}

	private static TankHof? ReadCard(string? title, string description, Func<string, int> tierFromText)
	{
		string[] lines = description.Split('\n', StringSplitOptions.TrimEntries);
		int tier = tierFromText(TierText.FindInDetails(lines[0]));
		// The player name is escaped for markdown.
		Match score = ScoreLineRegex.Match(lines[^1].Replace("\\", string.Empty));

		if (string.IsNullOrEmpty(title) || tier <= 0 || !score.Success)
		{
			return null;
		}

		return new TankHof(score.Groups["url"].Value, score.Groups["player"].Value, title, int.Parse(score.Groups["damage"].Value), tier);
	}

	private static Dictionary<string, string> ReadValues(string description)
	{
		Dictionary<string, string> values = [with(StringComparer.Ordinal)];

		foreach (string line in description.Split('\n'))
		{
			int separator = line.IndexOf(": ", StringComparison.Ordinal);

			if (separator <= 0)
			{
				continue;
			}

			string key = line[..separator].Trim();
			// The values are bold, and underscores were escaped for markdown.
			string value = line[(separator + 2)..].Trim().Replace("**", string.Empty).Replace("\\", string.Empty);
			values.TryAdd(key, value);
		}

		return values;
	}

	private static string GetValue(Dictionary<string, string> values, string[] keys)
	{
		foreach (string key in keys)
		{
			if (values.TryGetValue(key, out string? value))
			{
				return value;
			}
		}

		return string.Empty;
	}

	/// <summary>
	/// The link is written as <c>[text](url)</c>.
	/// </summary>
	private static string ReadLink(string value)
	{
		Match match = LinkRegex.Match(value);
		return match.Success ? match.Groups["url"].Value : string.Empty;
	}

	private static int ReadTier(string value, Func<string, int> tierFromText)
	{
		if (value.Length == 0)
		{
			return 0;
		}

		return int.TryParse(value, out int tier) ? tier : tierFromText(value);
	}
}
