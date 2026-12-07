namespace NLBE_Bot.Helpers;

using Microsoft.Extensions.Logging;
using NLBE_Bot.Interfaces;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net.Http;
using System.Threading.Tasks;

internal class ApiRequester(HttpClient client, ILogger<ApiRequester> logger) : IApiRequester
{
	private readonly HttpClient _client = client ?? throw new ArgumentNullException(nameof(client));
	private readonly ILogger<ApiRequester> _logger = logger ?? throw new ArgumentNullException(nameof(logger));

	public async Task<string> GetRequest(string url, Dictionary<string, string>? parameters = null)
	{
		// The query string can contain the application ID, so only the address without it is logged.
		string loggedUrl = Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) ? uri.GetLeftPart(UriPartial.Path) : "(invalid url)";

		// Headers are set per request: adding them to the shared client's default headers would add them again on every call.
		using HttpRequestMessage request = new(HttpMethod.Get, url);

		foreach (KeyValuePair<string, string> parameter in parameters ?? [])
		{
			request.Headers.Add(parameter.Key, parameter.Value);
		}

		long started = Stopwatch.GetTimestamp();

		try
		{
			using HttpResponseMessage response = await _client.SendAsync(request);
			string content = await response.Content.ReadAsStringAsync();
			double elapsedMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;

			if (response.IsSuccessStatusCode)
			{
				_logger.LogDebug("GET {Url} returned {StatusCode} in {ElapsedMs:F0} ms.", loggedUrl, (int) response.StatusCode, elapsedMs);
			}
			else
			{
				_logger.LogWarning("GET {Url} returned {StatusCode} {ReasonPhrase} in {ElapsedMs:F0} ms.", loggedUrl, (int) response.StatusCode, response.ReasonPhrase, elapsedMs);
			}

			return content;
		}
		catch (Exception ex)
		{
			_logger.LogError(ex, "GET {Url} failed after {ElapsedMs:F0} ms.", loggedUrl, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
			throw;
		}
	}
}
