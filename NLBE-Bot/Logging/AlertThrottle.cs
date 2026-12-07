namespace NLBE_Bot.Logging;

using System;
using System.Collections.Generic;
using System.Linq;

/// <summary>
/// Decides which alerts are posted: at most <c>maxPerMinute</c> per minute, and the same alert at most once per
/// <c>duplicateWindow</c>. Alerts that are held back are counted, so a summary can say how many were not posted.
/// </summary>
internal sealed class AlertThrottle(int maxPerMinute, TimeSpan duplicateWindow)
{
	private static readonly TimeSpan RateWindow = TimeSpan.FromMinutes(1);

	private readonly int _maxPerMinute = Math.Max(1, maxPerMinute);
	private readonly TimeSpan _duplicateWindow = duplicateWindow < TimeSpan.Zero ? TimeSpan.Zero : duplicateWindow;
	private readonly Dictionary<string, DateTimeOffset> _lastPosted = [];
	private DateTimeOffset _rateWindowStart = DateTimeOffset.MinValue;
	private int _postedInRateWindow;

	/// <summary>
	/// The number of alerts held back since the last call to <see cref="TakeSuppressed"/>.
	/// </summary>
	public int Suppressed
	{
		get; private set;
	}

	public bool ShouldPost(Alert alert, DateTimeOffset now)
	{
		if (now - _rateWindowStart >= RateWindow)
		{
			_rateWindowStart = now;
			_postedInRateWindow = 0;
		}

		if ((_lastPosted.TryGetValue(alert.DuplicateKey, out DateTimeOffset lastPosted) && now - lastPosted < _duplicateWindow) ||
			_postedInRateWindow >= _maxPerMinute)
		{
			Suppressed++;
			return false;
		}

		_postedInRateWindow++;
		_lastPosted[alert.DuplicateKey] = now;
		RemoveExpired(now);
		return true;
	}

	/// <summary>
	/// Returns the number of held back alerts and resets it.
	/// </summary>
	public int TakeSuppressed()
	{
		int suppressed = Suppressed;
		Suppressed = 0;
		return suppressed;
	}

	private void RemoveExpired(DateTimeOffset now)
	{
		foreach (string key in _lastPosted.Where(entry => now - entry.Value >= _duplicateWindow).Select(entry => entry.Key).ToList())
		{
			_lastPosted.Remove(key);
		}
	}
}
