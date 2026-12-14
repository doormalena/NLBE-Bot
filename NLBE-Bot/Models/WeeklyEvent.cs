namespace NLBE_Bot.Models;

using DSharpPlus.Entities;
using NLBE_Bot.Interfaces;
using System;
using System.Collections.Generic;

internal class WeeklyEvent
{
	public string Tank
	{
		get; private set;
	}

	public List<WeeklyEventItem> WeeklyEventItems
	{
		get; set;
	}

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

	private const string DATETIME_FORMAT = "dd MMMM HHu";
	private const string DATE_RANGE_SPLITTER = " tot ";

	public WeeklyEvent(string tank, List<WeeklyEventItem> weeklyEventItems)
	{
		Tank = tank;
		WeeklyEventItems = weeklyEventItems ?? throw new ArgumentNullException(nameof(weeklyEventItems));
		StartDate = LastWeeklyReset(DateTime.UtcNow);
	}

	public WeeklyEvent(IDiscordMessage message)
	{
		Tank = message.Embeds[0].Title;
		WeeklyEventItems = [];
		foreach (DiscordEmbedField embedField in message.Embeds[0].Fields)
		{
			WeeklyEventItems.Add(new WeeklyEventItem(embedField));
		}
		StartDate = LastWeeklyReset(message.CreationTimestamp.UtcDateTime);
	}

	public IDiscordEmbed GenerateEmbed()
	{
		DiscordEmbedBuilder newDiscEmbedBuilder = new()
		{
			Color = Constants.WEEKLY_EVENT_COLOR
		};

		DateTime endDate = StartDate.AddDays(7);
		string description = StartDate.ToLocalTime().ToString(DATETIME_FORMAT) + DATE_RANGE_SPLITTER + endDate.ToLocalTime().ToString(DATETIME_FORMAT).TrimStart('0');
		newDiscEmbedBuilder.Description = description;

		foreach (WeeklyEventItem weeklyEventItem in WeeklyEventItems)
		{
			DEF def = weeklyEventItem.GenerateDEF();
			newDiscEmbedBuilder.AddField(def.Name, def.Value, def.Inline);
		}

		newDiscEmbedBuilder.Title = Tank.Replace("\\", string.Empty);

		return new DiscordEmbedWrapper(newDiscEmbedBuilder.Build());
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
}
