namespace NLBE_Bot.Models;

using System;
using System.Threading;

/// <summary>
/// Makes the bot wait longer and longer when its connections to Discord keep closing soon after they are made. DSharpPlus only
/// waits 5 seconds between two logins, and Discord resets the token of a bot that logs in more than 1000 times a day.
/// The first reconnect never waits.
/// </summary>
internal sealed class ReconnectDelay(TimeSpan firstDelay, TimeSpan longestDelay)
{
	private readonly Lock _lock = new();
	private int _shortConnections;
	private TimeSpan _next;

	/// <summary>
	/// A connection that lasted at least as long as the longest delay is a good one, so the next close starts from the beginning.
	/// </summary>
	public void ConnectionClosed(TimeSpan lifetime)
	{
		lock (_lock)
		{
			_shortConnections = lifetime >= longestDelay ? 0 : _shortConnections + 1;
			_next = _shortConnections < 2 ? TimeSpan.Zero : TimeSpan.FromTicks((long) Math.Min(firstDelay.Ticks * Math.Pow(2, _shortConnections - 2), longestDelay.Ticks));
		}
	}

	/// <summary>
	/// Returns how long to wait before the next connection, once: DSharpPlus itself waits between failed attempts to connect.
	/// </summary>
	public TimeSpan Take()
	{
		lock (_lock)
		{
			TimeSpan next = _next;
			_next = TimeSpan.Zero;
			return next;
		}
	}
}
