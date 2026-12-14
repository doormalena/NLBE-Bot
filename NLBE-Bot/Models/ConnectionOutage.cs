namespace NLBE_Bot.Models;

using System;

/// <summary>
/// A period in which the bot had no gateway connection to Discord.
/// </summary>
internal sealed record ConnectionOutage(DateTimeOffset From, DateTimeOffset To)
{
	public TimeSpan Duration => To - From;

	/// <summary>
	/// Combines this outage with a later one, from the start of the first to the end of the last.
	/// </summary>
	public ConnectionOutage CombineWith(ConnectionOutage? other)
	{
		if (other == null)
		{
			return this;
		}

		DateTimeOffset from = From < other.From ? From : other.From;
		DateTimeOffset to = To > other.To ? To : other.To;
		return new(from, to);
	}
}
