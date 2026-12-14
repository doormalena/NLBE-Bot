namespace NLBE_Bot.Jobs;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NLBE_Bot.Configuration;
using NLBE_Bot.Helpers;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Models;
using NLBE_Bot.Services;
using System;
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
		bool announce = ShouldAnnounceWeeklyWinner(lastReset, _botState.LastWeeklyWinnerAnnouncement);
		bool choiceTimeOver = IsWinnerChoiceTimeOver(_botState.WeeklyEventWinner, now);

		if (!announce && !choiceTimeOver)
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

		if (announce)
		{
			_logger.LogInformation("Weekly winner announcement started.");
			await AnnounceWeeklyWinner(guild, now, lastReset);
			return;
		}

		_logger.LogInformation("The weekly event winner did not choose a tank within {Hours} hours; the next tank is picked at random.", (int) WeeklyEventService.WinnerChoiceTime.TotalHours);
		await StartRandomWeeklyEvent(guild, RandomTankReason.WinnerDidNotChoose);
	}

	/// <summary>
	/// The winner is announced once per week, at the weekly reset of Wargaming (Monday 12:00 UTC), or as soon as the bot
	/// runs again when it was not running then.
	/// </summary>
	private static bool ShouldAnnounceWeeklyWinner(DateTime lastReset, DateTime? lastAnnouncement)
	{
		return !lastAnnouncement.HasValue || lastAnnouncement.Value.ToUniversalTime() < lastReset;
	}

	private static bool IsWinnerChoiceTimeOver(WeeklyEventWinner? winner, DateTime now)
	{
		return winner != null && winner.UserId != 0 &&
			   now.ToUniversalTime() - winner.LastEventDate.ToUniversalTime() >= WeeklyEventService.WinnerChoiceTime;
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
				_logger.LogWarning("Weekly winner not announced: there is no weekly event in the weekly event channel; a new one is started with a random tank.");
				await _weeklyEventService.StartRandomWeeklyEvent(guild, RandomTankReason.NoRunningEvent);
				return;
			}

			if (weeklyEvent.StartDate >= lastReset)
			{
				_logger.LogInformation("Weekly winner not announced: the weekly event ({TankName}) started at the last weekly reset and is still running.", weeklyEvent.Tank);
				return;
			}

			if (!EndedAtReset(weeklyEvent, lastReset))
			{
				await StartAfterStoppedEvent(guild, weeklyEvent);
				return;
			}

			await bottestChannel.SendMessageAsync("Het wekelijkse event met de **" + weeklyEvent.Tank + "** is afgelopen.");
			WeeklyEventItem? weeklyEventItemMostDMG = weeklyEvent.WeeklyEventItems.Find(weeklyEventItem => weeklyEventItem.WeeklyEventType == WeeklyEventType.Most_damage);

			if (weeklyEventItemMostDMG == null || string.IsNullOrEmpty(weeklyEventItemMostDMG.Player))
			{
				_logger.LogInformation("Weekly event with the {TankName} finished without participants; the next tank is picked at random.", weeklyEvent.Tank);
				await _weeklyEventService.StartRandomWeeklyEvent(guild, RandomTankReason.NoParticipants);
				return;
			}

			_logger.LogInformation("Weekly event winner: {PlayerName} with the {TankName}.", weeklyEventItemMostDMG.Player, weeklyEvent.Tank);

			if (!await _weeklyEventService.WeHaveAWinner(guild, weeklyEventItemMostDMG, weeklyEvent.Tank))
			{
				await _weeklyEventService.StartRandomWeeklyEvent(guild, RandomTankReason.WinnerNotReachable);
			}
		}
		catch (Exception ex)
		{
			_botState.LastWeeklyWinnerAnnouncement = lastSuccessfull; // Reset the last announce time to the last known good state.
			_logger.LogError(ex, "An error occurred while announcing the weekly winner; it will be retried.");
		}
	}

	/// <summary>
	/// No weekly event ended at the last reset because none was running: the last one ended earlier. A new one is started,
	/// unless someone was asked to choose its tank; then the bot picks one when they have not done so in time.
	/// </summary>
	private async Task StartAfterStoppedEvent(IDiscordGuild guild, WeeklyEvent weeklyEvent)
	{
		if (_botState.WeeklyEventWinner is { UserId: not 0 })
		{
			_logger.LogInformation("Weekly winner not announced: the last weekly event ({TankName}) started on {StartDate:yyyy-MM-dd}, and the next tank is still being chosen.", weeklyEvent.Tank, weeklyEvent.StartDate);
			return;
		}

		_logger.LogInformation("Weekly winner not announced: the last weekly event ({TankName}) started on {StartDate:yyyy-MM-dd}, not in the week before the last weekly reset; a new one is started with a random tank.", weeklyEvent.Tank, weeklyEvent.StartDate);
		await _weeklyEventService!.StartRandomWeeklyEvent(guild, RandomTankReason.NoRunningEvent);
	}

	private async Task StartRandomWeeklyEvent(IDiscordGuild guild, RandomTankReason reason)
	{
		try
		{
			await _weeklyEventService!.StartRandomWeeklyEvent(guild, reason);
		}
		catch (Exception ex)
		{
			_logger.LogError(ex, "An error occurred while starting a new weekly event with a random tank ({Reason}).", reason);
		}
	}
}
