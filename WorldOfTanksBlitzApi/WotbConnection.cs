namespace WorldOfTanksBlitzApi;

using Microsoft.Extensions.Logging;
using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using WorldOfTanksBlitzApi.Exceptions;
using WorldOfTanksBlitzApi.Interfaces;
using WorldOfTanksBlitzApi.Tools;

public class WotbConnection(HttpClient client,
							ILogger<WotbConnection> _logger,
							string baseUri,
							string applicationId,
							int maxRetries = 3,
							Func<TimeSpan, Task>? delayFunc = null) : IWotbConnection
{
	private readonly HttpClient _httpClient = client ?? throw new ArgumentNullException(nameof(client));
	private readonly ILogger<WotbConnection> _logger = _logger ?? throw new ArgumentNullException(nameof(_logger));
	private readonly string _baseUri = baseUri ?? throw new ArgumentNullException(nameof(baseUri));
	private readonly string _applicationId = applicationId ?? throw new ArgumentNullException(nameof(applicationId));
	private readonly int _maxRetries = maxRetries;
	private readonly Func<TimeSpan, Task> _delayFunc = delayFunc ?? Task.Delay;

	private const double BaseDelaySeconds = 0.5;
	private const int MaxLoggedContentLength = 200;
	private readonly Random _random = new();

	public async Task<string> PostAsync(string relativeUrl, MultipartFormDataContent form)
	{
		ArgumentNullException.ThrowIfNull(form);

		form.Add(new StringContent(_applicationId), "application_id"); // Always add the application_id to the form

		string url = _baseUri.TrimEnd(Path.AltDirectorySeparatorChar) + Path.AltDirectorySeparatorChar + relativeUrl.TrimStart(Path.AltDirectorySeparatorChar);

		for (int attempt = 0; attempt < _maxRetries; attempt++)
		{
			// The application ID is sent in the form, so the URL can be logged.
			long started = Stopwatch.GetTimestamp();
			using HttpResponseMessage response = await SendAsync(url, form, relativeUrl, started);
			double elapsedMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;

			if ((int) response.StatusCode >= 500)
			{
				_logger.LogWarning("WotB API {RelativeUrl} returned {StatusCode} {ReasonPhrase} after {ElapsedMs:F0} ms.", relativeUrl, (int) response.StatusCode, response.ReasonPhrase, elapsedMs);
				throw new InternalServerErrorException($"WotB API {relativeUrl} returned {(int) response.StatusCode} {response.ReasonPhrase}.");
			}

			string content = await response.Content.ReadAsStringAsync();

			try
			{
				/* Examples:
				 * {"status":"ok","meta":{"count":0},"data":[]}
				 * {"status":"error","error":{"field":"application_id","message":"INVALID_APPLICATION_ID","code":407,"value":"your_application_id_here"}}
				 * {"status":"error","error":{"code":407,"message":"REQUEST_LIMIT_EXCEEDED","field":"application_id","value":null}}
				*/

				using JsonDocument doc = JsonDocument.Parse(content);
				JsonElement root = doc.RootElement;
				bool isStatusError = root.TryGetProperty("status", out JsonElement statusElement) && statusElement.GetString() == "error";

				if (isStatusError && !await HandleApiError(attempt, root, relativeUrl))
				{
					continue;
				}

				_logger.LogDebug("WotB API {RelativeUrl} answered in {ElapsedMs:F0} ms (attempt {Attempt}).", relativeUrl, elapsedMs, attempt + 1);
				return content;
			}
			catch (JsonException ex)
			{
				_logger.LogWarning(ex, "WotB API {RelativeUrl} returned a response that is not JSON: {Content}", relativeUrl, Truncate(content));
				throw new InvalidOperationException("Failed to parse API response.", ex);
			}
		}

		_logger.LogWarning("WotB API {RelativeUrl} is still rate limited after {MaxRetries} attempts.", relativeUrl, _maxRetries);
		throw new TimeoutException("Max retries exceeded due to rate limiting.");
	}

	/// <summary>
	/// Posts the form; a network failure or time-out is logged with the endpoint and how long it took, and rethrown unchanged.
	/// </summary>
	private async Task<HttpResponseMessage> SendAsync(string url, MultipartFormDataContent form, string relativeUrl, long started)
	{
		try
		{
			return await _httpClient.PostAsync(url, form);
		}
		catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
		{
			string message = $"WotB API {relativeUrl.Split('?')[0]} could not be reached after {Stopwatch.GetElapsedTime(started).TotalMilliseconds:F0} ms.";
			throw ConnectionFailure.WithContext(ex, message);
		}
	}

	private static string Truncate(string content)
	{
		return content.Length <= MaxLoggedContentLength ? content : content[..MaxLoggedContentLength] + "…";
	}

	private async Task<bool> HandleApiError(int attempt, JsonElement root, string relativeUrl)
	{
		if (!root.TryGetProperty("error", out JsonElement error) || error.ValueKind != JsonValueKind.Object ||
			!error.TryGetProperty("code", out JsonElement codeElement) || codeElement.ValueKind != JsonValueKind.Number ||
			!codeElement.TryGetInt32(out int errorCode))
		{
			// The response is not logged: Wargaming errors can echo the application ID.
			_logger.LogWarning("WotB API {RelativeUrl} returned status error without an error code.", relativeUrl);
			throw new InvalidOperationException("API error without an error code.");
		}

		string? message = error.TryGetProperty("message", out JsonElement messageElement) && messageElement.ValueKind == JsonValueKind.String
			? messageElement.GetString()
			: null;

		if (errorCode == 407)
		{
			if (message is "INVALID_APPLICATION_ID" or "INVALID_IP_ADDRESS" or "APPLICATION_IS_BLOCKED")
			{
				// Every WotB call fails until this is fixed in the Wargaming developer room, so it is logged as an error.
				_logger.LogError("WotB API {RelativeUrl} refused the request: {ApiError}. Check the application ID and the allowed IP addresses of the Wargaming application.", relativeUrl, message);
				throw new UnauthorizedAccessException(message);
			}

			if (message == "REQUEST_LIMIT_EXCEEDED")
			{
				await RateLimitReachedBackoff(attempt);
				return false;
			}
		}

		if (WotbApiException.IsInvalidSearchTermError(message))
		{
			// The search term came from a user, so this is not a problem with the API; the search treats it as no results.
			_logger.LogDebug("WotB API {RelativeUrl} refused the search term: {ApiError}.", relativeUrl, message);
		}
		else
		{
			_logger.LogWarning("WotB API {RelativeUrl} returned error {ApiErrorCode}: {ApiError}.", relativeUrl, errorCode, message);
		}

		throw new WotbApiException(errorCode, message);
	}

	private async Task RateLimitReachedBackoff(int attempt)
	{
		double baseDelay = BaseDelaySeconds * Math.Pow(2, attempt);
		double jitter = _random.NextDouble() * baseDelay;
		_logger.LogDebug("Rate limit exceeded. Retrying in {Delay:F2} seconds...", jitter);
		await _delayFunc(TimeSpan.FromSeconds(jitter));
	}
}
