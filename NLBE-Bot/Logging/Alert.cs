namespace NLBE_Bot.Logging;

using Microsoft.Extensions.Logging;
using System;

/// <summary>
/// A log entry to be posted in Discord.
/// </summary>
/// <param name="Template">The message template (without values), used to recognise repeated alerts.</param>
/// <param name="Event">The event, command or job being handled, from the logging scope.</param>
/// <param name="CorrelationId">The correlation ID from the logging scope, to find the full trace in the log file.</param>
internal sealed record Alert(DateTimeOffset Timestamp,
							 LogLevel Level,
							 string Category,
							 string Message,
							 string Template,
							 string? ExceptionType,
							 string? ExceptionMessage,
							 string? Event,
							 string? CorrelationId)
{
	/// <summary>
	/// Alerts with the same key are duplicates of each other.
	/// </summary>
	public string DuplicateKey => $"{Category}|{Template}|{ExceptionType}";
}
