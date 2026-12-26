namespace NLBE_Bot.Services;

using Microsoft.Extensions.Logging;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

internal class BotState(ILogger<BotState> logger, string stateFile = "botstate.json", bool autoSave = true) : IBotState
{
	private readonly ILogger<BotState> _logger = logger ?? throw new ArgumentNullException(nameof(logger));
	private readonly string _stateFile = stateFile ?? throw new ArgumentNullException(nameof(stateFile));
	private readonly bool _autoSave = autoSave;
	private readonly Lock _lock = new();
	private readonly SemaphoreSlim _saveLock = new(1, 1);
	private BotStateData _data = new();
	private DateTimeOffset _lastOnlineSaved = DateTimeOffset.MinValue;

	/// <summary>
	/// How often a presence update saves the state at most: they come often, and losing a few minutes on a crash does not matter.
	/// </summary>
	internal static readonly TimeSpan LastOnlineSaveInterval = TimeSpan.FromMinutes(5);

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

			if (removedLastOnline || removedProblem)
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

			await File.WriteAllTextAsync(_stateFile, json);
		}
		finally
		{
			_saveLock.Release();
		}
	}

	public async Task LoadAsync()
	{
		if (!File.Exists(_stateFile))
		{
			_logger.LogInformation("Bot state file {StateFile} not found; starting with the default state.", _stateFile);
			return;
		}

		using FileStream stream = new(_stateFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
		using StreamReader reader = new(stream);
		string json = await reader.ReadToEndAsync();
		BotStateData? data;

		try
		{
			data = string.IsNullOrWhiteSpace(json) ? null : JsonSerializer.Deserialize<BotStateData>(json);
		}
		catch (JsonException ex)
		{
			// Startup fails on this; Program.Run writes it to the log file.
			throw new InvalidDataException($"Bot state file {_stateFile} is corrupt; fix or remove it before starting the bot.", ex);
		}

		if (data == null)
		{
			_logger.LogInformation("Bot state file {StateFile} is empty; starting with the default state.", _stateFile);
			return;
		}

		_data = data;
		_logger.LogInformation("Bot state loaded from {StateFile}: IgnoreEvents={IgnoreEvents}, IgnoreCommands={IgnoreCommands}, members waiting for a moderator: {WaitingCount}, registrations running: {RegisteringCount}, nickname problems: {NicknameProblemCount}, members seen online: {LastOnlineCount}.",
			_stateFile, data.IgnoreEvents, data.IgnoreCommands, data.MembersWaitingForModerator.Count, data.RegistrationsStarted.Count, data.NicknameProblems.Count, data.LastOnline.Count);
	}
}
