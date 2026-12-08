namespace NLBE_Bot.Helpers;

using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Linq;

/// <summary>
/// The Discord context of an interaction; every ID that is known is added to the logging scope.
/// </summary>
internal readonly record struct InteractionContext(ulong? GuildId = null, ulong? ChannelId = null, ulong? UserId = null, string? Username = null, ulong? MessageId = null);

/// <summary>
/// Logging scopes that tag every log line written while handling one Discord event, command or job, so a single
/// interaction can be followed through all services. The scope applies to every logger in the same async flow.
/// </summary>
internal static class LoggingScopes
{
	public const string EventKey = "Event";
	public const string CorrelationIdKey = "CorrelationId";
	public const string GuildIdKey = "GuildId";
	public const string ChannelIdKey = "ChannelId";
	public const string UserIdKey = "UserId";
	public const string UsernameKey = "Username";
	public const string MessageIdKey = "MessageId";
	public const string CommandKey = "Command";

	public static IDisposable? BeginInteractionScope(this ILogger logger, string eventName, InteractionContext context = default, string? command = null)
	{
		ArgumentNullException.ThrowIfNull(logger);

		InteractionScope state = new()
		{
			[EventKey] = eventName,
			[CorrelationIdKey] = NewCorrelationId()
		};

		AddIfPresent(state, GuildIdKey, context.GuildId);
		AddIfPresent(state, ChannelIdKey, context.ChannelId);
		AddIfPresent(state, UserIdKey, context.UserId);
		AddIfPresent(state, MessageIdKey, context.MessageId);

		if (!string.IsNullOrEmpty(context.Username))
		{
			state[UsernameKey] = context.Username;
		}

		if (!string.IsNullOrEmpty(command))
		{
			state[CommandKey] = command;
		}

		// Typed as a dictionary, so the logger and tests see a plain dictionary of values.
		return logger.BeginScope<Dictionary<string, object>>(state);
	}

	/// <summary>
	/// A short identifier: unique enough to find all lines of one interaction in a day of logs.
	/// </summary>
	public static string NewCorrelationId()
	{
		return Guid.NewGuid().ToString("N")[..8];
	}

	private static void AddIfPresent(InteractionScope state, string key, ulong? value)
	{
		if (value is > 0)
		{
			state[key] = value.Value;
		}
	}
}

/// <summary>
/// The state of an interaction scope. Structured loggers (Serilog, the Discord alerts) read the key/value pairs;
/// the console shows <see cref="ToString"/>, which would otherwise be the type name.
/// </summary>
internal sealed class InteractionScope : Dictionary<string, object>
{
	public override string ToString()
	{
		return string.Join(' ', this.Select(pair => $"{pair.Key}={pair.Value}"));
	}
}
