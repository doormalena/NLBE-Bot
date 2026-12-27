namespace WorldOfTanksBlitzApi;

using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using WorldOfTanksBlitzApi.Exceptions;
using WorldOfTanksBlitzApi.Interfaces;
using WorldOfTanksBlitzApi.Tools;

public class WotInspectorConnection(HttpClient client,
									ILogger<WotInspectorConnection> _logger,
									string baseUri) : IWotInspectorConnection
{
	private readonly HttpClient _httpClient = client ?? throw new ArgumentNullException(nameof(client));
	private readonly ILogger<WotInspectorConnection> _logger = _logger ?? throw new ArgumentNullException(nameof(_logger));
	private readonly string _baseUri = baseUri ?? throw new ArgumentNullException(nameof(baseUri));

	private const int MaxLoggedContentLength = 200;

	public async Task<string> UploadReplayAsync(string relativeUrl, string fileName, byte[] fileContent, string title)
	{
		string url = _baseUri.TrimEnd(Path.AltDirectorySeparatorChar) + Path.AltDirectorySeparatorChar + relativeUrl.TrimStart(Path.AltDirectorySeparatorChar);

		using MultipartFormDataContent form = new()
		{
			{
				new StringContent(title ?? string.Empty),
				"title"
			},
			{
				new ByteArrayContent(fileContent),
				"upload_file",
				fileName
			}
		};

		_logger.LogDebug("Uploading replay {FileName} ({Size} bytes) to WotInspector at {Url}.", fileName, fileContent.Length, url);

		long started = Stopwatch.GetTimestamp();
		using HttpResponseMessage response = await SendAsync(url, form, relativeUrl, fileName, started);
		double elapsedMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;

		if ((int) response.StatusCode >= 500)
		{
			_logger.LogWarning("WotInspector returned {StatusCode} {ReasonPhrase} for replay {FileName} after {ElapsedMs:F0} ms.", (int) response.StatusCode, response.ReasonPhrase, fileName, elapsedMs);
			throw new InternalServerErrorException($"WotInspector returned {(int) response.StatusCode} {response.ReasonPhrase}.");
		}

		string content = await response.Content.ReadAsStringAsync();

		try
		{
			/* Examples:
			 * 200 - { "id": "833246b4e310af8087f9bafd38f539f5", "map_id": 23, ... }
			 * 400 - { "title": [ "This field may not be null." ], "upload_file": [ "The submitted data was not a file. Check the encoding type on the form." ] }
			*/
			if (!response.IsSuccessStatusCode)
			{
				StringBuilder errorMessages = new();
				Dictionary<string, string[]>? errorDoc = JsonSerializer.Deserialize<Dictionary<string, string[]>>(content);

				if (errorDoc != null && errorDoc.Count > 0)
				{
					foreach (KeyValuePair<string, string[]> kvp in errorDoc)
					{
						errorMessages.Append($"\n{kvp.Key}: {string.Join("; ", kvp.Value)}");
					}
				}

				_logger.LogWarning("WotInspector rejected replay {FileName}: {StatusCode} {ReasonPhrase}.{Errors}", fileName, (int) response.StatusCode, response.ReasonPhrase, errorMessages.ToString());
				throw new HttpRequestException($"Upload failed: {(int) response.StatusCode} {response.ReasonPhrase}{errorMessages}");
			}

			_logger.LogDebug("WotInspector processed replay {FileName} in {ElapsedMs:F0} ms.", fileName, elapsedMs);
			return content;
		}
		catch (JsonException ex)
		{
			_logger.LogWarning(ex, "WotInspector returned a response that is not the expected JSON for replay {FileName}: {StatusCode} {Content}", fileName, (int) response.StatusCode, Truncate(content));
			throw new InvalidOperationException("Failed to parse API response.", ex);
		}
	}

	public Task<string> GetReplayAsync(string relativeUrl, string replayId)
	{
		return HttpGetRequest.SendAsync(_httpClient, _logger, "WotInspector", _baseUri, "replay " + replayId, relativeUrl, content => content.ReadAsStringAsync());
	}

	/// <summary>
	/// Uploads the form; a network failure or time-out is logged with the endpoint, the file and how long it took, and rethrown unchanged.
	/// </summary>
	private async Task<HttpResponseMessage> SendAsync(string url, MultipartFormDataContent form, string relativeUrl, string fileName, long started)
	{
		try
		{
			return await _httpClient.PostAsync(url, form);
		}
		catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
		{
			string message = $"WotInspector {relativeUrl.Split('?')[0]} could not be reached for replay {fileName} after {Stopwatch.GetElapsedTime(started).TotalMilliseconds:F0} ms.";
			throw ConnectionFailure.WithContext(ex, message);
		}
	}

	private static string Truncate(string content)
	{
		return content.Length <= MaxLoggedContentLength ? content : content[..MaxLoggedContentLength] + "…";
	}
}
