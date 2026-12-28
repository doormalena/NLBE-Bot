namespace NLBE_Bot.Tests.Services;

using Microsoft.Extensions.Logging;
using NLBE_Bot.Models;
using NLBE_Bot.Services;
using NSubstitute;

[TestClass]
public class DeploymentStatusReaderTests
{
	private const string ValidJson = """
		{
		  "id": "6f1c2c9e-0b7a-4c55-9a43-2f0c3e1d8b11",
		  "outcome": "rolled-back",
		  "previousVersion": "3.8.31",
		  "version": "3.8.32",
		  "timeUtc": "2026-12-15T19:21:00Z",
		  "reason": "not-ready",
		  "releaseUrl": "https://github.com/example/example/releases/tag/v3.8.32"
		}
		""";

	private ILogger<DeploymentStatusReader>? _loggerMock;
	private string _file = string.Empty;

	[TestInitialize]
	public void Setup()
	{
		_loggerMock = Substitute.For<ILogger<DeploymentStatusReader>>();
		_file = Path.Combine(Path.GetTempPath(), "deploy-status-" + Guid.NewGuid().ToString("N") + ".json");
	}

	[TestCleanup]
	public void Cleanup()
	{
		File.Delete(_file);
	}

	[TestMethod]
	public void Constructor_ThrowsArgumentNullException_WhenADependencyIsNull()
	{
		// Act & Assert.
		Assert.ThrowsExactly<ArgumentNullException>(() => new DeploymentStatusReader(null!, _file));
		Assert.ThrowsExactly<ArgumentNullException>(() => new DeploymentStatusReader(_loggerMock!, null!));
	}

	[TestMethod]
	public void Read_ReturnsNull_WhenTheFileDoesNotExist()
	{
		// Arrange.
		DeploymentStatusReader reader = new(_loggerMock!, _file);

		// Act.
		DeploymentStatus? status = reader.Read();

		// Assert.
		Assert.IsNull(status);
		VerifyNoWarning();
	}

	[TestMethod]
	public void Read_ReturnsTheStatus_WhenTheFileIsValid()
	{
		// Arrange.
		File.WriteAllText(_file, ValidJson);
		DeploymentStatusReader reader = new(_loggerMock!, _file);

		// Act.
		DeploymentStatus? status = reader.Read();

		// Assert.
		Assert.IsNotNull(status);
		Assert.AreEqual("6f1c2c9e-0b7a-4c55-9a43-2f0c3e1d8b11", status.Id);
		Assert.AreEqual(DeploymentStatus.RolledBack, status.Outcome);
		Assert.AreEqual("3.8.31", status.PreviousVersion);
		Assert.AreEqual("3.8.32", status.Version);
		Assert.AreEqual("not-ready", status.Reason);
		Assert.AreEqual(new DateTime(2026, 12, 15, 19, 21, 0, DateTimeKind.Utc), status.TimeUtc);
		Assert.AreEqual("https://github.com/example/example/releases/tag/v3.8.32", status.ReleaseUrl);
	}

	[TestMethod]
	[DataRow("", null)]
	[DataRow(", \"scriptsFingerprint\": null", null)]
	[DataRow(", \"scriptsFingerprint\": \"abc\"", "abc")]
	// Not a text: malformed, but the deployment is still reported.
	[DataRow(", \"scriptsFingerprint\": 12", "")]
	[DataRow(", \"scriptsFingerprint\": { \"a\": [1, 2] }", "")]
	public void Read_KeepsTheStatus_WhateverTheFingerprintIs(string json, string? expected)
	{
		// Arrange.
		File.WriteAllText(_file, ValidJson.TrimEnd().TrimEnd('}') + json + "}");
		DeploymentStatusReader reader = new(_loggerMock!, _file);

		// Act.
		DeploymentStatus? status = reader.Read();

		// Assert.
		Assert.IsNotNull(status);
		Assert.AreEqual("3.8.32", status.Version);
		Assert.AreEqual(expected, status.ScriptsFingerprint);
		VerifyNoWarning();
	}

	[TestMethod]
	public void Read_ReadsTheFile_WhenTheUpdaterKeepsItOpen()
	{
		// Arrange.
		File.WriteAllText(_file, ValidJson);
		using FileStream writer = new(_file, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
		DeploymentStatusReader reader = new(_loggerMock!, _file);

		// Act.
		DeploymentStatus? status = reader.Read();

		// Assert.
		Assert.IsNotNull(status);
	}

	[TestMethod]
	public void Read_DoesNotParseAgain_WhenTheFileDidNotChange()
	{
		// Arrange.
		File.WriteAllText(_file, "not json");
		DeploymentStatusReader reader = new(_loggerMock!, _file);

		// Act.
		reader.Read();
		reader.Read();
		reader.Read();

		// Assert.
		VerifyWarning("is not valid JSON", 1);
	}

	[TestMethod]
	public void Read_ReturnsTheNewStatus_WhenTheFileChanged()
	{
		// Arrange.
		File.WriteAllText(_file, ValidJson);
		DeploymentStatusReader reader = new(_loggerMock!, _file);
		DeploymentStatus? first = reader.Read();

		// Act.
		File.WriteAllText(_file, ValidJson.Replace("rolled-back", "refused").Replace("6f1c2c9e", "7a1c2c9e"));
		File.SetLastWriteTimeUtc(_file, DateTime.UtcNow.AddMinutes(5));
		DeploymentStatus? second = reader.Read();

		// Assert.
		Assert.AreEqual("rolled-back", first!.Outcome);
		Assert.AreEqual("refused", second!.Outcome);
	}

	[TestMethod]
	public void Read_ReturnsNull_WhenTheFileIsRemoved()
	{
		// Arrange.
		File.WriteAllText(_file, ValidJson);
		DeploymentStatusReader reader = new(_loggerMock!, _file);
		reader.Read();

		// Act.
		File.Delete(_file);
		DeploymentStatus? status = reader.Read();

		// Assert.
		Assert.IsNull(status);
	}

	[TestMethod]
	public void Read_ReturnsNullAndWarns_WhenTheFileIsEmpty()
	{
		// Arrange.
		File.WriteAllText(_file, "  ");
		DeploymentStatusReader reader = new(_loggerMock!, _file);

		// Act.
		DeploymentStatus? status = reader.Read();

		// Assert.
		Assert.IsNull(status);
		VerifyWarning("is empty", 1);
	}

	[TestMethod]
	public void Read_ReturnsNullAndWarns_WhenTheJsonIsInvalid()
	{
		// Arrange.
		File.WriteAllText(_file, "{ \"id\": ");
		DeploymentStatusReader reader = new(_loggerMock!, _file);

		// Act.
		DeploymentStatus? status = reader.Read();

		// Assert.
		Assert.IsNull(status);
		VerifyWarning("is not valid JSON", 1);
	}

	[TestMethod]
	public void Read_ReturnsNullAndWarns_WhenTheOutcomeIsUnknown()
	{
		// Arrange.
		File.WriteAllText(_file, ValidJson.Replace("rolled-back", "exploded"));
		DeploymentStatusReader reader = new(_loggerMock!, _file);

		// Act.
		DeploymentStatus? status = reader.Read();

		// Assert.
		Assert.IsNull(status);
		VerifyWarning("is ignored", 1);
	}

	[TestMethod]
	public void Read_ReturnsNullAndWarns_WhenTheIdIsMissing()
	{
		// Arrange.
		File.WriteAllText(_file, ValidJson.Replace("6f1c2c9e-0b7a-4c55-9a43-2f0c3e1d8b11", ""));
		DeploymentStatusReader reader = new(_loggerMock!, _file);

		// Act.
		DeploymentStatus? status = reader.Read();

		// Assert.
		Assert.IsNull(status);
		VerifyWarning("is ignored", 1);
	}

	[TestMethod]
	[DataRow("3.8")]
	[DataRow("v3.8.32")]
	[DataRow("3.8.32 **bold**")]
	public void Read_ReturnsNullAndWarns_WhenAVersionIsMalformed(string version)
	{
		// Arrange.
		File.WriteAllText(_file, ValidJson.Replace("\"3.8.32\"", "\"" + version + "\""));
		DeploymentStatusReader reader = new(_loggerMock!, _file);

		// Act.
		DeploymentStatus? status = reader.Read();

		// Assert.
		Assert.IsNull(status);
		VerifyWarning("is ignored", 1);
	}

	[TestMethod]
	public void Read_ReturnsNullAndDoesNotCache_WhenTheFileIsLocked()
	{
		// Arrange.
		File.WriteAllText(_file, ValidJson);
		DeploymentStatusReader reader = new(_loggerMock!, _file);
		DeploymentStatus? locked;

		using (new FileStream(_file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
		{
			// Act.
			locked = reader.Read();
		}

		DeploymentStatus? unlocked = reader.Read();

		// Assert.
		Assert.IsNull(locked);
		Assert.IsNotNull(unlocked);
	}

	private void VerifyNoWarning()
	{
		_loggerMock!.DidNotReceive().Log(LogLevel.Warning, Arg.Any<EventId>(), Arg.Any<object>(), Arg.Any<Exception?>(), Arg.Any<Func<object, Exception?, string>>());
	}

	private void VerifyWarning(string text, int times)
	{
		_loggerMock!.Received(times).Log(LogLevel.Warning, Arg.Any<EventId>(), Arg.Is<object>(o => o.ToString()!.Contains(text)), Arg.Any<Exception?>(), Arg.Any<Func<object, Exception?, string>>());
	}
}
