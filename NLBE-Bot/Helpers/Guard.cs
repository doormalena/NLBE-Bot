namespace NLBE_Bot.Helpers;

using Microsoft.Extensions.Logging;
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;

internal static class Guard
{
	private static readonly ConditionalWeakTable<ILogger, ConcurrentDictionary<string, bool>> _reported = [];

	/// <summary>
	/// Checks if the given object is null. If so, logs it and returns true.
	/// Otherwise, assigns the object to the out parameter and returns false.
	/// </summary>
	/// <remarks>
	/// A missing configured channel or role needs a moderator, so the first time a name is missing it is logged as an error (an alert in Bot Notifications).
	/// It is checked again on every event, so later occurrences are warnings: the alert is not repeated.
	/// </remarks>
	public static bool ReturnIfNull<T>(T? obj, ILogger logger, string name, out T result)
		where T : class
	{
		if (obj == null)
		{
			bool firstTime = _reported.GetOrCreateValue(logger).TryAdd(name, true);
			logger.Log(firstTime ? LogLevel.Error : LogLevel.Warning, "{Name} is missing; the action is skipped. Check its configured ID.", name);
			result = null!;
			return true;
		}

		result = obj;
		return false;
	}
}
