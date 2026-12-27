namespace NLBE_Bot.Services;

using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System;
using System.Threading;
using System.Threading.Tasks;
using WorldOfTanksBlitzApi.Interfaces;

/// <summary>
/// Keeps the copy of the BlitzKit tank definitions fresh in the background, so looking up a tank does not wait for BlitzKit.
/// </summary>
internal class BlitzKitRefreshService(IBlitzKitRepository blitzKitRepository, ILogger<BlitzKitRefreshService> logger) : BackgroundService
{
	private readonly IBlitzKitRepository _blitzKitRepository = blitzKitRepository ?? throw new ArgumentNullException(nameof(blitzKitRepository));
	private readonly ILogger<BlitzKitRefreshService> _logger = logger ?? throw new ArgumentNullException(nameof(logger));

	/// <summary>
	/// How often is checked whether the copy is a day old. Shorter than a day, so a failed download is tried again soon.
	/// </summary>
	internal TimeSpan CheckInterval { get; init; } = TimeSpan.FromHours(1);

	protected override async Task ExecuteAsync(CancellationToken stoppingToken)
	{
		while (!stoppingToken.IsCancellationRequested)
		{
			try
			{
				await _blitzKitRepository.RefreshAsync().WaitAsync(stoppingToken);
			}
			catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
			{
				// An exception that leaves a background service stops the whole bot.
				_logger.LogError(ex, "Unexpected error while refreshing the BlitzKit tank definitions; trying again in {Interval}.", CheckInterval);
			}

			await Task.Delay(CheckInterval, stoppingToken);
		}
	}
}
