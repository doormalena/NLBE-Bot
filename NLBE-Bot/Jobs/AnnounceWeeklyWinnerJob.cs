namespace NLBE_Bot.Jobs;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NLBE_Bot.Configuration;
using NLBE_Bot.Helpers;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Models;
using System;
using System.Collections.Generic;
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
		DateTime lastReset = WeeklyEvent.LastWeeklyReset(now.ToUniversalTime());

		if (!ShouldAnnounceWeeklyWinner(lastReset, _botState.LastWeeklyWinnerAnnouncement))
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
		await AnnounceWeeklyWinner(guild, now, lastReset);
	}

	/// <summary>
	/// The winner is announced once per week, at the weekly reset of Wargaming (Monday 12:00 UTC), or as soon as the bot
	/// runs again when it was not running then.
	/// </summary>
	private static bool ShouldAnnounceWeeklyWinner(DateTime lastReset, DateTime? lastAnnouncement)
	{
		return !lastAnnouncement.HasValue || lastAnnouncement.Value.ToUniversalTime() < lastReset;
	}

	/// <summary>
	/// A weekly event lasts from one weekly reset to the next, so only the event that started one week before the last reset
	/// has ended. An older event was not followed by a new one and must not be announced again.
	/// </summary>
	private static bool EndedAtReset(WeeklyEvent weeklyEvent, DateTime lastReset)
	{
		return weeklyEvent.StartDate == lastReset.AddDays(-7);
	}

	private async Task AnnounceWeeklyWinner(IDiscordGuild guild, DateTime now, DateTime lastReset)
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

			if (!EndedAtReset(weeklyEvent, lastReset))
			{
				_logger.LogInformation("Weekly winner not announced: the last weekly event ({TankName}) started on {StartDate:yyyy-MM-dd}, not in the week before the last weekly reset, so no weekly event has ended.", weeklyEvent.Tank, weeklyEvent.StartDate);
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
