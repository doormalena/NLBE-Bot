namespace NLBE_Bot.Services;

using Microsoft.Extensions.Logging;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

internal class BotState(ILogger<BotState> logger, string stateFile = "botstate.json", bool autoSave = true) : IBotState
{
	private readonly ILogger<BotState> _logger = logger ?? throw new ArgumentNullException(nameof(logger));
	private readonly string _stateFile = stateFile ?? throw new ArgumentNullException(nameof(stateFile));
	private readonly bool _autoSave = autoSave;

	// The updater (tools/deploy) leaves these files alone by name, like the state file itself.
	private readonly string _temporaryFile = stateFile + ".tmp";
	private readonly string _previousFile = stateFile + ".bak";

	/// <summary>
	/// Whether the state file could not be read, so it must not become the previous version. Only used while saving, after loading.
	/// </summary>
	private bool _stateFileIsCorrupt;
	private readonly Lock _lock = new();
	private readonly SemaphoreSlim _saveLock = new(1, 1);
	private BotStateData _data = new();
	private DateTimeOffset _lastOnlineSaved = DateTimeOffset.MinValue;

	/// <summary>
	/// How often a presence update saves the state at most: they come often, and losing a few minutes on a crash does not matter.
	/// </summary>
	internal static readonly TimeSpan LastOnlineSaveInterval = TimeSpan.FromMinutes(5);

	/// <summary>
	/// Windows does not replace a file that another program, such as a virus scanner, has open. That usually takes a moment.
	/// </summary>
	private const int MaxReplaceAttempts = 10;
	private static readonly TimeSpan ReplaceRetryDelay = TimeSpan.FromMilliseconds(100);

	public bool IgnoreCommands
	{
		get
		{
			lock (_lock)
			{
				return _data.IgnoreCommands;
			}
		}
		set
		{
			lock (_lock)
			{
				_data.IgnoreCommands = value;
				SaveIfEnabled();
			}
		}
	}

	public bool IgnoreEvents
	{
		get
		{
			lock (_lock)
			{
				return _data.IgnoreEvents;
			}
		}
		set
		{
			lock (_lock)
			{
				_data.IgnoreEvents = value;
				SaveIfEnabled();
			}
		}
	}


	public WeeklyEventWinner? WeeklyEventWinner
	{
		get
		{
			lock (_lock)
			{
				return _data.WeeklyEventWinner;
			}
		}
		set
		{
			lock (_lock)
			{
				_data.WeeklyEventWinner = value;
				SaveIfEnabled();
			}
		}
	}

	public DateTime? LasTimeServerNicknamesWereVerified
	{
		get
		{
			lock (_lock)
			{
				return _data.LasTimeServerNicknamesWereVerified;
			}
		}
		set
		{
			lock (_lock)
			{
				_data.LasTimeServerNicknamesWereVerified = value;
				SaveIfEnabled();
			}
		}
	}

	public DateTime? LastWeeklyWinnerAnnouncement
	{
		get
		{
			lock (_lock)
			{
				return _data.LastWeeklyWinnerAnnouncement;
			}
		}
		set
		{
			lock (_lock)
			{
				_data.LastWeeklyWinnerAnnouncement = value;
				SaveIfEnabled();
			}
		}
	}

	public string? LastReportedDeploymentId
	{
		get
		{
			lock (_lock)
			{
				return _data.LastReportedDeploymentId;
			}
		}
		set
		{
			lock (_lock)
			{
				_data.LastReportedDeploymentId = value;
				SaveIfEnabled();
			}
		}
	}

	public string? ReportedHofTierProblems
	{
		get
		{
			lock (_lock)
			{
				return _data.ReportedHofTierProblems;
			}
		}
		set
		{
			lock (_lock)
			{
				_data.ReportedHofTierProblems = value;
				SaveIfEnabled();
			}
		}
	}

	public string? PendingScriptsWarningDeploymentId
	{
		get
		{
			lock (_lock)
			{
				return _data.PendingScriptsWarningDeploymentId;
			}
		}
		set
		{
			lock (_lock)
			{
				_data.PendingScriptsWarningDeploymentId = value;
				SaveIfEnabled();
			}
		}
	}

	public DateTimeOffset? LastMissedUploadsCheck
	{
		get
		{
			lock (_lock)
			{
				return _data.LastMissedUploadsCheck;
			}
		}
		set
		{
			lock (_lock)
			{
				_data.LastMissedUploadsCheck = value;
				SaveIfEnabled();
			}
		}
	}

	public DateTimeOffset? LastMissedReplayResultsCheck
	{
		get
		{
			lock (_lock)
			{
				return _data.LastMissedReplayResultsCheck;
			}
		}
		set
		{
			lock (_lock)
			{
				_data.LastMissedReplayResultsCheck = value;
				SaveIfEnabled();
			}
		}
	}

	public IReadOnlyCollection<ulong> GetMembersWaitingForModerator()
	{
		lock (_lock)
		{
			return [.. _data.MembersWaitingForModerator];
		}
	}

	public void SetWaitingForModerator(ulong memberId, bool isWaiting)
	{
		lock (_lock)
		{
			bool isListed = _data.MembersWaitingForModerator.Contains(memberId);

			if (isWaiting == isListed)
			{
				return;
			}

			if (isWaiting)
			{
				_data.MembersWaitingForModerator.Add(memberId);
			}
			else
			{
				_data.MembersWaitingForModerator.Remove(memberId);
			}

			SaveIfEnabled();
		}
	}

	public DateTimeOffset? GetRegistrationStarted(ulong memberId)
	{
		lock (_lock)
		{
			return _data.RegistrationsStarted.TryGetValue(memberId, out DateTimeOffset started) ? started : null;
		}
	}

	public IReadOnlyCollection<ulong> GetMembersRegistering()
	{
		lock (_lock)
		{
			return [.. _data.RegistrationsStarted.Keys];
		}
	}

	public void SetRegistrationStarted(ulong memberId, DateTimeOffset? started)
	{
		lock (_lock)
		{
			bool changed = started.HasValue
				? !_data.RegistrationsStarted.TryGetValue(memberId, out DateTimeOffset current) || current != started.Value
				: _data.RegistrationsStarted.Remove(memberId);

			if (!changed)
			{
				return;
			}

			if (started.HasValue)
			{
				_data.RegistrationsStarted[memberId] = started.Value;
			}

			SaveIfEnabled();
		}
	}

	public NicknameProblem? GetNicknameProblem(ulong memberId)
	{
		lock (_lock)
		{
			return _data.NicknameProblems.TryGetValue(memberId, out NicknameProblem? problem)
				? new NicknameProblem { Since = problem.Since, Days = problem.Days, LastCounted = problem.LastCounted }
				: null;
		}
	}

	public IReadOnlyCollection<ulong> GetMembersWithNicknameProblem()
	{
		lock (_lock)
		{
			return [.. _data.NicknameProblems.Keys];
		}
	}

	public void SetNicknameProblem(ulong memberId, NicknameProblem? problem)
	{
		lock (_lock)
		{
			if (problem == null)
			{
				if (!_data.NicknameProblems.Remove(memberId))
				{
					return;
				}
			}
			else
			{
				_data.NicknameProblems[memberId] = new NicknameProblem { Since = problem.Since, Days = problem.Days, LastCounted = problem.LastCounted };
			}

			SaveIfEnabled();
		}
	}

	public ClanRoleRequest? GetClanRoleRequest(ulong messageId)
	{
		lock (_lock)
		{
			return _data.ClanRoleRequests.GetValueOrDefault(messageId);
		}
	}

	public IReadOnlyCollection<ClanRoleRequest> GetClanRoleRequests()
	{
		lock (_lock)
		{
			return [.. _data.ClanRoleRequests.Values];
		}
	}

	public void SetClanRoleRequest(ClanRoleRequest request)
	{
		lock (_lock)
		{
			_data.ClanRoleRequests[request.MessageId] = request;
			SaveIfEnabled();
		}
	}

	public void RemoveClanRoleRequest(ulong messageId)
	{
		lock (_lock)
		{
			if (_data.ClanRoleRequests.Remove(messageId))
			{
				SaveIfEnabled();
			}
		}
	}

	public string? GetRefusedClanRole(ulong memberId)
	{
		lock (_lock)
		{
			return _data.RefusedClanRoles.GetValueOrDefault(memberId);
		}
	}

	public void SetRefusedClanRole(ulong memberId, string? clanTag)
	{
		lock (_lock)
		{
			if (clanTag != null)
			{
				_data.RefusedClanRoles[memberId] = clanTag;
			}
			else if (!_data.RefusedClanRoles.Remove(memberId))
			{
				return;
			}

			SaveIfEnabled();
		}
	}

	public DateTimeOffset? LastOnlineRecordedSince
	{
		get
		{
			lock (_lock)
			{
				return _data.LastOnlineRecordedSince;
			}
		}
	}

	public DateTimeOffset? GetLastOnline(ulong memberId)
	{
		lock (_lock)
		{
			return _data.LastOnline.TryGetValue(memberId, out DateTimeOffset time) ? time : null;
		}
	}

	public void SetLastOnline(ulong memberId, DateTimeOffset time)
	{
		lock (_lock)
		{
			_data.LastOnline[memberId] = time;

			if (_data.LastOnlineRecordedSince == null)
			{
				_data.LastOnlineRecordedSince = time;
			}
			else if (time - _lastOnlineSaved < LastOnlineSaveInterval)
			{
				return;
			}

			_lastOnlineSaved = time;
			SaveIfEnabled();
		}
	}

	public void ForgetMember(ulong memberId)
	{
		lock (_lock)
		{
			bool removedLastOnline = _data.LastOnline.Remove(memberId);
			bool removedProblem = _data.NicknameProblems.Remove(memberId);
			bool removedRefusal = _data.RefusedClanRoles.Remove(memberId);

			if (removedLastOnline || removedProblem || removedRefusal)
			{
				SaveIfEnabled();
			}
		}
	}

	private void SaveIfEnabled()
	{
		if (_autoSave)
		{
			Task.Run(SaveInBackgroundAsync);
		}
	}

	/// <summary>
	/// Saves the state in the background. Nobody awaits it, so a failure is logged here instead of being lost.
	/// </summary>
	internal async Task SaveInBackgroundAsync()
	{
		try
		{
			await SaveAsync();
		}
		catch (Exception ex)
		{
			_logger.LogError(ex, "Bot state could not be saved to {StateFile}.", _stateFile);
		}
	}

	public async Task SaveAsync()
	{
		// Saves run one at a time and each writes the state as it is then, so the last save always has the latest state.
		await _saveLock.WaitAsync();

		try
		{
			string json;

			lock (_lock)
			{
				json = JsonSerializer.Serialize(_data);
			}

			await ReplaceStateFileAsync(json);
		}
		finally
		{
			_saveLock.Release();
		}
	}

	/// <summary>
	/// Replaces the state file in one step, so it is complete at any moment, also when the bot or the server stops halfway.
	/// The version before it is kept.
	/// </summary>
	private async Task ReplaceStateFileAsync(string json)
	{
		await using (FileStream stream = new(_temporaryFile, FileMode.Create, FileAccess.Write, FileShare.None))
		{
			await stream.WriteAsync(Encoding.UTF8.GetBytes(json));
			stream.Flush(flushToDisk: true); // Otherwise the file can be empty after a power cut, although it was renamed.
		}

		for (int attempt = 1; ; attempt++)
		{
			try
			{
				if (File.Exists(_stateFile) && !_stateFileIsCorrupt)
				{
					// A copy, so there is a state file at any moment.
					File.Copy(_stateFile, _previousFile, overwrite: true);
				}

				File.Move(_temporaryFile, _stateFile, overwrite: true);
				break;
			}
			catch (Exception ex) when ((ex is IOException or UnauthorizedAccessException) && attempt < MaxReplaceAttempts)
			{
				_logger.LogDebug(ex, "Bot state file {StateFile} could not be replaced (attempt {Attempt}); trying again.", _stateFile, attempt);
				await Task.Delay(ReplaceRetryDelay);
			}
		}

		_stateFileIsCorrupt = false;
	}

	public async Task LoadAsync()
	{
		if (!File.Exists(_stateFile))
		{
			_logger.LogInformation("Bot state file {StateFile} not found; starting with the default state.", _stateFile);
			return;
		}

		(BotStateData? data, JsonException? error) = await ReadAsync(_stateFile);

		if (data == null)
		{
			data = File.Exists(_previousFile) ? (await ReadAsync(_previousFile)).Data : null;

			if (data != null)
			{
				_stateFileIsCorrupt = true;
				_logger.LogError(error, "Bot state file {StateFile} is corrupt or empty; using the previous version {PreviousFile}. The last change before the bot stopped may be lost.", _stateFile, _previousFile);
			}
			else if (error != null)
			{
				// Startup fails on this; Program.Run writes it to the log file.
				throw new InvalidDataException($"Bot state file {_stateFile} is corrupt; fix or remove it before starting the bot.", error);
			}
			else
			{
				_logger.LogInformation("Bot state file {StateFile} is empty; starting with the default state.", _stateFile);
				return;
			}
		}

		_data = data;
		_logger.LogInformation("Bot state loaded from {StateFile}: IgnoreEvents={IgnoreEvents}, IgnoreCommands={IgnoreCommands}, members waiting for a moderator: {WaitingCount}, registrations running: {RegisteringCount}, nickname problems: {NicknameProblemCount}, members seen online: {LastOnlineCount}.",
			_stateFileIsCorrupt ? _previousFile : _stateFile, data.IgnoreEvents, data.IgnoreCommands, data.MembersWaitingForModerator.Count, data.RegistrationsStarted.Count, data.NicknameProblems.Count, data.LastOnline.Count);
	}

	/// <returns>The state in the file, or <c>null</c> when the file is empty or, with the error, when it is corrupt.</returns>
	private static async Task<(BotStateData? Data, JsonException? Error)> ReadAsync(string file)
	{
		using FileStream stream = new(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
		using StreamReader reader = new(stream);
		string json = await reader.ReadToEndAsync();

		try
		{
			return (string.IsNullOrWhiteSpace(json) ? null : JsonSerializer.Deserialize<BotStateData>(json), null);
		}
		catch (JsonException ex)
		{
			return (null, ex);
		}
	}
}
