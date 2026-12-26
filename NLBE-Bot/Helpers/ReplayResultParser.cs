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
/// Reads the Hall of Fame entry from the description of a replay result (see <c>ReplayService.GetDescriptionForReplay</c>).
/// Both the released format (<c>Speler</c>, <c>Tank</c>, <c>Positie in HOF</c>) and the current one (<c>Player</c>,
/// <c>Vehicle</c>, <c>Hall of Fame position</c>) are read. Every line is <c>Key: value</c>, with the value in bold.
/// </summary>
internal static class ReplayResultParser
{
	private static readonly Regex LinkRegex = new(@"\]\((?<url>https?://[^)\s]+)\)", RegexOptions.NonBacktracking);
	private static readonly string[] LinkKeys = ["Link"];
	private static readonly string[] PlayerKeys = ["Player", "Speler"];
	private static readonly string[] TankKeys = ["Vehicle", "Tank"];
	private static readonly string[] TierKeys = ["Tier"];
	private static readonly string[] DamageKeys = ["Damage"];
	private static readonly string[] PositionKeys = ["Hall of Fame position", "Positie in HOF"];

	/// <param name="tierFromText">Converts the tier as written in the result (a number emoji or a Roman numeral) to the tier number, or 0.</param>
	/// <returns>The result, or <c>null</c> when the description reports no Hall of Fame position.</returns>
	public static ParsedReplayResult? Parse(string? description, Func<string, int> tierFromText)
	{
		if (string.IsNullOrEmpty(description))
		{
			return null;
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

	private static Dictionary<string, string> ReadValues(string description)
	{
		Dictionary<string, string> values = new(StringComparer.Ordinal);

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
