namespace WorldOfTanksBlitzApi;

using Microsoft.Extensions.Logging;
using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;
using WorldOfTanksBlitzApi.Exceptions;
using WorldOfTanksBlitzApi.Interfaces;

public class BlitzstarsConnection(HttpClient client,
								  ILogger<BlitzstarsConnection> logger,
								  string baseUri) : IBlitzstarsConnection
{
	private readonly HttpClient _httpClient = client ?? throw new ArgumentNullException(nameof(client));
	private readonly ILogger<BlitzstarsConnection> _logger = logger ?? throw new ArgumentNullException(nameof(logger));
	private readonly string _baseUri = baseUri ?? throw new ArgumentNullException(nameof(baseUri));

	public async Task<string> GetAsync(string description, string relativeUrl)
	{
		ArgumentNullException.ThrowIfNull(description);
		ArgumentNullException.ThrowIfNull(relativeUrl);

		string url = _baseUri.TrimEnd(Path.AltDirectorySeparatorChar) + Path.AltDirectorySeparatorChar + relativeUrl.TrimStart(Path.AltDirectorySeparatorChar);
		long started = Stopwatch.GetTimestamp();
		HttpResponseMessage response;

		try
		{
			response = await _httpClient.GetAsync(url);
		}
		catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
		{
			// The caller logs the failure; add the request and its duration so that log says what failed.
			throw new HttpRequestException($"Blitzstars {description} failed after {Stopwatch.GetElapsedTime(started).TotalMilliseconds:F0} ms.", ex);
		}

		using (response)
		{
			double elapsedMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;

			if ((int) response.StatusCode >= 500)
			{
				_logger.LogWarning("Blitzstars {Request} returned {StatusCode} {ReasonPhrase} after {ElapsedMs:F0} ms.", description, (int) response.StatusCode, response.ReasonPhrase, elapsedMs);
				throw new InternalServerErrorException($"Blitzstars {description} returned {(int) response.StatusCode} {response.ReasonPhrase}.");
			}

			if (!response.IsSuccessStatusCode)
			{
				_logger.LogWarning("Blitzstars {Request} rejected the request: {StatusCode} {ReasonPhrase} after {ElapsedMs:F0} ms.", description, (int) response.StatusCode, response.ReasonPhrase, elapsedMs);
				throw new HttpRequestException($"Blitzstars {description} returned {(int) response.StatusCode} {response.ReasonPhrase}.", null, response.StatusCode);
			}

			string content = await response.Content.ReadAsStringAsync();
			_logger.LogDebug("Blitzstars {Request} answered in {ElapsedMs:F0} ms.", description, elapsedMs);
			return content;
		}
	}
}
