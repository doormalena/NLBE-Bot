namespace NLBE_Bot.Helpers;

using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;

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

	public static IDisposable? BeginInteractionScope(this ILogger logger,
													 string eventName,
													 ulong? guildId = null,
													 ulong? channelId = null,
													 ulong? userId = null,
													 string? username = null,
													 ulong? messageId = null,
													 string? command = null)
	{
		ArgumentNullException.ThrowIfNull(logger);

		Dictionary<string, object> state = new()
		{
			[EventKey] = eventName,
			[CorrelationIdKey] = NewCorrelationId()
		};

		AddIfPresent(state, GuildIdKey, guildId);
		AddIfPresent(state, ChannelIdKey, channelId);
		AddIfPresent(state, UserIdKey, userId);
		AddIfPresent(state, MessageIdKey, messageId);

		if (!string.IsNullOrEmpty(username))
		{
			state[UsernameKey] = username;
		}

		if (!string.IsNullOrEmpty(command))
		{
			state[CommandKey] = command;
		}

		return logger.BeginScope(state);
	}

	/// <summary>
	/// A short identifier: unique enough to find all lines of one interaction in a day of logs.
	/// </summary>
	public static string NewCorrelationId()
	{
		return Guid.NewGuid().ToString("N")[..8];
	}

	private static void AddIfPresent(Dictionary<string, object> state, string key, ulong? value)
	{
		if (value is > 0)
		{
			state[key] = value.Value;
		}
	}
}
