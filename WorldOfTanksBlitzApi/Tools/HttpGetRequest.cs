namespace WorldOfTanksBlitzApi.Tools;

using Microsoft.Extensions.Logging;
using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;
using WorldOfTanksBlitzApi.Exceptions;

/// <summary>
/// Sends a GET request to a third-party site and reads the response, with the logging and errors of the connections:
/// each call at Debug, server errors and rejected requests at Warning.
/// </summary>
internal static class HttpGetRequest
{
	/// <param name="api">The name of the site in logs and exception messages, e.g. "Blitzstars".</param>
	/// <param name="description">A fixed description of the request, logged instead of the URL.</param>
	/// <param name="read">Reads the content of a successful response.</param>
	public static async Task<T> SendAsync<T>(HttpClient client, ILogger logger, string api, string baseUri, string description, string relativeUrl, Func<HttpContent, Task<T>> read)
	{
		ArgumentNullException.ThrowIfNull(description);
		ArgumentNullException.ThrowIfNull(relativeUrl);

		string url = baseUri.TrimEnd(Path.AltDirectorySeparatorChar) + Path.AltDirectorySeparatorChar + relativeUrl.TrimStart(Path.AltDirectorySeparatorChar);
		long started = Stopwatch.GetTimestamp();
		HttpResponseMessage response;

		try
		{
			response = await client.GetAsync(url);
		}
		catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
		{
			// The caller logs the failure; add the request and its duration so that log says what failed.
			throw new HttpRequestException($"{api} {description} failed after {Stopwatch.GetElapsedTime(started).TotalMilliseconds:F0} ms.", ex);
		}

		using (response)
		{
			double elapsedMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;

			if ((int) response.StatusCode >= 500)
			{
				logger.LogWarning("{Api} {Request} returned {StatusCode} {ReasonPhrase} after {ElapsedMs:F0} ms.", api, description, (int) response.StatusCode, response.ReasonPhrase, elapsedMs);
				throw new InternalServerErrorException($"{api} {description} returned {(int) response.StatusCode} {response.ReasonPhrase}.");
			}

			if (!response.IsSuccessStatusCode)
			{
				logger.LogWarning("{Api} {Request} rejected the request: {StatusCode} {ReasonPhrase} after {ElapsedMs:F0} ms.", api, description, (int) response.StatusCode, response.ReasonPhrase, elapsedMs);
				throw new HttpRequestException($"{api} {description} returned {(int) response.StatusCode} {response.ReasonPhrase}.", null, response.StatusCode);
			}

			T content = await read(response.Content);
			logger.LogDebug("{Api} {Request} answered in {ElapsedMs:F0} ms.", api, description, elapsedMs);
			return content;
		}
	}
}
