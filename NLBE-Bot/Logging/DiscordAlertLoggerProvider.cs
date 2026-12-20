namespace NLBE_Bot.Logging;

using DSharpPlus;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NLBE_Bot.Configuration;
using NLBE_Bot.Helpers;
using System;
using System.Collections.Generic;
using System.Linq;

/// <summary>
/// A logging provider that queues log entries at or above <see cref="AlertsOptions.MinimumLevel"/> for
/// <see cref="DiscordAlertService"/>, which posts them in Discord. Logging itself never waits for Discord.
/// </summary>
[ProviderAlias("DiscordAlerts")]
internal sealed class DiscordAlertLoggerProvider(AlertQueue queue, IOptionsMonitor<AlertsOptions> options) : ILoggerProvider, ISupportExternalScope
{
	// Log entries about posting alerts are not alerted themselves, to prevent loops.
	private static readonly string OwnNamespace = typeof(DiscordAlertLoggerProvider).Namespace!;

	private readonly AlertQueue _queue = queue ?? throw new ArgumentNullException(nameof(queue));
	private readonly IOptionsMonitor<AlertsOptions> _options = options ?? throw new ArgumentNullException(nameof(options));
	private IExternalScopeProvider? _scopeProvider;

	public ILogger CreateLogger(string categoryName)
	{
		return new DiscordAlertLogger(categoryName, this);
	}

	public void SetScopeProvider(IExternalScopeProvider scopeProvider)
	{
		_scopeProvider = scopeProvider;
	}

	public void Dispose()
	{
		// Nothing to dispose: the queue is owned by the service container.
	}

	internal bool IsEnabled(string category, LogLevel level)
	{
		AlertsOptions alertsOptions = _options.CurrentValue;

		return alertsOptions.Enabled &&
			   level != LogLevel.None &&
			   level >= alertsOptions.MinimumLevel &&
			   !AlertQueue.IsSending &&
			   !category.StartsWith(OwnNamespace, StringComparison.Ordinal);
	}

	/// <summary>
	/// DSharpPlus logs a rate-limited request as an error, but waits and sends it again by itself; it logs a closed
	/// connection as critical, even when it reconnects by itself; and it logs a failed connection attempt as an error only when
	/// it tries again (for example after a failed DNS lookup right after a connection loss). None of these is alerted: a close
	/// that DSharpPlus does not recover from is alerted by <see cref="EventHandlers.BotEventHandler"/> instead, and a connection
	/// loss that lasts longer than <c>Alerts:OutageThresholdInSeconds</c> by <see cref="DiscordAlertService"/>.
	/// An empty gateway message (for example right after a network stall) makes DSharpPlus throw a
	/// <see cref="NullReferenceException"/> in <c>HandleSocketMessageAsync</c> before it reads any event; it logs and skips it,
	/// and no event is lost, so that is not alerted either. Other socket receive failures are, because an event may be lost.
	/// </summary>
	internal static bool IsHandledByDSharpPlus(string category, EventId eventId, Exception? exception = null)
	{
		if (!category.StartsWith("DSharpPlus", StringComparison.Ordinal))
		{
			return false;
		}

		return eventId == LoggerEvents.RatelimitHit ||
			   eventId == LoggerEvents.ConnectionClose ||
			   eventId == LoggerEvents.ConnectionFailure ||
			   (eventId == LoggerEvents.WebSocketReceiveFailure && IsEmptyGatewayMessage(exception));
	}

	/// <summary>
	/// Whether the exception is DSharpPlus failing on an empty gateway message: a <see cref="NullReferenceException"/> thrown
	/// directly in <c>DiscordClient.HandleSocketMessageAsync</c> (the deserialized payload is null), not in an event it dispatches.
	/// </summary>
	internal static bool IsEmptyGatewayMessage(Exception? exception)
	{
		if (exception is not NullReferenceException || string.IsNullOrEmpty(exception.StackTrace))
		{
			return false;
		}

		string topFrame = exception.StackTrace.Split('\n', 2)[0];
		return topFrame.Contains("DSharpPlus.DiscordClient.HandleSocketMessageAsync(", StringComparison.Ordinal);
	}

	internal void Enqueue(string category, LogLevel level, string message, string template, Exception? exception)
	{
		string? eventName = null;
		string? correlationId = null;

		// The innermost scope wins, so a job's scope is reported rather than an outer one.
		_scopeProvider?.ForEachScope((scope, _) =>
		{
			if (scope is IEnumerable<KeyValuePair<string, object>> values)
			{
				foreach (KeyValuePair<string, object> value in values)
				{
					if (value.Key == LoggingScopes.EventKey)
					{
						eventName = value.Value?.ToString();
					}
					else if (value.Key == LoggingScopes.CorrelationIdKey)
					{
						correlationId = value.Value?.ToString();
					}
				}
			}
		}, (object?) null);

		Exception? innermost = exception?.GetBaseException();
		_queue.TryEnqueue(new Alert(DateTimeOffset.Now, level, category, message, template, innermost?.GetType().Name, innermost?.Message, eventName, correlationId));
	}

	private sealed class DiscordAlertLogger(string category, DiscordAlertLoggerProvider provider) : ILogger
	{
		public IDisposable? BeginScope<TState>(TState state) where TState : notnull
		{
			// Scopes are kept by the logger factory's external scope provider (see SetScopeProvider).
			return null;
		}

		public bool IsEnabled(LogLevel logLevel)
		{
			return provider.IsEnabled(category, logLevel);
		}

		public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
		{
			if (!IsEnabled(logLevel) || IsHandledByDSharpPlus(category, eventId, exception))
			{
				return;
			}

			string message = formatter(state, exception);
			string template = state is IEnumerable<KeyValuePair<string, object?>> values
				? values.FirstOrDefault(value => value.Key == "{OriginalFormat}").Value as string ?? message
				: message;

			provider.Enqueue(category, logLevel, message, template, exception);
		}
	}
}
