namespace NLBE_Bot.Services;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NLBE_Bot.Configuration;
using NLBE_Bot.Interfaces;
using System;
using System.Threading;
using System.Threading.Tasks;

internal class CatchUpService(IGuildMemberEventHandler guildMemberHandler,
							  IMessageEventHandler messageHandler,
							  IHallOfFameService hallOfFameService,
							  ILogger<CatchUpService> logger,
							  IOptions<BotOptions> options) : ICatchUpService
{
	private readonly IGuildMemberEventHandler _guildMemberHandler = guildMemberHandler ?? throw new ArgumentNullException(nameof(guildMemberHandler));
	private readonly IMessageEventHandler _messageHandler = messageHandler ?? throw new ArgumentNullException(nameof(messageHandler));
	private readonly IHallOfFameService _hallOfFameService = hallOfFameService ?? throw new ArgumentNullException(nameof(hallOfFameService));
	private readonly ILogger<CatchUpService> _logger = logger ?? throw new ArgumentNullException(nameof(logger));
	private readonly BotOptions _options = options?.Value ?? throw new ArgumentNullException(nameof(options));

	private int _catchUpRunning;

	public bool IsRunning => Volatile.Read(ref _catchUpRunning) == 1;

	public async Task CatchUpAsync(IDiscordClient discordClient, IDiscordGuild guild, DateTimeOffset now)
	{
		if (guild.Id != _options.ServerId)
		{
			_logger.LogDebug("Catch-up of missed events skipped for guild {GuildId}: it is not the configured server.", guild.Id);
			return;
		}

		if (Interlocked.Exchange(ref _catchUpRunning, 1) == 1)
		{
			_logger.LogDebug("Catch-up of missed events skipped: the previous one is still running.");
			return;
		}

		try
		{
			// Each part logs, and catches, its own errors. Resumed registrations are not awaited: they wait days for an answer.
			await _guildMemberHandler.CatchUpRegistrations(discordClient, guild);
			await _messageHandler.CatchUpRulesAcceptances(guild);
			// Before the replays: a missed tank choice starts the event that the replays may count for.
			await _messageHandler.CatchUpWeeklyEventChoice(guild, now);
			// Before the uploads, which add to the tanks in the Hall of Fame.
			await _hallOfFameService.RenameTanks(guild);
			// Before the uploads: the first time, it starts from the last check of the uploads.
			await _messageHandler.CatchUpReplayResults(guild, now);
			await _messageHandler.CatchUpUploads(guild, now);
			await _messageHandler.CatchUpTournamentSignUps(guild);
			_logger.LogInformation("Catch-up of missed events finished: registrations, rules acceptances, weekly event tank choice, replays and tournament sign-ups checked.");
		}
		catch (Exception ex)
		{
			// The catch-up runs in the background, so an error would otherwise go unnoticed.
			_logger.LogError(ex, "Catch-up of missed events failed; it runs again on the next start or reconnect.");
		}
		finally
		{
			Interlocked.Exchange(ref _catchUpRunning, 0);
		}
	}
}
