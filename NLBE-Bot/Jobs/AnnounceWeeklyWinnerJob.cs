namespace NLBE_Bot.Jobs;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NLBE_Bot.Configuration;
using NLBE_Bot.Helpers;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Models;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading.Tasks;

internal class AnnounceWeeklyWinnerJob(IWeeklyEventService weeklyEventService,
									IOptions<BotOptions> options,
									IBotState botState,
									ILogger<AnnounceWeeklyWinnerJob> logger) : IJob<AnnounceWeeklyWinnerJob>
{
	private readonly IWeeklyEventService? _weeklyEventService = weeklyEventService ?? throw new ArgumentNullException(nameof(weeklyEventService));
	private readonly IBotState _botState = botState ?? throw new ArgumentNullException(nameof(botState));
	private readonly ILogger<AnnounceWeeklyWinnerJob> _logger = logger ?? throw new ArgumentNullException(nameof(logger));
	private readonly BotOptions _options = options?.Value ?? throw new ArgumentNullException(nameof(options));
	private bool _disabledLogged;

	public async Task Execute(IDiscordGuild guild, DateTime now)
	{
		if (!ShouldAnnounceWeeklyWinner(now, _botState.LastWeeklyWinnerAnnouncement))
		{
			return;
		}

		if (!_options.Features.WeeklyEvent)
		{
			if (!_disabledLogged)
			{
				_logger.LogDebug("Weekly winner announcement skipped: the WeeklyEvent feature is disabled.");
				_disabledLogged = true; // Log once, not on every heartbeat.
			}

			return;
		}

		_logger.LogInformation("Weekly winner announcement started.");
		await AnnounceWeeklyWinner(guild, now);
	}

	private static bool ShouldAnnounceWeeklyWinner(DateTime now, DateTime? lastAnnouncement)
	{
		// Run once per week, on Monday at or after 14:00, but only if not already run this week.
		bool isMondayAtOrAfter14 = now.DayOfWeek == DayOfWeek.Monday && now.Hour >= 14;
		bool notAlreadyAnnouncedThisWeek = !lastAnnouncement.HasValue ||
			CultureInfo.InvariantCulture.Calendar.GetWeekOfYear(lastAnnouncement.Value, CalendarWeekRule.FirstFourDayWeek, DayOfWeek.Monday)
			!= CultureInfo.InvariantCulture.Calendar.GetWeekOfYear(now, CalendarWeekRule.FirstFourDayWeek, DayOfWeek.Monday);

		return isMondayAtOrAfter14 && notAlreadyAnnouncedThisWeek;
	}

	/// <summary>
	/// A weekly event starts on the Monday of the week its message was posted and lasts one week, so only an event that
	/// started last Monday ends today. An older event was not followed by a new one and must not be announced again.
	/// </summary>
	private static bool EndsToday(WeeklyEvent weeklyEvent, DateTime now)
	{
		return weeklyEvent.StartDate.Date == now.Date.AddDays(-7);
	}

	private async Task AnnounceWeeklyWinner(IDiscordGuild guild, DateTime now)
	{
		DateTime? lastSuccessfull = _botState.LastWeeklyWinnerAnnouncement; // Temporary store the last successful announce time.

		try
		{
			_botState.LastWeeklyWinnerAnnouncement = now;

			if (Guard.ReturnIfNull(guild.GetChannel(_options.ChannelIds.BotTest), _logger, "Bot Test channel", out IDiscordChannel bottestChannel))
			{
				_logger.LogWarning("Weekly winner not announced: the Bot Test channel {ChannelId} is missing. It is not retried this week.", _options.ChannelIds.BotTest);
				return;
			}

			await _weeklyEventService!.ReadWeeklyEvent(guild);
			WeeklyEvent? weeklyEvent = _weeklyEventService.WeeklyEvent;

			if (weeklyEvent == null)
			{
				_logger.LogWarning("Weekly winner not announced: there is no weekly event in the weekly event channel. It is not retried this week.");
				return;
			}

			if (!EndsToday(weeklyEvent, now))
			{
				_logger.LogInformation("Weekly winner not announced: the last weekly event ({TankName}) started on {StartDate:yyyy-MM-dd}, not last week, so no weekly event ends today.", weeklyEvent.Tank, weeklyEvent.StartDate);
				return;
			}

			StringBuilder winnerMessage = new("Het wekelijkse event is afgelopen.");
			winnerMessage.AppendLine("Na 1 week...");

			List<WeeklyEventItem> weeklyEventItems = weeklyEvent.WeeklyEventItems;
			WeeklyEventItem? weeklyEventItemMostDMG = weeklyEventItems.Find(weeklyEventItem => weeklyEventItem.WeeklyEventType == WeeklyEventType.Most_damage);

			if (weeklyEventItemMostDMG != null && !string.IsNullOrEmpty(weeklyEventItemMostDMG.Player))
			{
				_logger.LogInformation("Weekly event winner: {PlayerName} with the {TankName}.", weeklyEventItemMostDMG.Player, weeklyEvent.Tank);
				await _weeklyEventService.WeHaveAWinner(bottestChannel.Guild, weeklyEventItemMostDMG, weeklyEvent.Tank);
			}
			else
			{
				_logger.LogInformation("Weekly event finished without a winner (no most-damage entry).");
			}

			await bottestChannel.SendMessageAsync(winnerMessage.ToString());
		}
		catch (Exception ex)
		{
			_botState.LastWeeklyWinnerAnnouncement = lastSuccessfull; // Reset the last announce time to the last known good state.
			_logger.LogError(ex, "An error occurred while announcing the weekly winner; it will be retried.");
		}
	}
}
