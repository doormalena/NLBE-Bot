namespace WorldOfTanksBlitzApi;

using Microsoft.Extensions.Logging;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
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

	private const int MaxErrorLength = 200;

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

		if (!response.IsSuccessStatusCode)
		{
			throw CreateRejection(response, fileName, content);
		}

		_logger.LogDebug("WotInspector processed replay {FileName} in {ElapsedMs:F0} ms.", fileName, elapsedMs);
		return content;
	}

	/// <summary>
	/// Logs why WotInspector rejected the upload, in any format. Examples:
	/// <code>
	/// 400 - { "detail": "Can't parse replay file" }
	/// 400 - { "title": [ "This field may not be null." ], "upload_file": [ "The submitted data was not a file." ] }
	/// </code>
	/// </summary>
	/// <returns>
	/// A <see cref="ReplayNotReadableException"/> when the replay itself is the problem (the first example), else an
	/// <see cref="HttpRequestException"/> with the status.
	/// </returns>
	private Exception CreateRejection(HttpResponseMessage response, string fileName, string content)
	{
		JsonObject? error = ParseObject(content);
		string errors = error == null ? content : string.Join('\n', error.Select(field => field.Key + ": " + FormatError(field.Value)));
		errors = errors.Length > 0 ? "\n" + Truncate(errors) : string.Empty;
		_logger.LogWarning("WotInspector rejected replay {FileName}: {StatusCode} {ReasonPhrase}.{Errors}", fileName, (int) response.StatusCode, response.ReasonPhrase, errors);

		string message = $"Upload failed: {(int) response.StatusCode} {response.ReasonPhrase}{errors}";
		return response.StatusCode == HttpStatusCode.BadRequest && error?.ContainsKey("detail") == true
			? new ReplayNotReadableException(message)
			: new HttpRequestException(message, null, response.StatusCode);
	}

	private static JsonObject? ParseObject(string content)
	{
		try
		{
			return JsonNode.Parse(content) as JsonObject;
		}
		catch (JsonException)
		{
			return null; // The caller logs the content as it is.
		}
	}

	public Task<string> GetReplayAsync(string relativeUrl, string replayId)
	{
		return HttpGetRequest.SendAsync(_httpClient, _logger, "WotInspector", _baseUri, "replay " + replayId, relativeUrl, content => content.ReadAsStringAsync());
	}

	private static string FormatError(JsonNode? value)
	{
		return value is JsonArray values ? string.Join("; ", values) : value?.ToString() ?? string.Empty;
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
		return content.Length <= MaxErrorLength ? content : content[..MaxErrorLength] + "…";
	}
}
