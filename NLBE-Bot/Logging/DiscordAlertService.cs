namespace NLBE_Bot.Logging;

using DSharpPlus.Entities;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NLBE_Bot.Configuration;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Models;
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;

/// <summary>
/// Posts queued alerts in the alert channel (by default Bot Test), limited by <see cref="AlertThrottle"/>.
/// Alerts wait in the queue until the bot is connected to the server.
/// </summary>
internal sealed class DiscordAlertService(AlertQueue queue,
										  IDiscordClient discordClient,
										  IOptions<BotOptions> botOptions,
										  IOptionsMonitor<AlertsOptions> alertsOptions,
										  ILogger<DiscordAlertService> logger) : BackgroundService
{
	internal const int MaxDescriptionLength = 2000;
	internal static readonly TimeSpan ConnectionPollInterval = TimeSpan.FromSeconds(5);
	internal static readonly TimeSpan SummaryInterval = TimeSpan.FromMinutes(1);

	private readonly AlertQueue _queue = queue ?? throw new ArgumentNullException(nameof(queue));
	private readonly IDiscordClient _discordClient = discordClient ?? throw new ArgumentNullException(nameof(discordClient));
	private readonly BotOptions _botOptions = botOptions?.Value ?? throw new ArgumentNullException(nameof(botOptions));
	private readonly IOptionsMonitor<AlertsOptions> _alertsOptions = alertsOptions ?? throw new ArgumentNullException(nameof(alertsOptions));
	private readonly ILogger<DiscordAlertService> _logger = logger ?? throw new ArgumentNullException(nameof(logger));
	private AlertThrottle? _throttle;

	[ExcludeFromCodeCoverage(Justification = "Long-running loop; the steps it calls are tested.")]
	protected override async Task ExecuteAsync(CancellationToken stoppingToken)
	{
		try
		{
			while (!stoppingToken.IsCancellationRequested)
			{
				await ProcessNextAsync(SummaryInterval, stoppingToken);
			}
		}
		catch (OperationCanceledException)
		{
			// The bot is stopping.
		}
	}

	/// <summary>
	/// Posts the next alert, or a summary of held back alerts when none arrives within <paramref name="summaryInterval"/>.
	/// Only throws when the bot is stopping: a failing BackgroundService would stop the whole host, and with it the bot.
	/// </summary>
	internal async Task ProcessNextAsync(TimeSpan summaryInterval, CancellationToken stoppingToken)
	{
		using CancellationTokenSource summaryTimeout = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
		summaryTimeout.CancelAfter(summaryInterval);

		try
		{
			Alert alert = await _queue.Reader.ReadAsync(summaryTimeout.Token);
			await WaitUntilConnectedAsync(stoppingToken);
			await ProcessAsync(alert, DateTimeOffset.Now);
		}
		catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested)
		{
			// No alert for a while: report alerts that were held back, if any.
			await PostSummaryAsync();
		}
		catch (Exception ex) when (ex is not OperationCanceledException)
		{
			// Logged from the NLBE_Bot.Logging namespace, so this is never alerted itself.
			_logger.LogError(ex, "Alert could not be processed and is dropped; alerting continues.");
		}
	}

	[ExcludeFromCodeCoverage(Justification = "Polling loop; IsConnected is tested.")]
	private async Task WaitUntilConnectedAsync(CancellationToken stoppingToken)
	{
		while (!IsConnected())
		{
			await Task.Delay(ConnectionPollInterval, stoppingToken);
		}
	}

	internal bool IsConnected()
	{
		try
		{
			return _discordClient.Guilds.ContainsKey(_botOptions.ServerId);
		}
		catch (Exception)
		{
			return false; // The client is not connected yet.
		}
	}

	/// <summary>
	/// Posts the alert unless the throttle holds it back. Never throws: a failure is logged, not alerted.
	/// </summary>
	internal async Task ProcessAsync(Alert alert, DateTimeOffset now)
	{
		AlertsOptions options = _alertsOptions.CurrentValue;
		_throttle ??= new AlertThrottle(options.MaxAlertsPerMinute, TimeSpan.FromMinutes(options.DuplicateWindowInMinutes));

		if (!options.Enabled || !_throttle.ShouldPost(alert, now))
		{
			return;
		}

		await PostAsync(CreateEmbed(alert, _throttle.TakeSuppressed()));
	}

	/// <summary>
	/// Posts how many alerts were held back since the last posted alert, if any.
	/// </summary>
	internal async Task PostSummaryAsync()
	{
		int suppressed = _throttle?.TakeSuppressed() ?? 0;

		if (suppressed == 0 || !_alertsOptions.CurrentValue.Enabled || !IsConnected())
		{
			return;
		}

		await PostAsync(new DiscordEmbedWrapper(new DiscordEmbedBuilder
		{
			Title = "Meldingen onderdrukt",
			Description = $"{suppressed} melding(en) zijn niet geplaatst omdat ze herhaald werden of er te veel tegelijk waren. Zie de logbestanden voor de details.",
			Color = DiscordColor.Gray,
			Timestamp = DateTimeOffset.Now
		}.Build()));
	}

	private async Task PostAsync(IDiscordEmbed embed)
	{
		ulong channelId = _alertsOptions.CurrentValue.ChannelId != 0 ? _alertsOptions.CurrentValue.ChannelId : _botOptions.ChannelIds.BotTest;
		AlertQueue.IsSending = true;

		try
		{
			IDiscordGuild guild = _discordClient.Guilds[_botOptions.ServerId];
			IDiscordChannel? channel = guild.GetChannel(channelId);

			if (channel == null)
			{
				_logger.LogWarning("Alert not posted: channel {ChannelId} not found.", channelId);
				return;
			}

			await channel.SendMessageAsync(embed);
		}
		catch (Exception ex)
		{
			_logger.LogWarning(ex, "Alert could not be posted in channel {ChannelId}.", channelId);
		}
		finally
		{
			AlertQueue.IsSending = false;
		}
	}

	internal static IDiscordEmbed CreateEmbed(Alert alert, int suppressedBefore)
	{
		string description = alert.Message;

		if (alert.ExceptionType != null)
		{
			description += $"\n```{alert.ExceptionType}: {alert.ExceptionMessage}```";
		}

		if (description.Length > MaxDescriptionLength)
		{
			description = description[..(MaxDescriptionLength - 1)] + "…";
		}

		DiscordEmbedBuilder builder = new()
		{
			Title = $"{GetLevelLabel(alert.Level)} in {GetShortCategory(alert.Category)}",
			Description = description,
			Color = alert.Level >= LogLevel.Error ? DiscordColor.Red : DiscordColor.Orange,
			Timestamp = alert.Timestamp
		};

		List<(string Name, string? Value)> fields =
		[
			("Gebeurtenis", alert.Event),
			("Correlatie-ID", alert.CorrelationId),
			("Logbestand", $"logs\\nlbe-bot-{alert.Timestamp:yyyyMMdd}.log"),
		];

		foreach ((string name, string? value) in fields)
		{
			if (!string.IsNullOrEmpty(value))
			{
				builder.AddField(name, value, true);
			}
		}

		if (suppressedBefore > 0)
		{
			builder.WithFooter($"{suppressedBefore} eerdere melding(en) onderdrukt.");
		}

		return new DiscordEmbedWrapper(builder.Build());
	}

	private static string GetLevelLabel(LogLevel level)
	{
		return level switch
		{
			LogLevel.Critical => "🛑 Kritieke fout",
			LogLevel.Error => "❌ Fout",
			LogLevel.Warning => "⚠️ Waarschuwing",
			_ => "ℹ️ Melding"
		};
	}

	private static string GetShortCategory(string category)
	{
		int lastDot = category.LastIndexOf('.');
		return lastDot >= 0 ? category[(lastDot + 1)..] : category;
	}
}
