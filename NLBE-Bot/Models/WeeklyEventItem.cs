namespace NLBE_Bot.Models;

using DSharpPlus.Entities;
using System;
using System.Collections.Generic;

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

	public int Value
	{
		get; set;
	}

	public string Player
	{
		get; set;
	} = string.Empty;

	public string Url
	{
		get; set;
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

	public WeeklyEventItem(int value, string player, string url, WeeklyEventType weeklyEventType)
	{
		Value = value;
		Player = player;
		Url = url;
		WeeklyEventType = weeklyEventType;
	}

	public WeeklyEventItem(DiscordEmbedField embedField)
	{
		foreach (WeeklyEventType enumerableItem in Enum.GetValues<WeeklyEventType>())
		{
			// Messages posted before the names were translated use the English name of the type.
			if (embedField.Name == GetName(enumerableItem) + ":" || embedField.Name == enumerableItem.ToString().Replace('_', ' ') + ":")
			{
				WeeklyEventType = enumerableItem;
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

				break;
			}
		}
	}

	public EmbedField GenerateEmbedField()
	{
		EmbedField field = new()
		{
			Inline = false,
			Name = GetName(WeeklyEventType) + ":",

			Value = Player.Length > 0
				? "[" + Player + "](" + Url + ") `" + Value + "` " + Texts[WeeklyEventType].Unit
				: "Nog geen topscore. Pak jij hem? \uD83D\uDCAA"
		};

		return field;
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
		Url = string.Empty;
	}
}
