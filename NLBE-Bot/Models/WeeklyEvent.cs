namespace NLBE_Bot.Models;

using DSharpPlus.Entities;
using NLBE_Bot.Interfaces;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

internal class WeeklyEvent
{
	/// <summary>
	/// How many players the top 10 for most damage has.
	/// </summary>
	internal const int TopSize = 10;

	// A field value holds at most 1024 characters, so the top 10 is split over two fields.
	private const int MaxFieldValueLength = 1024;
	private const int TopLinesPerField = 5;
	private const string DATETIME_FORMAT = "dddd d MMMM HH:mm";
	private const string TopFieldPrefix = "\uD83C\uDFC6 Top 10";
	private const string TopFieldName = TopFieldPrefix + " meeste damage";
	private const string TopContinuationFieldName = TopFieldPrefix + " (vervolg)";
	private const string RecordsFieldPrefix = "\uD83C\uDF96\uFE0F Records";
	internal const string RecordsFieldName = RecordsFieldPrefix + " (voor de eer)";

	// A zero width space: Discord wants a name for every field, and shows this one as no heading.
	private const string NoFieldName = "\u200B";
	private const string RecordSeparator = " \u00B7 ";
	private const string DatesLinePrefix = "Van ";

	private static readonly CultureInfo Dutch = CultureInfo.GetCultureInfo("nl-NL");

	public string Tank
	{
		get; private set;
	}

	/// <summary>
	/// The tank card shown at the top of the message; <c>null</c> when it is not known.
	/// </summary>
	public TankCard? Card
	{
		get; set;
	}

	/// <summary>
	/// The best score of each category, in the order of <see cref="WeeklyEventType"/>. The one for most damage is the number 1 of <see cref="TopDamage"/>.
	/// </summary>
	public List<WeeklyEventItem> WeeklyEventItems
	{
		get; set;
	}

	/// <summary>
	/// The top 10 for most damage in one battle, best first, with one (the best) replay per player.
	/// </summary>
	public List<WeeklyEventItem> TopDamage
	{
		get; private set;
	} = [];

	/// <summary>
	/// The start of the event in UTC: the weekly reset of Wargaming the event started in. The event ends one week later.
	/// </summary>
	public DateTime StartDate
	{
		get; set;
	}

	/// <summary>
	/// Wargaming resets the weekly missions every Monday at 12:00 UTC (13:00 Dutch time in winter, 14:00 in summer).
	/// </summary>
	internal static readonly TimeSpan WeeklyResetTimeOfDayUtc = TimeSpan.FromHours(12);

	public WeeklyEvent(string tank, List<WeeklyEventItem> weeklyEventItems, TankCard? card = null)
	{
		Tank = tank;
		Card = card;
		WeeklyEventItems = weeklyEventItems ?? throw new ArgumentNullException(nameof(weeklyEventItems));
		StartDate = LastWeeklyReset(DateTime.UtcNow);
		SyncTopWithDamageItem();
	}

	/// <summary>
	/// Reads the event back from its message. The message is either in the current format (tank card, top 10 and records) or in the one
	/// before it (one field per category), which is still read until the next replay turns it into the current one.
	/// </summary>
	public WeeklyEvent(IDiscordMessage message)
	{
		IDiscordEmbed embed = message.Embeds[0];
		Tank = embed.Title;
		WeeklyEventItems = [.. Enum.GetValues<WeeklyEventType>().Select(type => new WeeklyEventItem(type))];
		StartDate = LastWeeklyReset(message.CreationTimestamp.UtcDateTime);
		Card = ReadCard(embed);

		foreach (DiscordEmbedField field in embed.Fields)
		{
			ReadField(field);
		}

		SyncTopWithDamageItem();
	}

	public IDiscordEmbed GenerateEmbed()
	{
		DiscordEmbedBuilder newDiscEmbedBuilder = new()
		{
			Color = Constants.WEEKLY_EVENT_COLOR
		};

		(Card ?? TankCard.Unknown(Tank)).ApplyTo(newDiscEmbedBuilder, withDetails: false);
		newDiscEmbedBuilder.Description = GenerateDescription();

		List<WeeklyEventItem> records = [.. WeeklyEventItems.Where(item => WeeklyEventItem.IsRecordType(item.WeeklyEventType) && item.Player.Length > 0)];

		for (int start = 0; start < TopDamage.Count; start += TopLinesPerField)
		{
			string value = string.Join('\n', TopDamage.Skip(start).Take(TopLinesPerField).Select((item, index) => item.GenerateTopLine(start + index + 1)));
			newDiscEmbedBuilder.AddField(start == 0 ? TopFieldName : TopContinuationFieldName, value, false);
		}

		string fieldName = RecordsFieldName;

		foreach (string value in GenerateRecordFieldValues(records))
		{
			newDiscEmbedBuilder.AddField(fieldName, value, false);
			fieldName = NoFieldName;
		}

		return new DiscordEmbedWrapper(newDiscEmbedBuilder.Build());
	}

	/// <summary>
	/// Puts a damage score in the top 10 when it is high enough: a player is in it once, with the best score, whatever their clan tag.
	/// </summary>
	/// <returns>The place of the player in the top 10 now, or <c>null</c> when the top 10 did not change.</returns>
	public int? UpdateTopDamage(int damage, string player, string url, string clanTag = "")
	{
		WeeklyEventItem? current = TopDamage.Find(item => string.Equals(item.Player, player, StringComparison.OrdinalIgnoreCase));

		if (damage <= 0 ||
			(current != null && damage <= current.Value) ||
			(current == null && TopDamage.Count >= TopSize && damage <= TopDamage[^1].Value))
		{
			return null;
		}

		if (current != null)
		{
			TopDamage.Remove(current);
		}

		// Behind the players with the same damage: who scored it first stays ahead.
		int index = TopDamage.FindIndex(item => item.Value < damage);
		index = index < 0 ? TopDamage.Count : index;
		TopDamage.Insert(index, new WeeklyEventItem(damage, player, url, WeeklyEventType.Most_damage, clanTag));

		if (TopDamage.Count > TopSize)
		{
			TopDamage.RemoveAt(TopSize);
		}

		SyncDamageItemWithTop();
		return index + 1;
	}

	/// <summary>
	/// Returns the last weekly reset at or before <paramref name="utc"/>, in UTC.
	/// </summary>
	internal static DateTime LastWeeklyReset(DateTime utc)
	{
		int daysSinceMonday = ((int) utc.DayOfWeek - (int) DayOfWeek.Monday + 7) % 7;
		DateTime reset = DateTime.SpecifyKind(utc.Date.AddDays(-daysSinceMonday).Add(WeeklyResetTimeOfDayUtc), DateTimeKind.Utc);
		return reset > utc ? reset.AddDays(-7) : reset;
	}

	/// <summary>
	/// The records as one text, or as more when they do not fit in one field.
	/// </summary>
	private static List<string> GenerateRecordFieldValues(List<WeeklyEventItem> records)
	{
		List<string> values = [];

		foreach (string record in records.Select(item => item.GenerateRecordText()))
		{
			if (values.Count > 0 && values[^1].Length + RecordSeparator.Length + record.Length <= MaxFieldValueLength)
			{
				values[^1] += RecordSeparator + record;
			}
			else
			{
				values.Add(record);
			}
		}

		return values;
	}

	private string GenerateDescription()
	{
		DateTime endDate = StartDate.AddDays(7);
		List<string> lines = [];

		if (Card?.Details.Length > 0)
		{
			lines.Add(Card.Details);
		}

		lines.Add(DatesLinePrefix + StartDate.ToLocalTime().ToString(DATETIME_FORMAT, Dutch) + " tot " + endDate.ToLocalTime().ToString(DATETIME_FORMAT, Dutch) + ".");
		lines.Add("De speler met de meeste damage in \u00E9\u00E9n battle wint en mag de tank van volgende week kiezen. \uD83C\uDFC6");

		if (TopDamage.Count == 0 && !WeeklyEventItems.Exists(item => item.Player.Length > 0))
		{
			lines.Add("\nNog geen replays ingestuurd. Wees de eerste! \uD83D\uDCAA");
		}

		return string.Join('\n', lines);
	}

	/// <summary>
	/// The picture, link and details line of the card as they are in the message, so a message that is edited keeps them.
	/// </summary>
	private static TankCard ReadCard(IDiscordEmbed embed)
	{
		string[] lines = (embed.Description ?? string.Empty).Split('\n');
		string details = lines.Length > 1 && !lines[0].StartsWith(DatesLinePrefix, StringComparison.Ordinal) ? lines[0] : string.Empty;
		return new TankCard(embed.Title, embed.Inner?.Url?.ToString() ?? string.Empty, embed.Thumbnail?.Url?.ToString() ?? string.Empty, details);
	}

	private void ReadField(DiscordEmbedField field)
	{
		if (WeeklyEventItem.TryGetTypeOfField(field.Name, out WeeklyEventType type))
		{
			// The format before the top 10: one field per category.
			WeeklyEventItem item = new(field);
			WeeklyEventItems[(int) type] = item;

			if (type == WeeklyEventType.Most_damage && item.Player.Length > 0)
			{
				TopDamage.Add(item);
			}

			return;
		}

		foreach (string line in field.Value.Split('\n'))
		{
			if (field.Name.StartsWith(TopFieldPrefix, StringComparison.Ordinal) && WeeklyEventItem.TryParseTopLine(line, out WeeklyEventItem top))
			{
				TopDamage.Add(top);
			}
		}

		if (field.Name == NoFieldName || field.Name.StartsWith(RecordsFieldPrefix, StringComparison.Ordinal))
		{
			foreach (string record in field.Value.Split(RecordSeparator))
			{
				if (WeeklyEventItem.TryParseRecord(record, out WeeklyEventItem item))
				{
					WeeklyEventItems[(int) item.WeeklyEventType] = item;
				}
			}
		}
	}

	/// <summary>
	/// Makes the most damage item (the winner) and the top 10 agree: the item is the number 1 of the top 10,
	/// or the top 10 holds the item when it was read from a message without a top 10.
	/// </summary>
	private void SyncTopWithDamageItem()
	{
		if (TopDamage.Count > 0)
		{
			SyncDamageItemWithTop();
			return;
		}

		WeeklyEventItem? damage = WeeklyEventItems.Find(item => item.WeeklyEventType == WeeklyEventType.Most_damage);

		if (damage != null && damage.Player.Length > 0)
		{
			TopDamage.Add(damage);
		}
	}

	private void SyncDamageItemWithTop()
	{
		int index = WeeklyEventItems.FindIndex(item => item.WeeklyEventType == WeeklyEventType.Most_damage);
		WeeklyEventItem best = TopDamage[0];
		WeeklyEventItem damageItem = new(best.Value, best.Player, best.Url, WeeklyEventType.Most_damage, best.ClanTag);

		if (index < 0)
		{
			WeeklyEventItems.Insert(0, damageItem);
		}
		else
		{
			WeeklyEventItems[index] = damageItem;
		}
	}
}
