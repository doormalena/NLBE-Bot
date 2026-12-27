namespace NLBE_Bot.Tests.Services;

using Microsoft.Extensions.Logging;
using NLBE_Bot.Services;
using NSubstitute;

/// <summary>
/// Tests for what remains of the saved state when the bot or the server stops halfway a save.
/// </summary>
[TestClass]
public class BotStateRecoveryTests
{
	private const string IncompleteJson = "{ \"IgnoreEvents\": ";

	public TestContext TestContext { get; set; } = null!;

	private readonly ILogger<BotState> _loggerMock = Substitute.For<ILogger<BotState>>();
	private string _folder = null!;
	private string _stateFile = null!;
	private string _previousFile = null!;

	[TestInitialize]
	public void Setup()
	{
		_folder = Directory.CreateTempSubdirectory("botstate-").FullName;
		_stateFile = Path.Combine(_folder, "botstate.json");
		_previousFile = Path.Combine(_folder, "botstate.json.bak");
	}

	[TestCleanup]
	public void Cleanup()
	{
		Directory.Delete(_folder, recursive: true);
	}

	[TestMethod]
	public async Task SaveAsync_KeepsThePreviousVersion_AndLeavesNoTemporaryFile()
	{
		// Arrange.
		BotState state = CreateState();
		state.LastReportedDeploymentId = "first";
		await state.SaveAsync();
		state.LastReportedDeploymentId = "second";

		// Act.
		await state.SaveAsync();

		// Assert.
		Assert.Contains("second", await ReadAsync(_stateFile));
		Assert.Contains("first", await ReadAsync(_previousFile));
		string[] expected = ["botstate.json", "botstate.json.bak"];
		CollectionAssert.AreEquivalent(expected, Directory.GetFiles(_folder).Select(Path.GetFileName).ToArray());
	}

	[TestMethod]
	public async Task SaveAsync_LeavesTheStateFileAlone_WhenTheNewVersionCannotBeWritten()
	{
		// Arrange.
		BotState state = CreateState();
		state.LastReportedDeploymentId = "first";
		await state.SaveAsync();
		Directory.CreateDirectory(_stateFile + ".tmp"); // Makes writing the temporary file fail.
		state.LastReportedDeploymentId = "second";

		// Act.
		await Assert.ThrowsAsync<UnauthorizedAccessException>(state.SaveAsync);

		// Assert.
		Assert.Contains("first", await ReadAsync(_stateFile));
	}

	[TestMethod]
	[DataRow(IncompleteJson)]
	[DataRow("")] // After a power cut, a file can exist without its content.
	[DataRow("\0\0\0\0")]
	public async Task LoadAsync_UsesThePreviousVersionAndLogsAnError_WhenTheStateFileIsIncomplete(string content)
	{
		// Arrange.
		await SaveTwoVersionsAsync();
		await File.WriteAllTextAsync(_stateFile, content, TestContext.CancellationToken);
		BotState state = CreateState();

		// Act.
		await state.LoadAsync();

		// Assert.
		Assert.AreEqual("first", state.LastReportedDeploymentId);
		_loggerMock.Received(1).Log(
			LogLevel.Error,
			Arg.Any<EventId>(),
			Arg.Is<object>(v => v!.ToString()!.Contains(_stateFile) && v.ToString()!.Contains(_previousFile)),
			Arg.Any<Exception?>(),
			Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task LoadAsync_Throws_WhenTheStateFileAndThePreviousVersionAreIncomplete()
	{
		// Arrange.
		await File.WriteAllTextAsync(_stateFile, IncompleteJson, TestContext.CancellationToken);
		await File.WriteAllTextAsync(_previousFile, IncompleteJson, TestContext.CancellationToken);

		// Act.
		InvalidDataException ex = await Assert.ThrowsExactlyAsync<InvalidDataException>(CreateState().LoadAsync);

		// Assert.
		Assert.StartsWith($"Bot state file {_stateFile} is corrupt", ex.Message);
	}

	[TestMethod]
	public async Task LoadAsync_Throws_WhenTheStateFileIsIncompleteAndThereIsNoPreviousVersion()
	{
		// Arrange.
		await File.WriteAllTextAsync(_stateFile, IncompleteJson, TestContext.CancellationToken);

		// Act.
		InvalidDataException ex = await Assert.ThrowsExactlyAsync<InvalidDataException>(CreateState().LoadAsync);

		// Assert.
		Assert.StartsWith($"Bot state file {_stateFile} is corrupt", ex.Message);
	}

	[TestMethod]
	public async Task LoadAsync_StartsWithTheDefaultState_WhenTheStateFileWasRemoved()
	{
		// Arrange.
		await SaveTwoVersionsAsync();
		File.Delete(_stateFile);
		BotState state = CreateState();

		// Act.
		await state.LoadAsync();

		// Assert.
		Assert.IsNull(state.LastReportedDeploymentId);
	}

	[TestMethod]
	public async Task SaveAsync_DoesNotReplaceThePreviousVersionByTheIncompleteFile_AfterTheStateWasRecovered()
	{
		// Arrange.
		await SaveTwoVersionsAsync();
		await File.WriteAllTextAsync(_stateFile, IncompleteJson, TestContext.CancellationToken);
		BotState state = CreateState();
		await state.LoadAsync();
		state.LastReportedDeploymentId = "third";

		// Act.
		await state.SaveAsync();
		string previousAfterFirstSave = await ReadAsync(_previousFile);
		state.LastReportedDeploymentId = "fourth";
		await state.SaveAsync();

		// Assert.
		Assert.Contains("first", previousAfterFirstSave);
		Assert.Contains("fourth", await ReadAsync(_stateFile));
		Assert.Contains("third", await ReadAsync(_previousFile)); // From then on, the previous version is kept as usual.
	}

	[TestMethod]
	public async Task SaveAsync_TriesAgain_WhenAnotherProgramHasTheStateFileOpenForAMoment()
	{
		// Arrange.
		await SaveTwoVersionsAsync();
		BotState state = CreateState();
		state.LastReportedDeploymentId = "third";
		Task save;

		// Act.
		await using (new FileStream(_stateFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
		{
			save = state.SaveAsync();
			await Task.Delay(50, TestContext.CancellationToken);
		}

		await save;

		// Assert.
		Assert.Contains("third", await ReadAsync(_stateFile));
	}

	private BotState CreateState()
	{
		return new BotState(_loggerMock, _stateFile, autoSave: false);
	}

	/// <summary>
	/// Leaves a state file with "second" and a previous version with "first".
	/// </summary>
	private async Task SaveTwoVersionsAsync()
	{
		BotState state = CreateState();
		state.LastReportedDeploymentId = "first";
		await state.SaveAsync();
		state.LastReportedDeploymentId = "second";
		await state.SaveAsync();
	}

	private Task<string> ReadAsync(string file)
	{
		return File.ReadAllTextAsync(file, TestContext.CancellationToken);
	}
}
