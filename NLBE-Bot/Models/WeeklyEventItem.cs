namespace NLBE_Bot.Models;

using DSharpPlus.Entities;
using NLBE_Bot.Helpers;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using WorldOfTanksBlitzApi.Tools;

public class WeeklyEventItem
{
	// The name of each category in the weekly event message, and the unit shown after a score.
	private static readonly Dictionary<WeeklyEventType, (string Name, string Unit)> Texts = new()
	{
		[WeeklyEventType.Most_damage] = ("Meeste damage", "damage"),
		[WeeklyEventType.Most_exp] = ("Meeste XP", "XP"),
		[WeeklyEventType.Most_credits] = ("Meeste credits", "credits"),
		[WeeklyEventType.Most_damage_bounced] = ("Meeste geblokkeerde damage", "geblokkeerd"),
		[WeeklyEventType.Most_assist_damage] = ("Meeste assist-damage", "assist-damage"),
		[WeeklyEventType.Most_destroyed] = ("Meeste vernietigde tanks", "vernietigd"),
		[WeeklyEventType.Most_hits] = ("Meeste penetraties", "penetraties"),
	};

	// The short label of each record (every category but damage) in the records field of the event message.
	private static readonly Dictionary<WeeklyEventType, string> RecordLabels = new()
	{
		[WeeklyEventType.Most_exp] = "XP",
		[WeeklyEventType.Most_credits] = "Credits",
		[WeeklyEventType.Most_damage_bounced] = "Geblokkeerd",
		[WeeklyEventType.Most_assist_damage] = "Assist",
		[WeeklyEventType.Most_destroyed] = "Vernietigd",
		[WeeklyEventType.Most_hits] = "Penetraties",
	};

	// [player](url) `value`, as shown in the top 10 and in the records. The player can have a clan tag: [[NLBE] player](url) `value`.
	private const string ScoreExpression = @"\[(?<player>.+?)\]\((?<url>[^)]*)\) `(?<value>\d+)`";
	private static readonly Regex ScorePattern = new(ScoreExpression, RegexOptions.Compiled, TimeSpan.FromSeconds(1));
	private static readonly Regex TopLinePattern = new(@"^\d+\. " + ScoreExpression, RegexOptions.Compiled, TimeSpan.FromSeconds(1));

	// Wargaming allows 2 to 5 letters, digits, hyphens and underscores.
	private const string ClanTagExpression = "[A-Za-z0-9_-]{1,5}";
	private static readonly Regex ClanTagPattern = new("^" + ClanTagExpression + @"\z", RegexOptions.Compiled, TimeSpan.FromSeconds(1));
	private static readonly Regex TaggedPlayerPattern = new(@"^\[(?<tag>" + ClanTagExpression + @")\] (?<player>.+)$", RegexOptions.Compiled, TimeSpan.FromSeconds(1));

	public int Value
	{
		get; set;
	}

	public string Player
	{
		get; set;
	} = string.Empty;

	/// <summary>
	/// The clan tag of the player when the replay was played, without brackets; empty without a clan. Only shown: a score belongs to
	/// <see cref="Player"/>, whatever the tag. Text that is not a clan tag is left out: a replay is untrusted, and the event is read
	/// back from its message.
	/// </summary>
	public string ClanTag
	{
		get;
		set => field = value != null && ClanTagPattern.IsMatch(value) ? value : string.Empty;
	} = string.Empty;

	// Without the query, also for the links read back from a message of an older version.
	public string Url
	{
		get;
		set => field = ReplayLink.WithoutQuery(value);
	} = string.Empty;

	public WeeklyEventType WeeklyEventType
	{
		get;
	}

	public WeeklyEventItem(WeeklyEventType WeeklyEventType)
	{
		Reset();
		this.WeeklyEventType = WeeklyEventType;
	}

	public WeeklyEventItem(int value, string player, string url, WeeklyEventType weeklyEventType, string clanTag = "")
	{
		Value = value;
		Player = player;
		Url = url;
		WeeklyEventType = weeklyEventType;
		ClanTag = clanTag;
	}

	/// <summary>
	/// Reads a field of the event message format before the top 10 (one field per category) back into an item.
	/// </summary>
	public WeeklyEventItem(DiscordEmbedField embedField)
	{
		if (!TryGetTypeOfField(embedField.Name, out WeeklyEventType type))
		{
			return;
		}

		WeeklyEventType = type;
		string[] splitted = embedField.Value.Split(')');

		if (splitted.Length > 1)
		{
			string[] splitted2 = splitted[0].Split('(');
			Url = splitted2[1];
			Player = splitted2[0].TrimStart('[').TrimEnd(']');
			Value = int.Parse(splitted[1].Replace("`", string.Empty).Trim().Split(' ')[0]);
		}
		else
		{
			Reset();
		}
	}

	/// <summary>
	/// The category of an event message field of the format before the top 10 (one field per category), e.g. "Meeste damage:".
	/// </summary>
	internal static bool TryGetTypeOfField(string fieldName, out WeeklyEventType type)
	{
		// Messages posted before the names were translated use the English name of the type.
		IEnumerable<WeeklyEventType> matches = Enum.GetValues<WeeklyEventType>().Where(candidate => fieldName == GetName(candidate) + ":" || fieldName == candidate.ToString().Replace('_', ' ') + ":");
		bool found = matches.Any();
		type = found ? matches.First() : default;
		return found;
	}

	/// <summary>
	/// One line of the top 10, e.g. <c>3. [Player1](https://...) `3456` damage</c>.
	/// </summary>
	internal string GenerateTopLine(int place)
	{
		return place + ". [" + InGameName.WithClanTag(ClanTag, Player) + "](" + Url + ") `" + Value + "` " + Texts[WeeklyEventType.Most_damage].Unit;
	}

	/// <summary>
	/// One record of the records field, e.g. <c>XP: [Player1](https://...) `1520`</c>.
	/// </summary>
	internal string GenerateRecordText()
	{
		return RecordLabels[WeeklyEventType] + ": [" + InGameName.WithClanTag(ClanTag, Player) + "](" + Url + ") `" + Value + "`";
	}

	/// <summary>
	/// The short label of a category that has a record, e.g. <c>Geblokkeerd</c>.
	/// </summary>
	internal static string GetRecordLabel(WeeklyEventType type)
	{
		return RecordLabels[type];
	}

	/// <summary>
	/// Whether a category has a record in the records field (all but damage, which has the top 10).
	/// </summary>
	internal static bool IsRecordType(WeeklyEventType type)
	{
		return RecordLabels.ContainsKey(type);
	}

	/// <summary>
	/// Reads a line of the top 10 back into an item.
	/// </summary>
	internal static bool TryParseTopLine(string line, out WeeklyEventItem item)
	{
		Match match = TopLinePattern.Match(line.Trim());
		item = null!;

		if (!match.Success)
		{
			return false;
		}

		item = FromMatch(match, WeeklyEventType.Most_damage);
		return true;
	}

	/// <summary>
	/// Reads a record of the records field back into an item.
	/// </summary>
	internal static bool TryParseRecord(string text, out WeeklyEventItem item)
	{
		item = null!;

		foreach ((WeeklyEventType type, string label) in RecordLabels)
		{
			if (!text.StartsWith(label + ": ", StringComparison.Ordinal))
			{
				continue;
			}

			Match match = ScorePattern.Match(text);

			if (!match.Success)
			{
				return false;
			}

			item = FromMatch(match, type);
			return true;
		}

		return false;
	}

	private static WeeklyEventItem FromMatch(Match match, WeeklyEventType type)
	{
		string player = match.Groups["player"].Value;
		string clanTag = string.Empty;
		Match tagged = TaggedPlayerPattern.Match(player);

		if (tagged.Success)
		{
			player = tagged.Groups["player"].Value;
			clanTag = tagged.Groups["tag"].Value;
		}

		return new WeeklyEventItem(int.Parse(match.Groups["value"].Value, CultureInfo.InvariantCulture), player, match.Groups["url"].Value, type, clanTag);
	}

	/// <summary>
	/// The Dutch name of a category of the weekly event, e.g. "Meeste damage".
	/// </summary>
	internal static string GetName(WeeklyEventType type)
	{
		return Texts[type].Name;
	}

	public void Reset()
	{
		Value = 0;
		Player = string.Empty;
		ClanTag = string.Empty;
		Url = string.Empty;
	}
}
