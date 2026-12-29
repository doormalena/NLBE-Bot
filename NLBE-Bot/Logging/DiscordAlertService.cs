namespace NLBE_Bot.Logging;

using DSharpPlus.Entities;
using DSharpPlus.Exceptions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NLBE_Bot.Configuration;
using NLBE_Bot.Helpers;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Models;
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

/// <summary>
/// Posts queued alerts in the alert channel (by default Bot Notifications), limited by <see cref="AlertThrottle"/>.
/// Alerts wait in the queue until the bot is connected to the server. Alerts raised while the connection is lost, or that
/// could not be posted because Discord could not be reached, are kept and posted as one summary once the connection is back.
/// </summary>
internal sealed class DiscordAlertService(AlertQueue queue,
										  IDiscordClient discordClient,
										  IDiscordConnectionState connectionState,
										  IOptions<BotOptions> botOptions,
										  IOptionsMonitor<AlertsOptions> alertsOptions,
										  ILogger<DiscordAlertService> logger) : BackgroundService
{
	internal const int MaxDescriptionLength = 2000;
	internal static readonly TimeSpan ConnectionPollInterval = TimeSpan.FromSeconds(5);
	internal static readonly TimeSpan SummaryInterval = TimeSpan.FromMinutes(1);
	internal const int MaxKeptAlerts = 50;
	private const int MaxSummaryLineLength = 300;

	private readonly AlertQueue _queue = queue ?? throw new ArgumentNullException(nameof(queue));
	private readonly IDiscordClient _discordClient = discordClient ?? throw new ArgumentNullException(nameof(discordClient));
	private readonly IDiscordConnectionState _connectionState = connectionState ?? throw new ArgumentNullException(nameof(connectionState));
	private readonly BotOptions _botOptions = botOptions?.Value ?? throw new ArgumentNullException(nameof(botOptions));
	private readonly IOptionsMonitor<AlertsOptions> _alertsOptions = alertsOptions ?? throw new ArgumentNullException(nameof(alertsOptions));
	private readonly ILogger<DiscordAlertService> _logger = logger ?? throw new ArgumentNullException(nameof(logger));
	private readonly List<Alert> _kept = [];
	private int _keptOverflow;
	private ConnectionOutage? _outage;
	private DateTimeOffset _nextKeptAttempt = DateTimeOffset.MinValue;
	private AlertThrottle? _throttle;

	private enum PostResult
	{
		Posted,
		Dropped,
		Failed
	}

	/// <summary>
	/// The number of alerts kept to be posted after a connection loss, including those beyond <see cref="MaxKeptAlerts"/>.
	/// </summary>
	internal int KeptCount => _kept.Count + _keptOverflow;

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
		// While alerts or an outage wait to be reported, look often whether the connection is back.
		summaryTimeout.CancelAfter(HasSomethingToReport() ? ConnectionPollInterval : summaryInterval);

		try
		{
			await PostKeptAsync(DateTimeOffset.Now);
			Alert alert = await _queue.Reader.ReadAsync(summaryTimeout.Token);

			if (!_connectionState.IsConnected && _connectionState.HasBeenConnected)
			{
				// The connection is lost: keep the alert for the summary after the reconnect.
				Keep(alert);
				return;
			}

			await WaitUntilConnectedAsync(stoppingToken);
			await PostKeptAsync(DateTimeOffset.Now);
			await ProcessAsync(alert, DateTimeOffset.Now);
		}
		catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested)
		{
			// No alert for a while: report alerts that were held back, if any.
			await PostKeptAsync(DateTimeOffset.Now);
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
			// The guild cache stays filled while the connection is lost, so it only tells whether the server is available.
			return _connectionState.IsConnected && _discordClient.Guilds.ContainsKey(_botOptions.ServerId);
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

		if (await PostAsync(CreateEmbed(alert, _throttle.TakeSuppressed())) == PostResult.Failed)
		{
			Keep(alert);
		}
	}

	private bool HasSomethingToReport()
	{
		return KeptCount > 0 || _outage != null || _connectionState is { IsConnected: false, HasBeenConnected: true };
	}

	/// <summary>
	/// Keeps an alert to post after the reconnect, in order. Beyond <see cref="MaxKeptAlerts"/> alerts are only counted.
	/// </summary>
	internal void Keep(Alert alert)
	{
		if (!_alertsOptions.CurrentValue.Enabled)
		{
			return;
		}

		if (_kept.Count < MaxKeptAlerts)
		{
			_kept.Add(alert);
		}
		else
		{
			_keptOverflow++;
		}
	}

	/// <summary>
	/// Once the connection is back, posts the kept alerts and the connection loss as one summary. A connection loss without
	/// alerts is only reported when it lasted at least <see cref="AlertsOptions.OutageThresholdInSeconds"/>. When posting
	/// fails again, the alerts stay kept and the next attempt is a minute later.
	/// </summary>
	internal async Task PostKeptAsync(DateTimeOffset now)
	{
		_outage = _connectionState.TakeOutage()?.CombineWith(_outage) ?? _outage;

		if ((KeptCount == 0 && _outage == null) || !IsConnected() || now < _nextKeptAttempt)
		{
			return;
		}

		AlertsOptions options = _alertsOptions.CurrentValue;
		bool reportOutage = _outage != null && _outage.Duration >= TimeSpan.FromSeconds(options.OutageThresholdInSeconds);

		if (options.Enabled && (KeptCount > 0 || reportOutage))
		{
			PostResult result = await PostAsync(CreateKeptSummaryEmbed(_kept, _keptOverflow, _outage, now));

			if (result == PostResult.Failed)
			{
				_nextKeptAttempt = now + SummaryInterval;
				return;
			}

			if (result == PostResult.Posted)
			{
				_logger.LogInformation("Posted {AlertCount} alert(s) kept during a connection loss of {Duration}.", KeptCount, _outage?.Duration ?? TimeSpan.Zero);
			}
		}

		_kept.Clear();
		_keptOverflow = 0;
		_outage = null;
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
			Color = MessageStyle.GetColor(MessageSeverity.Information),
			Timestamp = DateTimeOffset.Now
		}.Build()));
	}

	private async Task<PostResult> PostAsync(IDiscordEmbed embed)
	{
		ulong channelId = _alertsOptions.CurrentValue.ChannelId != 0 ? _alertsOptions.CurrentValue.ChannelId : _botOptions.ChannelIds.BotNotifications;
		AlertQueue.IsSending = true;

		try
		{
			IDiscordGuild guild = _discordClient.Guilds[_botOptions.ServerId];
			IDiscordChannel? channel = guild.GetChannel(channelId);

			if (channel == null)
			{
				_logger.LogWarning("Alert not posted: channel {ChannelId} not found.", channelId);
				return PostResult.Dropped;
			}

			await channel.SendMessageAsync(embed);
			return PostResult.Posted;
		}
		catch (Exception ex) when (IsPermanentFailure(ex))
		{
			_logger.LogWarning(ex, "Alert could not be posted in channel {ChannelId} and is dropped.", channelId);
			return PostResult.Dropped;
		}
		catch (Exception ex)
		{
			// E.g. no network or Discord is down: try again later.
			_logger.LogWarning(ex, "Alert could not be posted in channel {ChannelId}; it is kept and posted later.", channelId);
			return PostResult.Failed;
		}
		finally
		{
			AlertQueue.IsSending = false;
		}
	}

	/// <summary>
	/// A failure that posting again will not solve: no access to the channel, or Discord rejects the message.
	/// </summary>
	internal static bool IsPermanentFailure(Exception exception)
	{
		return exception is UnauthorizedException or NotFoundException or BadRequestException or RequestSizeException or UnauthorizedAccessException or ArgumentException;
	}

	internal static IDiscordEmbed CreateKeptSummaryEmbed(IReadOnlyList<Alert> kept, int overflow, ConnectionOutage? outage, DateTimeOffset now)
	{
		int total = kept.Count + overflow;
		StringBuilder description = new(outage != null
			? $"Tijdens het verbindingsverlies van {outage.From:HH:mm:ss} tot {outage.To:HH:mm:ss} ({FormatDuration(outage.Duration)}): {total} melding(en)."
			: $"{total} melding(en) konden eerder niet geplaatst worden.");
		int hidden = 0;

		// The same alert is listed once, with how often it occurred.
		foreach (IGrouping<string, Alert> group in kept.GroupBy(alert => alert.DuplicateKey))
		{
			string line = "\n" + FormatSummaryLine(group.First(), group.Count());

			// Once a line does not fit, the later ones are not shown either, so the list stays in order.
			if (hidden > 0 || description.Length + line.Length > MaxDescriptionLength - 100)
			{
				hidden += group.Count();
				continue;
			}

			description.Append(line);
		}

		int notShown = hidden + overflow;
		MessageSeverity severity = GetSeverity(kept.Count > 0 ? kept.Max(alert => alert.Level) : LogLevel.Warning);

		if (notShown > 0)
		{
			description.Append($"\n\n{notShown} melding(en) niet getoond; zie het logbestand.");
		}

		DiscordEmbedBuilder builder = new()
		{
			Title = MessageStyle.AddSymbol(severity, outage != null ? "Verbinding met Discord hersteld" : "Eerder niet geplaatste meldingen"),
			Description = description.ToString(),
			Color = MessageStyle.GetColor(severity),
			Timestamp = now
		};
		builder.AddField("Logbestand", $"logs\\nlbe-bot-{(outage?.From ?? (kept.Count > 0 ? kept[0].Timestamp : now)):yyyyMMdd}.log", true);

		return new DiscordEmbedWrapper(builder.Build());
	}

	private static string FormatSummaryLine(Alert alert, int count)
	{
		string line = $"`{alert.Timestamp:HH:mm:ss}` {GetLevelLabel(alert.Level)} in {GetShortCategory(alert.Category)}: {alert.Message}";

		if (alert.ExceptionType != null)
		{
			line += $" ({alert.ExceptionType})";
		}

		if (line.Length > MaxSummaryLineLength)
		{
			line = line[..(MaxSummaryLineLength - 1)] + "…";
		}

		if (count > 1)
		{
			line += $" ({count}×)";
		}

		List<string?> scope = [alert.Event, alert.CorrelationId];
		string ids = string.Join(" ", scope.Where(value => !string.IsNullOrEmpty(value)));
		return ids.Length > 0 ? $"{line} — {ids}" : line;
	}

	internal static string FormatDuration(TimeSpan duration)
	{
		if (duration < TimeSpan.FromMinutes(1))
		{
			return $"{(int) duration.TotalSeconds} s";
		}

		return duration < TimeSpan.FromHours(1)
			? $"{(int) duration.TotalMinutes} min {duration.Seconds} s"
			: $"{(int) duration.TotalHours} u {duration.Minutes} min";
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
			Color = MessageStyle.GetColor(GetSeverity(alert.Level)),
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

	private static MessageSeverity GetSeverity(LogLevel level)
	{
		return level switch
		{
			>= LogLevel.Error => MessageSeverity.Error,
			LogLevel.Warning => MessageSeverity.Warning,
			_ => MessageSeverity.Information
		};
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
