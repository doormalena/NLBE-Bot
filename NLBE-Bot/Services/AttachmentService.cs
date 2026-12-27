namespace NLBE_Bot.Services;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NLBE_Bot.Configuration;
using NLBE_Bot.Helpers;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Models;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using WorldOfTanksBlitzApi.Exceptions;
using WorldOfTanksBlitzApi.Interfaces;
using WorldOfTanksBlitzApi.Models;

/// <summary>
/// Reads replays that members post. A replay is untrusted input, so its size, its format and the number of replays read
/// at the same time and per member are limited before it is downloaded and uploaded to WotInspector.
/// </summary>
internal class AttachmentService(HttpClient httpClient, ILogger<AttachmentService> logger, IBattleRepository battleRepository, IOptions<BotOptions> options) : IAttachmentService
{
	internal static readonly TimeSpan QueueTimeout = TimeSpan.FromMinutes(2);
	private static readonly TimeSpan RateWindow = TimeSpan.FromMinutes(1);
	private static readonly CultureInfo Dutch = CultureInfo.GetCultureInfo("nl-NL");

	private readonly HttpClient _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
	private readonly ILogger<AttachmentService> _logger = logger ?? throw new ArgumentNullException(nameof(logger));
	private readonly IBattleRepository _battleRepository = battleRepository ?? throw new ArgumentNullException(nameof(battleRepository));
	private readonly ReplaysOptions _replays = options?.Value?.Replays ?? throw new ArgumentNullException(nameof(options));
	private readonly SemaphoreSlim _reads = new(options?.Value?.Replays?.MaxConcurrentReads ?? 1);
	private readonly Dictionary<ulong, List<DateTimeOffset>> _recentReads = [];

	public Task<WotInspectorBattle?> ReadReplayAsync(ReplaySource replay, IDiscordMember member, string title)
	{
		return ReadReplayAsync(replay, member, title, QueueTimeout);
	}

	/// <param name="queueTimeout">How long to wait for a turn when <see cref="ReplaysOptions.MaxConcurrentReads"/> replays are being read.</param>
	internal async Task<WotInspectorBattle?> ReadReplayAsync(ReplaySource replay, IDiscordMember member, string title, TimeSpan queueTimeout)
	{
		ArgumentNullException.ThrowIfNull(replay);
		ArgumentNullException.ThrowIfNull(member);

		IDiscordAttachment? attachment = replay.Attachment;
		string fileName = replay.Name;

		if (attachment?.FileSize > _replays.MaxSizeInBytes)
		{
			throw Refuse(member, fileName, attachment.FileSize, "larger than the maximum",
				$"Deze replay is te groot ({FormatSize(attachment.FileSize)}; het maximum is {FormatSize(_replays.MaxSizeInBytes)}). Een replay is meestal kleiner dan 1 MB.");
		}

		if (!TryCountRead(member.Id, DateTimeOffset.UtcNow))
		{
			throw Refuse(member, fileName, attachment?.FileSize, "too many replays from this member",
				$"Je hebt de afgelopen minuut al {_replays.MaxPerMemberPerMinute} replay(s) gestuurd. Wacht even en stuur de replay dan opnieuw.");
		}

		if (!await _reads.WaitAsync(queueTimeout))
		{
			throw Refuse(member, fileName, attachment?.FileSize, "too many replays waiting to be read",
				"De bot is druk bezig met andere replays. Stuur de replay over een paar minuten opnieuw.");
		}

		try
		{
			return attachment == null
				? await _battleRepository.GetBattleByIdAsync(replay.ReplayId!)
				: await ReadFileAsync(attachment, fileName, member, title);
		}
		catch (InvalidDataException)
		{
			// Discord reported a smaller size than it sent.
			throw Refuse(member, fileName, attachment?.FileSize, "larger than the maximum while downloading",
				$"Deze replay is te groot; het maximum is {FormatSize(_replays.MaxSizeInBytes)}.");
		}
		catch (HttpRequestException ex) when (attachment == null && ex.StatusCode == HttpStatusCode.NotFound)
		{
			throw Refuse(member, fileName, null, "not on WotInspector",
				"Deze replay staat niet (meer) op WotInspector. Controleer de link, of stuur het bestand van de replay.");
		}
		catch (Exception ex) when (ex is OperationCanceledException or HttpRequestException { InnerException: OperationCanceledException })
		{
			// HttpClient reports a timeout as a cancellation, which a GET request wraps to say what was requested.
			_logger.LogWarning(ex, "Replay {FileName} from {Username} could not be read in time.", fileName, member.Username);
			return null;
		}
		catch (ReplayNotReadableException)
		{
			throw Refuse(member, fileName, attachment?.FileSize, "WotInspector cannot read it",
				"WotInspector kan deze replay niet lezen, dus ik kan er geen resultaat van tonen. Opnieuw posten helpt niet; probeer een andere replay.");
		}
		catch (Exception ex) when (IsOutage(ex))
		{
			_logger.LogWarning(ex, "Replay {FileName} from {Username} could not be read: Discord or WotInspector is not available.", fileName, member.Username);
			return null;
		}
		catch (Exception ex) when (ex is not ReplayRefusedException)
		{
			// The member is always answered, whatever went wrong.
			_logger.LogError(ex, "Replay {FileName} from {Username} could not be read.", fileName, member.Username);
			return null;
		}
		finally
		{
			_reads.Release();
		}
	}

	private async Task<WotInspectorBattle?> ReadFileAsync(IDiscordAttachment attachment, string fileName, IDiscordMember member, string title)
	{
		(_, byte[] content) = await DownloadAttachmentAsync(attachment);

		if (!ReplayFile.HasZipSignature(content))
		{
			throw Refuse(member, fileName, content.Length, "not a replay (no zip archive)",
				"Dit bestand is geen geldige replay van World of Tanks Blitz.");
		}

		return await _battleRepository.GetBattleAsync(fileName, content, title);
	}

	/// <summary>
	/// Whether the site did not answer, or answered that it cannot handle requests now. Trying again later may work.
	/// </summary>
	private static bool IsOutage(Exception exception)
	{
		return exception is InternalServerErrorException or IOException or
			HttpRequestException { StatusCode: null or HttpStatusCode.TooManyRequests or >= HttpStatusCode.InternalServerError };
	}

	/// <summary>
	/// Downloads the attachment, at most <see cref="ReplaysOptions.MaxSizeInBytes"/> and within
	/// <see cref="ReplaysOptions.DownloadTimeoutInSeconds"/>, whatever size Discord reports.
	/// </summary>
	/// <exception cref="InvalidDataException">The attachment is larger than the maximum.</exception>
	public async Task<(string FileName, byte[] Content)> DownloadAttachmentAsync(IDiscordAttachment attachment)
	{
		ArgumentNullException.ThrowIfNull(attachment);

		string fileName = ReplayFile.CleanFileName(attachment.FileName);

		// The URL is signed (?ex=…&is=…&hm=…), so it is neither logged nor used as the file name.
		_logger.LogDebug("Downloading attachment {FileName}.", fileName);

		using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(_replays.DownloadTimeoutInSeconds));
		using HttpResponseMessage response = await _httpClient.GetAsync(attachment.Url, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
		response.EnsureSuccessStatusCode();

		if (response.Content.Headers.ContentLength > _replays.MaxSizeInBytes)
		{
			throw new InvalidDataException($"The attachment is {response.Content.Headers.ContentLength} bytes; the maximum is {_replays.MaxSizeInBytes}.");
		}

		await using Stream stream = await response.Content.ReadAsStreamAsync(timeout.Token);
		using MemoryStream buffer = new();
		byte[] chunk = new byte[81920];
		int read;

		while ((read = await stream.ReadAsync(chunk, timeout.Token)) > 0)
		{
			if (buffer.Length + read > _replays.MaxSizeInBytes)
			{
				throw new InvalidDataException($"The attachment is larger than the maximum of {_replays.MaxSizeInBytes} bytes.");
			}

			await buffer.WriteAsync(chunk.AsMemory(0, read), timeout.Token);
		}

		return (fileName, buffer.ToArray());
	}

	private bool TryCountRead(ulong memberId, DateTimeOffset now)
	{
		lock (_recentReads)
		{
			if (!_recentReads.TryGetValue(memberId, out List<DateTimeOffset>? reads))
			{
				reads = [];
				_recentReads[memberId] = reads;
			}

			reads.RemoveAll(time => now - time >= RateWindow);

			if (reads.Count >= _replays.MaxPerMemberPerMinute)
			{
				return false;
			}

			reads.Add(now);
			return true;
		}
	}

	private ReplayRefusedException Refuse(IDiscordMember member, string fileName, long? size, string reason, string message)
	{
		if (size == null)
		{
			_logger.LogInformation("Linked replay {ReplayId} from {Username} refused: {Reason}.", fileName, member.Username, reason);
			return new ReplayRefusedException(message);
		}

		_logger.LogInformation("Replay {FileName} ({Size} bytes) from {Username} refused: {Reason}.", fileName, size, member.Username, reason);
		return new ReplayRefusedException(message);
	}

	internal static string FormatSize(long bytes)
	{
		return string.Format(Dutch, "{0:0.#} MB", bytes / 1024d / 1024d);
	}
}
