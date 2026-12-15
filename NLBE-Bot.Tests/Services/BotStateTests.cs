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
			WeeklyEventWinner = new WeeklyEventWinner { UserId = 42, LastEventDate = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc) },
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
		}
		finally
		{
			File.Delete(tempFile);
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
	public void LastReportedDeploymentId_GetSet_Works()
	{
		// Arrange.
		BotState state = new(_loggerMock, Path.GetTempFileName(), autoSave: false);

		// Act.
		state.LastReportedDeploymentId = "id-1";

		// Assert.
		Assert.AreEqual("id-1", state.LastReportedDeploymentId);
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

	private async Task<BotState> TryLoadAsync(string file)
	{
		BotState state = new(_loggerMock, file, autoSave: false);

		try
		{
			await state.LoadAsync();
		}
		catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException)
		{
			// Still being written.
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
				return;
			}
			catch (IOException)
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
		await File.WriteAllTextAsync(tempFile, """{ "IgnoreEvents": true, "IgnoreCommands": false, "MembersWaitingForModerator": [1, 2] }""", TestContext.CancellationToken);
		BotState state = new(_loggerMock, tempFile, autoSave: false);

		try
		{
			// Act.
			await state.LoadAsync();

			// Assert.
			_loggerMock.Received(1).Log(
				LogLevel.Information,
				Arg.Any<EventId>(),
				Arg.Is<object>(v => v!.ToString()! == $"Bot state loaded from {tempFile}: IgnoreEvents=True, IgnoreCommands=False, members waiting for a moderator: 2, registrations running: 0."),
				null,
				Arg.Any<Func<object, Exception?, string>>());
		}
		finally
		{
			File.Delete(tempFile);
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
