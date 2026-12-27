namespace NLBE_Bot.Jobs;

using NLBE_Bot.Interfaces;
using System;
using System.Threading.Tasks;

/// <summary>
/// Backs up the Hall of Fame once a day, and when the bot starts. The commands that change the Hall of Fame make their own
/// backups; this one covers the replays that were added since. Nothing is saved when the Hall of Fame did not change.
/// </summary>
internal class BackUpHallOfFameJob(IHallOfFameService hallOfFameService) : IBackUpHallOfFameJob
{
	private static readonly TimeSpan RetryDelay = TimeSpan.FromHours(1);

	private readonly IHallOfFameService _hallOfFameService = hallOfFameService ?? throw new ArgumentNullException(nameof(hallOfFameService));
	private DateTime _nextRun = DateTime.MinValue;

	public async Task Execute(IDiscordGuild guild, DateTime now)
	{
		if (now < _nextRun)
		{
			return;
		}

		// Set first, so a failure is not repeated on every heartbeat.
		_nextRun = now + RetryDelay;
		await _hallOfFameService.BackUpWhenChanged(guild);
		_nextRun = now.Date.AddDays(1);
	}
}
