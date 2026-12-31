namespace NLBE_Bot.Tests.Services;

using Microsoft.Extensions.Logging;
using NLBE_Bot.Models;
using NLBE_Bot.Services;
using NSubstitute;

[TestClass]
public class BotStateTests
{
	public TestContext TestContext { get; set; } = null!;

	private readonly ILogger<BotState> _loggerMock = Substitute.For<ILogger<BotState>>();

	[TestMethod]
	public async Task SaveAsync_CreatesFileWithCorrectContent()
	{
		// Arrange.		
		string tempFile = Path.GetTempFileName(); // Use a unique file for testing.
		BotState state = new(_loggerMock, tempFile, autoSave: false)
		{
			IgnoreCommands = true,
			IgnoreEvents = true,
			WeeklyEventWinner = new WeeklyEventWinner { UserId = 42, LastEventDate = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc), PlayerName = "Player1", ClanTag = "NLBE2" },
			LasTimeServerNicknamesWereVerified = new DateTime(2024, 2, 2, 0, 0, 0, DateTimeKind.Utc),
			LastWeeklyWinnerAnnouncement = new DateTime(2024, 3, 3, 0, 0, 0, DateTimeKind.Utc)
		};

		try
		{
			// Act.
			await state.SaveAsync();

			// Assert.
			Assert.IsTrue(File.Exists(tempFile), "State file should exist after SaveAsync.");
			string json = await File.ReadAllTextAsync(tempFile, TestContext.CancellationToken);
			Assert.Contains("IgnoreCommands", json);
			Assert.Contains("IgnoreEvents", json);
			Assert.Contains("WeeklyEventWinner", json);
			Assert.Contains("NLBE2", json);
		}
		finally
		{
			File.Delete(tempFile);
			File.Delete(tempFile + ".bak");
		}
	}

	[TestMethod]
	public async Task LoadAsync_LoadsStateCorrectly()
	{
		// Arrange.
		string tempFile = Path.GetTempFileName();
		string json = """
        {
            "IgnoreCommands": true,
            "IgnoreEvents": false,
            "WeeklyEventWinner": { "UserId": 99, "LastEventDate": "2024-01-01T00:00:00" },
            "LasTimeServerNicknamesWereVerified": "2024-02-02T00:00:00",
            "LastWeeklyWinnerAnnouncement": "2024-03-03T00:00:00"
        }
        """;
		await File.WriteAllTextAsync(tempFile, json, TestContext.CancellationToken);
		BotState state = new(_loggerMock, tempFile);


		try
		{
			// Act.
			await state.LoadAsync();

			// Assert.
			Assert.IsTrue(state.IgnoreCommands);
			Assert.IsFalse(state.IgnoreEvents);
			Assert.IsNotNull(state!.WeeklyEventWinner);
			Assert.AreEqual(99UL, state!.WeeklyEventWinner.UserId);
			Assert.AreEqual(new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Local).ToUniversalTime(), state.WeeklyEventWinner.LastEventDate); // A saved local time without a kind is converted to UTC.
			Assert.AreEqual(new DateTime(2024, 2, 2, 0, 0, 0, DateTimeKind.Utc), state.LasTimeServerNicknamesWereVerified);
			Assert.AreEqual(new DateTime(2024, 3, 3, 0, 0, 0, DateTimeKind.Utc), state.LastWeeklyWinnerAnnouncement);
		}
		finally
		{
			File.Delete(tempFile);
			File.Delete(tempFile + ".bak");
		}
	}

	[TestMethod]
	public async Task LoadAsync_LoadsDefaults_WhenFileDoesNotExist()
	{
		// Arrange.
		string tempFile = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
		BotState state = new(_loggerMock, tempFile, autoSave: false)
		{
			IgnoreCommands = false,
			IgnoreEvents = false,
			WeeklyEventWinner = new WeeklyEventWinner { UserId = 1, LastEventDate = DateTime.UtcNow },
			LasTimeServerNicknamesWereVerified = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc),
			LastWeeklyWinnerAnnouncement = new DateTime(2024, 1, 2, 0, 0, 0, DateTimeKind.Utc)
		};

		// Act.
		await state.LoadAsync(); // Should not throw, should not change state

		// Assert.
		Assert.IsFalse(state.IgnoreCommands);
		Assert.IsFalse(state.IgnoreEvents);
		Assert.AreEqual(1UL, state.WeeklyEventWinner.UserId);
		Assert.AreEqual(new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc), state.LasTimeServerNicknamesWereVerified);
		Assert.AreEqual(new DateTime(2024, 1, 2, 0, 0, 0, DateTimeKind.Utc), state.LastWeeklyWinnerAnnouncement);
	}

	[TestMethod]
	public async Task LoadAsync_LoadsDefaults_WhenJsonIsEmpty()
	{
		// Arrange.
		string tempFile = Path.GetTempFileName();
		await File.WriteAllTextAsync(tempFile, "", TestContext.CancellationToken);
		BotState state = new(_loggerMock, tempFile);

		try
		{
			// Act.
			await state.LoadAsync();

			// Assert.
			Assert.IsFalse(state.IgnoreCommands, "IgnoreCommands should be false by default.");
			Assert.IsFalse(state.IgnoreEvents, "IgnoreEvents should be false by default.");
			Assert.IsNull(state.WeeklyEventWinner, "WeeklyEventWinner should not be null.");
			Assert.IsNull(state.LasTimeServerNicknamesWereVerified, "LasTimeServerNicknamesWereVerified should be null by default.");
			Assert.IsNull(state.LastWeeklyWinnerAnnouncement, "LastWeeklyWinnerAnnouncement should be null by default.");
		}
		finally
		{
			File.Delete(tempFile);
			File.Delete(tempFile + ".bak");
		}
	}

	[TestMethod]
	public void IgnoreCommands_GetSet_Works()
	{
		BotState state = new(_loggerMock)
		{
			IgnoreCommands = true
		};
		Assert.IsTrue(state.IgnoreCommands);

		state.IgnoreCommands = false;
		Assert.IsFalse(state.IgnoreCommands);
	}

	[TestMethod]
	public void IgnoreEvents_GetSet_Works()
	{
		BotState state = new(_loggerMock)
		{
			IgnoreEvents = true
		};
		Assert.IsTrue(state.IgnoreEvents);

		state.IgnoreEvents = false;
		Assert.IsFalse(state.IgnoreEvents);
	}

	[TestMethod]
	public void WeeklyEventWinner_GetSet_Works()
	{
		WeeklyEventWinner weeklyEventWinner = new()
		{
			UserId = 123UL,
			LastEventDate = DateTime.UtcNow
		};
		BotState state = new(_loggerMock)
		{
			WeeklyEventWinner = weeklyEventWinner
		};
		Assert.AreEqual(weeklyEventWinner, state.WeeklyEventWinner);
	}

	[TestMethod]
	public void LasTimeNamesWereUpdated_GetSet_Works()
	{
		DateTime now = DateTime.UtcNow;
		BotState state = new(_loggerMock)
		{
			LasTimeServerNicknamesWereVerified = now
		};
		Assert.AreEqual(now, state.LasTimeServerNicknamesWereVerified);

		state.LasTimeServerNicknamesWereVerified = null;
		Assert.IsNull(state.LasTimeServerNicknamesWereVerified);
	}

	[TestMethod]
	public void LastWeeklyWinnerAnnouncement_GetSet_Works()
	{
		DateTime now = DateTime.UtcNow;
		BotState state = new(_loggerMock)
		{
			LastWeeklyWinnerAnnouncement = now
		};
		Assert.AreEqual(now, state.LastWeeklyWinnerAnnouncement);

		state.LastWeeklyWinnerAnnouncement = null;
		Assert.IsNull(state.LastWeeklyWinnerAnnouncement);
	}

	[TestMethod]
	public void LastMissedUploadsCheck_GetSet_Works()
	{
		// Arrange.
		BotState state = new(_loggerMock, Path.GetTempFileName(), autoSave: false);
		DateTimeOffset value = new(2026, 12, 13, 20, 0, 0, TimeSpan.Zero);

		// Act.
		state.LastMissedUploadsCheck = value;

		// Assert.
		Assert.AreEqual(value, state.LastMissedUploadsCheck);
	}

	[TestMethod]
	public void LastMissedReplayResultsCheck_GetSet_Works()
	{
		// Arrange.
		BotState state = new(_loggerMock, Path.GetTempFileName(), autoSave: false);
		DateTimeOffset value = new(2026, 12, 13, 20, 0, 0, TimeSpan.Zero);

		// Act.
		state.LastMissedReplayResultsCheck = value;

		// Assert.
		Assert.AreEqual(value, state.LastMissedReplayResultsCheck);
	}

	[TestMethod]
	public void LastReportedDeploymentId_GetSet_Works()
	{
		// Arrange & Act.
		BotState state = new(_loggerMock, Path.GetTempFileName(), autoSave: false)
		{
			LastReportedDeploymentId = "id-1"
		};

		// Assert.
		Assert.AreEqual("id-1", state.LastReportedDeploymentId);
	}

	[TestMethod]
	public async Task ReportedHofTierProblems_IsKept_AfterARestart()
	{
		// Arrange.
		string folder = Directory.CreateTempSubdirectory("botstate-").FullName;

		try
		{
			string file = Path.Combine(folder, "botstate.json");
			BotState state = new(_loggerMock, file, autoSave: false)
			{
				ReportedHofTierProblems = "problem"
			};
			await state.SaveAsync();
			BotState restarted = new(_loggerMock, file, autoSave: false);

			// Act.
			await restarted.LoadAsync();

			// Assert.
			Assert.AreEqual("problem", restarted.ReportedHofTierProblems);
		}
		finally
		{
			Directory.Delete(folder, recursive: true);
		}
	}

	[TestMethod]
	public async Task PendingScriptsWarningDeploymentId_IsKept_AfterARestart()
	{
		// Arrange.
		string folder = Directory.CreateTempSubdirectory("botstate-").FullName;

		try
		{
			string file = Path.Combine(folder, "botstate.json");
			BotState state = new(_loggerMock, file, autoSave: false)
			{
				PendingScriptsWarningDeploymentId = "id-1"
			};
			await state.SaveAsync();
			BotState restarted = new(_loggerMock, file, autoSave: false);

			// Act.
			await restarted.LoadAsync();

			// Assert.
			Assert.AreEqual("id-1", restarted.PendingScriptsWarningDeploymentId);
		}
		finally
		{
			Directory.Delete(folder, recursive: true);
		}
	}

	[TestMethod]
	public void SetWaitingForModerator_AddsAndRemovesTheMemberOnce()
	{
		// Arrange.
		BotState state = new(_loggerMock, Path.GetTempFileName(), autoSave: false);

		// Act.
		state.SetWaitingForModerator(1, true);
		state.SetWaitingForModerator(1, true);
		state.SetWaitingForModerator(2, true);
		state.SetWaitingForModerator(2, false);
		state.SetWaitingForModerator(3, false);

		// Assert.
		CollectionAssert.AreEqual(new ulong[] { 1 }, state.GetMembersWaitingForModerator().ToArray());
	}

	[TestMethod]
	public void SetRegistrationStarted_RemembersAndForgetsTheStart()
	{
		// Arrange.
		BotState state = new(_loggerMock, Path.GetTempFileName(), autoSave: false);
		DateTimeOffset started = new(2026, 12, 14, 7, 0, 0, TimeSpan.Zero);

		// Act.
		state.SetRegistrationStarted(1, started);
		state.SetRegistrationStarted(1, started);
		state.SetRegistrationStarted(2, started);
		state.SetRegistrationStarted(2, null);
		state.SetRegistrationStarted(3, null);

		// Assert.
		Assert.AreEqual(started, state.GetRegistrationStarted(1));
		Assert.IsNull(state.GetRegistrationStarted(2));
		CollectionAssert.AreEqual(new ulong[] { 1 }, state.GetMembersRegistering().ToArray());
	}

	[TestMethod]
	public async Task SetRegistrationStarted_SavesTheState_WhenAutoSaveIsOn()
	{
		// Arrange.
		string tempFile = Path.GetTempFileName();
		BotState state = new(_loggerMock, tempFile);
		DateTimeOffset started = new(2026, 12, 14, 7, 0, 0, TimeSpan.Zero);

		try
		{
			// Act.
			state.SetRegistrationStarted(42, started);
			BotState loaded = new(_loggerMock, tempFile, autoSave: false);

			// The save runs in the background; wait until it is written.
			for (int attempt = 0; attempt < 100 && loaded.GetRegistrationStarted(42) == null; attempt++)
			{
				await Task.Delay(20, TestContext.CancellationToken);
				loaded = await TryLoadAsync(tempFile);
			}

			// Assert.
			Assert.AreEqual(started, loaded.GetRegistrationStarted(42));
		}
		finally
		{
			await DeleteWhenSavedAsync(tempFile);
		}
	}

	[TestMethod]
	public async Task SetWaitingForModerator_SavesTheState_WhenAutoSaveIsOn()
	{
		// Arrange.
		string tempFile = Path.GetTempFileName();
		BotState state = new(_loggerMock, tempFile);

		try
		{
			// Act.
			state.SetWaitingForModerator(42, true);
			state.LastMissedUploadsCheck = new DateTimeOffset(2026, 12, 13, 20, 0, 0, TimeSpan.Zero);
			state.LastReportedDeploymentId = "id-1";
			BotState loaded = new(_loggerMock, tempFile, autoSave: false);

			// The saves run in the background; wait until the last one is written.
			for (int attempt = 0; attempt < 100 && (loaded.LastMissedUploadsCheck == null || loaded.LastReportedDeploymentId == null || loaded.GetMembersWaitingForModerator().Count == 0); attempt++)
			{
				await Task.Delay(20, TestContext.CancellationToken);
				loaded = await TryLoadAsync(tempFile);
			}

			// Assert.
			CollectionAssert.AreEqual(new ulong[] { 42 }, loaded.GetMembersWaitingForModerator().ToArray());
			Assert.AreEqual(new DateTimeOffset(2026, 12, 13, 20, 0, 0, TimeSpan.Zero), loaded.LastMissedUploadsCheck);
			Assert.AreEqual("id-1", loaded.LastReportedDeploymentId);
		}
		finally
		{
			await DeleteWhenSavedAsync(tempFile);
		}
	}

	[TestMethod]
	public void SetNicknameProblem_RemembersAndForgetsTheProblem()
	{
		// Arrange.
		BotState state = new(_loggerMock, autoSave: false);
		NicknameProblem problem = new()
		{
			Since = new DateTime(2026, 12, 18),
			Days = 3,
			LastCounted = new DateTime(2026, 12, 20)
		};

		// Act.
		state.SetNicknameProblem(1, problem);
		state.SetNicknameProblem(2, problem);
		state.SetNicknameProblem(2, null);
		state.SetNicknameProblem(3, null);
		problem.Days = 99; // The state keeps its own copy.

		// Assert.
		NicknameProblem? stored = state.GetNicknameProblem(1);
		Assert.IsNotNull(stored);
		Assert.AreEqual(new DateTime(2026, 12, 18), stored.Since);
		Assert.AreEqual(3, stored.Days);
		Assert.AreEqual(new DateTime(2026, 12, 20), stored.LastCounted);
		Assert.IsNull(state.GetNicknameProblem(2));
		CollectionAssert.AreEqual(new ulong[] { 1 }, state.GetMembersWithNicknameProblem().ToArray());
	}

	[TestMethod]
	public void SetLastOnline_RemembersTheLatestTime_AndSinceWhenItIsRecorded()
	{
		// Arrange.
		BotState state = new(_loggerMock, autoSave: false);
		DateTimeOffset first = new(2026, 12, 20, 10, 0, 0, TimeSpan.Zero);

		// Act.
		state.SetLastOnline(1, first);
		state.SetLastOnline(1, first.AddMinutes(1));
		state.SetLastOnline(2, first.AddMinutes(10));

		// Assert.
		Assert.AreEqual(first, state.LastOnlineRecordedSince);
		Assert.AreEqual(first.AddMinutes(1), state.GetLastOnline(1));
		Assert.AreEqual(first.AddMinutes(10), state.GetLastOnline(2));
		Assert.IsNull(state.GetLastOnline(3));
	}

	[TestMethod]
	public async Task SetLastOnline_SavesAtMostEveryFewMinutes()
	{
		// Arrange.
		string tempFile = Path.GetTempFileName();
		BotState state = new(_loggerMock, tempFile);
		DateTimeOffset first = new(2026, 12, 20, 10, 0, 0, TimeSpan.Zero);

		try
		{
			// Act.
			state.SetLastOnline(1, first); // The first record is saved.
			await WaitUntilSavedAsync(tempFile, loaded => loaded.GetLastOnline(1) != null);
			state.SetLastOnline(2, first.AddMinutes(1)); // Too soon: not saved.
			state.SetLastOnline(3, first + BotState.LastOnlineSaveInterval); // Saved, with member 2.
			BotState loaded = await WaitUntilSavedAsync(tempFile, loaded => loaded.GetLastOnline(3) != null);

			// Assert.
			Assert.AreEqual(first.AddMinutes(1), loaded.GetLastOnline(2));
			Assert.AreEqual(first, loaded.LastOnlineRecordedSince);
		}
		finally
		{
			await DeleteWhenSavedAsync(tempFile);
		}
	}

	[TestMethod]
	public async Task SetLastOnline_DoesNotSave_WithinTheInterval()
	{
		// Arrange.
		string tempFile = Path.GetTempFileName();
		BotState state = new(_loggerMock, tempFile);
		DateTimeOffset first = new(2026, 12, 20, 10, 0, 0, TimeSpan.Zero);

		try
		{
			state.SetLastOnline(1, first);
			await WaitUntilSavedAsync(tempFile, loaded => loaded.GetLastOnline(1) != null);

			// Act.
			state.SetLastOnline(2, first.AddMinutes(1));
			await Task.Delay(200, TestContext.CancellationToken);

			// Assert.
			BotState loaded = await TryLoadAsync(tempFile);
			Assert.IsNull(loaded.GetLastOnline(2));
		}
		finally
		{
			await DeleteWhenSavedAsync(tempFile);
		}
	}

	[TestMethod]
	public void ForgetMember_ForgetsLastOnlineAndTheNicknameProblem()
	{
		// Arrange.
		BotState state = new(_loggerMock, autoSave: false);
		state.SetLastOnline(1, DateTimeOffset.UtcNow);
		state.SetNicknameProblem(1, new NicknameProblem { Days = 1 });
		state.SetLastOnline(2, DateTimeOffset.UtcNow);

		// Act.
		state.ForgetMember(1);
		state.ForgetMember(3);

		// Assert.
		Assert.IsNull(state.GetLastOnline(1));
		Assert.IsNull(state.GetNicknameProblem(1));
		Assert.IsNotNull(state.GetLastOnline(2));
	}

	[TestMethod]
	public async Task ForgetMember_SavesTheState_WhenItKnewTheMember()
	{
		// Arrange.
		string tempFile = Path.GetTempFileName();
		BotState state = new(_loggerMock, tempFile);
		state.SetNicknameProblem(1, new NicknameProblem { Days = 1 });

		try
		{
			await WaitUntilSavedAsync(tempFile, loaded => loaded.GetNicknameProblem(1) != null);

			// Act.
			state.ForgetMember(1);
			BotState loaded = await WaitUntilSavedAsync(tempFile, loaded => loaded.GetNicknameProblem(1) == null);

			// Assert.
			Assert.IsEmpty(loaded.GetMembersWithNicknameProblem());
		}
		finally
		{
			await DeleteWhenSavedAsync(tempFile);
		}
	}

	[TestMethod]
	public async Task ClanRoleRequests_AreKept_AfterARestart()
	{
		// Arrange.
		string tempFile = Path.GetTempFileName();
		BotState state = new(_loggerMock, tempFile);
		ClanRoleRequest request = new()
		{
			MessageId = 10,
			MemberId = 1,
			PlayerName = "Test_Player",
			AccountId = 42,
			ClanId = 865,
			ClanTag = "NLBE",
			HasConflict = true
		};

		try
		{
			// Act.
			state.SetClanRoleRequest(new ClanRoleRequest { MessageId = 11 });
			state.SetClanRoleRequest(request);
			state.RemoveClanRoleRequest(11);
			state.RemoveClanRoleRequest(12);
			state.SetRefusedClanRole(1, "NLBE");
			BotState loaded = await WaitUntilSavedAsync(tempFile, loaded => loaded.GetRefusedClanRole(1) != null);

			// Assert.
			Assert.AreEqual(request, loaded.GetClanRoleRequest(10));
			Assert.IsNull(loaded.GetClanRoleRequest(11));
			Assert.HasCount(1, loaded.GetClanRoleRequests());
			Assert.AreEqual("NLBE", loaded.GetRefusedClanRole(1));
		}
		finally
		{
			await DeleteWhenSavedAsync(tempFile);
		}
	}

	[TestMethod]
	public void SetRefusedClanRole_ForgetsTheRefusal_WhenThereIsNoClan()
	{
		// Arrange.
		BotState state = new(_loggerMock, autoSave: false);
		state.SetRefusedClanRole(1, "NLBE");
		state.SetRefusedClanRole(2, "NLBE2");

		// Act.
		state.SetRefusedClanRole(1, null);
		state.SetRefusedClanRole(3, null);
		state.ForgetMember(2);

		// Assert.
		Assert.IsNull(state.GetRefusedClanRole(1));
		Assert.IsNull(state.GetRefusedClanRole(2));
	}

	/// <summary>
	/// Saves run in the background: reads the file until <paramref name="saved"/> holds, or gives up after two seconds.
	/// </summary>
	private async Task<BotState> WaitUntilSavedAsync(string stateFile, Func<BotState, bool> saved)
	{
		BotState loaded = await TryLoadAsync(stateFile);

		for (int attempt = 0; attempt < 100 && !saved(loaded); attempt++)
		{
			await Task.Delay(20, TestContext.CancellationToken);
			loaded = await TryLoadAsync(stateFile);
		}

		return loaded;
	}

	private async Task<BotState> TryLoadAsync(string file)
	{
		BotState state = new(_loggerMock, file, autoSave: false);

		try
		{
			await state.LoadAsync();
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			// Being replaced right now.
		}

		return state;
	}

	/// <summary>
	/// Deletes the file once the background saves are done writing it.
	/// </summary>
	private async Task DeleteWhenSavedAsync(string file)
	{
		for (int attempt = 0; attempt < 50; attempt++)
		{
			try
			{
				File.Delete(file);
				File.Delete(file + ".bak");
				return;
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				await Task.Delay(20, TestContext.CancellationToken);
			}
		}
	}

	[TestMethod]
	public void IgnoreCommands_IsThreadSafe()
	{
		BotState state = new(_loggerMock);
		int exceptions = 0;

		Parallel.For(0, 10000, i =>
		{
			try
			{
				if (i % 2 == 0)
				{
					state.IgnoreCommands = true;
				}
				else
				{
					_ = state.IgnoreCommands;
				}
			}
			catch
			{
				Interlocked.Increment(ref exceptions);
			}
		});

		Assert.AreEqual(0, exceptions, "No exceptions should be thrown during concurrent access.");
	}

	[TestMethod]
	public void WeeklyEventWinner_IsThreadSafe()
	{
		BotState state = new(_loggerMock);
		int exceptions = 0;
		WeeklyEventWinner winner = new()
		{
			UserId = 1,
			LastEventDate = DateTime.UtcNow
		};

		Parallel.For(0, 10000, i =>
		{
			try
			{
				if (i % 2 == 0)
				{
					state.WeeklyEventWinner = winner;
				}
				else
				{
					_ = state.WeeklyEventWinner;
				}
			}
			catch
			{
				Interlocked.Increment(ref exceptions);
			}
		});

		Assert.AreEqual(0, exceptions, "No exceptions should be thrown during concurrent access.");
	}

	[TestMethod]
	public async Task LoadAsync_LogsSummary_WhenStateIsLoaded()
	{
		// Arrange.
		string tempFile = Path.GetTempFileName();
		await File.WriteAllTextAsync(tempFile, """{ "IgnoreEvents": true, "IgnoreCommands": false, "MembersWaitingForModerator": [1, 2], "LastOnline": { "7": "2026-12-20T10:00:00+00:00" } }""", TestContext.CancellationToken);
		BotState state = new(_loggerMock, tempFile, autoSave: false);

		try
		{
			// Act.
			await state.LoadAsync();

			// Assert.
			_loggerMock.Received(1).Log(
				LogLevel.Information,
				Arg.Any<EventId>(),
				Arg.Is<object>(v => v!.ToString()! == $"Bot state loaded from {tempFile}: IgnoreEvents=True, IgnoreCommands=False, members waiting for a moderator: 2, registrations running: 0, nickname problems: 0, members seen online: 1."),
				null,
				Arg.Any<Func<object, Exception?, string>>());
		}
		finally
		{
			File.Delete(tempFile);
			File.Delete(tempFile + ".bak");
		}
	}

	[TestMethod]
	public async Task LoadAsync_LogsDefaultState_WhenFileDoesNotExist()
	{
		// Arrange.
		string tempFile = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
		BotState state = new(_loggerMock, tempFile, autoSave: false);

		// Act.
		await state.LoadAsync();

		// Assert.
		_loggerMock.Received(1).Log(
			LogLevel.Information,
			Arg.Any<EventId>(),
			Arg.Is<object>(v => v!.ToString()! == $"Bot state file {tempFile} not found; starting with the default state."),
			null,
			Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task LoadAsync_LogsDefaultState_WhenFileIsEmpty()
	{
		// Arrange.
		string tempFile = Path.GetTempFileName();
		BotState state = new(_loggerMock, tempFile, autoSave: false);

		try
		{
			// Act.
			await state.LoadAsync();

			// Assert.
			_loggerMock.Received(1).Log(
				LogLevel.Information,
				Arg.Any<EventId>(),
				Arg.Is<object>(v => v!.ToString()! == $"Bot state file {tempFile} is empty; starting with the default state."),
				null,
				Arg.Any<Func<object, Exception?, string>>());
		}
		finally
		{
			File.Delete(tempFile);
			File.Delete(tempFile + ".bak");
		}
	}

	[TestMethod]
	public async Task LoadAsync_ThrowsWithTheFileName_WhenJsonIsCorrupt()
	{
		// Arrange.
		string tempFile = Path.GetTempFileName();
		await File.WriteAllTextAsync(tempFile, "{ \"IgnoreEvents\": ", TestContext.CancellationToken);
		BotState state = new(_loggerMock, tempFile, autoSave: false);

		try
		{
			// Act.
			InvalidDataException ex = await Assert.ThrowsExactlyAsync<InvalidDataException>(state.LoadAsync);

			// Assert.
			Assert.StartsWith($"Bot state file {tempFile} is corrupt", ex.Message);
			Assert.IsInstanceOfType<System.Text.Json.JsonException>(ex.InnerException);
		}
		finally
		{
			File.Delete(tempFile);
			File.Delete(tempFile + ".bak");
		}
	}

	[TestMethod]
	public async Task SaveInBackgroundAsync_LogsError_WhenTheStateCannotBeSaved()
	{
		// Arrange.
		string stateFile = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "botstate.json"); // The folder does not exist.
		BotState state = new(_loggerMock, stateFile, autoSave: false);

		// Act.
		await state.SaveInBackgroundAsync();

		// Assert.
		_loggerMock.Received(1).Log(
			LogLevel.Error,
			Arg.Any<EventId>(),
			Arg.Is<object>(v => v!.ToString()! == $"Bot state could not be saved to {stateFile}."),
			Arg.Any<DirectoryNotFoundException>(),
			Arg.Any<Func<object, Exception?, string>>());
	}
}
