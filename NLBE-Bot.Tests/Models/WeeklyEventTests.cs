namespace NLBE_Bot.Tests.Models;

using NLBE_Bot.Interfaces;
using NLBE_Bot.Models;
using NSubstitute;
using System;
using System.Globalization;

[TestClass]
public class WeeklyEventTests
{
	[TestMethod]
	[DataRow("2025-06-23T12:00:00", "2025-06-23T12:00:00", DisplayName = "At the reset")]
	[DataRow("2025-06-23T11:59:59", "2025-06-16T12:00:00", DisplayName = "Monday just before the reset")]
	[DataRow("2025-06-25T08:00:00", "2025-06-23T12:00:00", DisplayName = "Wednesday")]
	[DataRow("2025-06-29T23:30:00", "2025-06-23T12:00:00", DisplayName = "Sunday night (Monday 01:30 Dutch time)")]
	[DataRow("2026-01-01T00:00:00", "2025-12-29T12:00:00", DisplayName = "Across the turn of the year")]
	public void LastWeeklyReset_ReturnsMonday12Utc_AtOrBeforeTheGivenTime(string utc, string expected)
	{
		// Arrange.
		DateTime time = DateTime.SpecifyKind(DateTime.Parse(utc, CultureInfo.InvariantCulture), DateTimeKind.Utc);

		// Act.
		DateTime reset = WeeklyEvent.LastWeeklyReset(time);

		// Assert.
		Assert.AreEqual(DateTime.Parse(expected, CultureInfo.InvariantCulture), reset);
		Assert.AreEqual(DateTimeKind.Utc, reset.Kind);
	}

	[TestMethod]
	public void Constructor_StartsAtTheLastWeeklyReset_WhenReadFromAMessage()
	{
		// Arrange.
		IDiscordEmbed embed = Substitute.For<IDiscordEmbed>();
		embed.Title.Returns("Leo");
		embed.Fields.Returns([]);
		IDiscordMessage message = Substitute.For<IDiscordMessage>();
		message.Embeds.Returns([embed]);
		message.CreationTimestamp.Returns(new DateTimeOffset(2025, 6, 24, 1, 30, 0, TimeSpan.FromHours(2))); // Tuesday 01:30 Dutch summer time.

		// Act.
		WeeklyEvent weeklyEvent = new(message);

		// Assert.
		Assert.AreEqual("Leo", weeklyEvent.Tank);
		Assert.AreEqual(new DateTime(2025, 6, 23, 12, 0, 0, DateTimeKind.Utc), weeklyEvent.StartDate);
	}

	[TestMethod]
	public void GenerateEmbed_ShowsTheEventPeriodInLocalTime()
	{
		// Arrange.
		DateTime start = new(2025, 6, 23, 12, 0, 0, DateTimeKind.Utc);
		WeeklyEvent weeklyEvent = new("Leo", [new WeeklyEventItem(WeeklyEventType.Most_damage)])
		{
			StartDate = start
		};

		// Act.
		IDiscordEmbed embed = weeklyEvent.GenerateEmbed();

		// Assert.
		CultureInfo dutch = CultureInfo.GetCultureInfo("nl-NL");
		Assert.StartsWith("Van " + start.ToLocalTime().ToString("dddd d MMMM HH:mm", dutch) + " tot " + start.AddDays(7).ToLocalTime().ToString("dddd d MMMM HH:mm", dutch) + ".", embed.Description);
		Assert.Contains("maandag 23 juni", embed.Description);
		Assert.AreEqual("Meeste damage:", embed.Fields[0].Name);
		Assert.Contains("Nog geen topscore", embed.Fields[0].Value);
	}
}
