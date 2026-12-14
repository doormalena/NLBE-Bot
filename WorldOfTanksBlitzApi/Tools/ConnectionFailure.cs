namespace WorldOfTanksBlitzApi.Tools;

using System;
using System.Net.Http;
using System.Threading.Tasks;

/// <summary>
/// Adds what was called to a network failure, so the log of whoever handles it says which site and endpoint failed.
/// </summary>
internal static class ConnectionFailure
{
	/// <summary>
	/// Wraps a failed or timed-out request in an exception of the same type (so callers can still catch it by type),
	/// with the given message and the original exception as the inner exception.
	/// </summary>
	public static Exception WithContext(Exception exception, string message)
	{
		return exception is HttpRequestException httpException
			? new HttpRequestException(message, httpException, httpException.StatusCode)
			: new TaskCanceledException(message, exception);
	}
}
