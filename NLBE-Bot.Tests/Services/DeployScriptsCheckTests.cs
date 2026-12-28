namespace NLBE_Bot.Tests.Services;

using Microsoft.Extensions.Logging;
using NLBE_Bot.Models;
using NLBE_Bot.Services;
using NSubstitute;

[TestClass]
public class DeployScriptsCheckTests
{
	/// <summary>
	/// The same example as in NlbeDeploy.Functions.Tests.ps1: the updater must calculate the same value.
	/// </summary>
	private const string ExampleFingerprint = "be34b42e7865667c36070dadddb2a885098333d72555744c89b6bd25636069c8";
	private const string OtherFingerprint = "0e34b42e7865667c36070dadddb2a885098333d72555744c89b6bd25636069c8";

	private ILogger<DeployScriptsCheck>? _loggerMock;
	private string _folder = string.Empty;
	private DeployScriptsCheck? _check;

	[TestInitialize]
	public void Setup()
	{
		_loggerMock = Substitute.For<ILogger<DeployScriptsCheck>>();
		_folder = Directory.CreateTempSubdirectory("deploy-scripts-").FullName;
		File.WriteAllText(Path.Combine(_folder, "Deploy-NlbeBot.ps1"), "first\n");
		File.WriteAllText(Path.Combine(_folder, "NlbeDeploy.Functions.ps1"), "second\r\n");
		_check = new(_loggerMock, _folder);
	}

	[TestCleanup]
	public void Cleanup()
	{
		Directory.Delete(_folder, recursive: true);
	}

	private static DeploymentStatus Status(string? fingerprint, string outcome = DeploymentStatus.Updated, string previousVersion = "3.9.0")
	{
		return new DeploymentStatus { Id = "id-1", Outcome = outcome, PreviousVersion = previousVersion, Version = "3.10.0", ScriptsFingerprint = fingerprint };
	}

	[TestMethod]
	public void Constructor_ThrowsArgumentNullException_WhenADependencyIsNull()
	{
		// Act & Assert.
		Assert.ThrowsExactly<ArgumentNullException>(() => new DeployScriptsCheck(null!, _folder));
		Assert.ThrowsExactly<ArgumentNullException>(() => new DeployScriptsCheck(_loggerMock!, null!));
	}

	[TestMethod]
	public void AreOutdated_ReturnsFalse_WhenTheUpdaterRanTheSameScripts()
	{
		// Act.
		bool outdated = _check!.AreOutdated(Status(ExampleFingerprint));

		// Assert.
		Assert.IsFalse(outdated);
		VerifyWarnings(0);
	}

	[TestMethod]
	[DataRow(OtherFingerprint)]
	[DataRow(null)] // Written by an updater that does not record a fingerprint yet.
	public void AreOutdated_ReturnsTrue_WhenTheUpdaterRanOtherScripts(string? fingerprint)
	{
		// Act.
		bool outdated = _check!.AreOutdated(Status(fingerprint));

		// Assert.
		Assert.IsTrue(outdated);
		VerifyWarnings(1, "are outdated");
	}

	[TestMethod]
	[DataRow(DeploymentStatus.RolledBack, "3.9.0")]
	[DataRow(DeploymentStatus.Refused, "3.9.0")]
	[DataRow(DeploymentStatus.Updated, "3.11.0")]
	[DataRow(DeploymentStatus.Updated, "3.10.0")]
	public void AreOutdated_ReturnsFalse_WhenNoHigherVersionWasInstalled(string outcome, string previousVersion)
	{
		// Act.
		bool outdated = _check!.AreOutdated(Status(null, outcome, previousVersion));

		// Assert.
		Assert.IsFalse(outdated);
		VerifyWarnings(0);
	}

	[TestMethod]
	[DataRow("")]
	[DataRow("be34b42e")]
	[DataRow("BE34B42E7865667C36070DADDDB2A885098333D72555744C89B6BD25636069C8")]
	[DataRow(ExampleFingerprint + "\n")]
	[DataRow(ExampleFingerprint + " @everyone")]
	public void AreOutdated_ReturnsFalseAndLogs_WhenTheFingerprintIsMalformed(string fingerprint)
	{
		// Act.
		bool outdated = _check!.AreOutdated(Status(fingerprint));

		// Assert.
		Assert.IsFalse(outdated);
		VerifyWarnings(1, "is malformed");
	}

	[TestMethod]
	[DataRow("Deploy-NlbeBot.ps1")]
	[DataRow("NlbeDeploy.Functions.ps1")]
	public void AreOutdated_ReturnsFalseAndLogs_WhenThePackageMissesAScript(string name)
	{
		// Arrange.
		File.Delete(Path.Combine(_folder, name));

		// Act.
		bool outdated = _check!.AreOutdated(Status(null));

		// Assert.
		Assert.IsFalse(outdated);
		VerifyWarnings(1, "could not be read");
	}

	[TestMethod]
	public void AreOutdated_ReturnsFalseAndLogs_WhenThePackageHasNoScripts()
	{
		// Arrange.
		DeployScriptsCheck check = new(_loggerMock!, Path.Combine(_folder, "missing"));

		// Act.
		bool outdated = check.AreOutdated(Status(OtherFingerprint));

		// Assert.
		Assert.IsFalse(outdated);
		VerifyWarnings(1, "could not be read");
	}

	private void VerifyWarnings(int times, string text = "")
	{
		_loggerMock!.Received(times).Log(LogLevel.Warning, Arg.Any<EventId>(), Arg.Is<object>(o => o.ToString()!.Contains(text)), Arg.Any<Exception?>(), Arg.Any<Func<object, Exception?, string>>());
	}
}
