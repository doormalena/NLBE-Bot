namespace NLBE_Bot.Tests.Jobs;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NLBE_Bot.Configuration;
using NLBE_Bot.Helpers;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Jobs;
using NLBE_Bot.Models;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using System.Text.RegularExpressions;

[TestClass]
public partial class ReportDeploymentJobTests
{
	private const ulong BotNotificationsChannelId = 1234;

	private const string Repository = "https://github.com/example/example";
	private const string OldVersionLink = "[v3.8.31](https://github.com/example/example/releases/tag/v3.8.31)";
	private const string NewVersionLink = "[v3.8.32](https://github.com/example/example/releases/tag/v3.8.32)";
	private const string UpdatedMessage = "\u2705 Bijgewerkt van " + OldVersionLink + " naar " + NewVersionLink + ".\n[Alle wijzigingen](https://github.com/example/example/compare/v3.8.31...v3.8.32)";

	private const string ScriptsWarning = "De deployscripts op de server zijn ouder dan die van " + NewVersionLink + ". Een beheerder moet `Update-NlbeDeployScripts.ps1` uitvoeren.\n[Uitleg](https://github.com/example/example/blob/v3.8.32/README.md#automatic-updates)";

	private static readonly DateTime Now = new(2026, 12, 15, 19, 30, 0, DateTimeKind.Utc);

	private IDeploymentStatusReader? _readerMock;
	private IDeployScriptsCheck? _scriptsCheckMock;
	private IBotState? _botStateMock;
	private ILogger<ReportDeploymentJob>? _loggerMock;
	private IDiscordGuild? _guildMock;
	private IDiscordChannel? _channelMock;
	private ReportDeploymentJob? _job;

	[TestInitialize]
	public void Setup()
	{
		IOptions<BotOptions> options = Substitute.For<IOptions<BotOptions>>();
		options.Value.Returns(new BotOptions()
		{
			ChannelIds = new()
			{
				BotNotifications = BotNotificationsChannelId
			}
		});
		_readerMock = Substitute.For<IDeploymentStatusReader>();
		_scriptsCheckMock = Substitute.For<IDeployScriptsCheck>();
		_botStateMock = Substitute.For<IBotState>();
		_loggerMock = Substitute.For<ILogger<ReportDeploymentJob>>();
		_guildMock = Substitute.For<IDiscordGuild>();
		_channelMock = Substitute.For<IDiscordChannel>();
		_guildMock.GetChannel(BotNotificationsChannelId).Returns(_channelMock);

		_job = new(_readerMock, _scriptsCheckMock, options, _botStateMock, _loggerMock)
		{
			RunningVersion = "3.8.32+Sha.ed3470a"
		};
	}

	private static DeploymentStatus Status(string outcome, string? reason = null)
	{
		return new DeploymentStatus
		{
			Id = "id-1",
			Outcome = outcome,
			PreviousVersion = "3.8.31",
			Version = "3.8.32",
			TimeUtc = new DateTime(2026, 12, 15, 19, 21, 0, DateTimeKind.Utc),
			Reason = reason,
			ReleaseUrl = "https://github.com/example/example/releases/tag/v3.8.32"
		};
	}

	[TestMethod]
	public void Constructor_ThrowsArgumentNullException_WhenADependencyIsNull()
	{
		// Arrange.
		IOptions<BotOptions> options = Substitute.For<IOptions<BotOptions>>();
		options.Value.Returns(new BotOptions());

		// Act & Assert.
		Assert.ThrowsExactly<ArgumentNullException>(() => new ReportDeploymentJob(_readerMock!, null!, options, _botStateMock!, _loggerMock!));
		Assert.ThrowsExactly<ArgumentNullException>(() => new ReportDeploymentJob(null!, _scriptsCheckMock!, options, _botStateMock!, _loggerMock!));
		Assert.ThrowsExactly<ArgumentNullException>(() => new ReportDeploymentJob(_readerMock!, _scriptsCheckMock!, null!, _botStateMock!, _loggerMock!));
		Assert.ThrowsExactly<ArgumentNullException>(() => new ReportDeploymentJob(_readerMock!, _scriptsCheckMock!, options, null!, _loggerMock!));
		Assert.ThrowsExactly<ArgumentNullException>(() => new ReportDeploymentJob(_readerMock!, _scriptsCheckMock!, options, _botStateMock!, null!));
	}

	[TestMethod]
	public void RunningVersion_DefaultsToTheVersionOfTheBot()
	{
		// Arrange.
		IOptions<BotOptions> options = Substitute.For<IOptions<BotOptions>>();
		options.Value.Returns(new BotOptions());

		// Act.
		ReportDeploymentJob job = new(_readerMock!, _scriptsCheckMock!, options, _botStateMock!, _loggerMock!);

		// Assert.
		Assert.AreEqual(Constants.Version, job.RunningVersion);
	}

	[TestMethod]
	public async Task Execute_PostsNothing_WhenThereIsNoStatus()
	{
		// Arrange.
		_readerMock!.Read().Returns((DeploymentStatus?) null);

		// Act.
		await _job!.Execute(_guildMock!, Now);

		// Assert.
		await _channelMock!.DidNotReceiveWithAnyArgs().SendMessageAsync(Arg.Any<IDiscordEmbed>());
	}

	[TestMethod]
	public async Task Execute_PostsNothing_WhenTheDeploymentWasReportedBefore()
	{
		// Arrange.
		_readerMock!.Read().Returns(Status(DeploymentStatus.Updated));
		_botStateMock!.LastReportedDeploymentId.Returns("id-1");

		// Act.
		await _job!.Execute(_guildMock!, Now);

		// Assert.
		await _channelMock!.DidNotReceiveWithAnyArgs().SendMessageAsync(Arg.Any<IDiscordEmbed>());
	}

	[TestMethod]
	public async Task Execute_PostsTheUpdateAndRemembersTheId_WhenUpdated()
	{
		// Arrange.
		_readerMock!.Read().Returns(Status(DeploymentStatus.Updated));

		// Act.
		await _job!.Execute(_guildMock!, Now);

		// Assert.
		await _channelMock!.Received(1).SendMessageAsync(EmbedArg.Is(MessageSeverity.Information, UpdatedMessage));
		_botStateMock!.Received().LastReportedDeploymentId = "id-1";
		VerifyLogged(LogLevel.Information, "Deployment reported: updated from 3.8.31 to 3.8.32");
		_loggerMock!.DidNotReceive().Log(LogLevel.Warning, Arg.Any<EventId>(), Arg.Any<object>(), Arg.Any<Exception?>(), Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task Execute_PostsTheRollbackAndLogsAWarning_WhenRolledBack()
	{
		// Arrange.
		_readerMock!.Read().Returns(Status(DeploymentStatus.RolledBack, "not-ready"));
		_job = new(_readerMock, _scriptsCheckMock!, Options(), _botStateMock!, _loggerMock!)
		{
			RunningVersion = "3.8.31"
		};

		// Act.
		await _job.Execute(_guildMock!, Now);

		// Assert.
		await _channelMock!.Received(1).SendMessageAsync(EmbedArg.Contains(MessageSeverity.Error,
			"\u274C De update naar " + NewVersionLink + " is mislukt (de nieuwe versie startte niet). Teruggezet naar " + OldVersionLink + ".\n[Maak een issue aan](" + Repository + "/issues/new?title="));
		_botStateMock!.Received().LastReportedDeploymentId = "id-1";
		VerifyLogged(LogLevel.Warning, "the update to 3.8.32 failed (not-ready); rolled back to 3.8.31");
		VerifyNoError();
	}

	[TestMethod]
	public async Task Execute_PostsTheRefusalAndLogsAWarning_WhenRefused()
	{
		// Arrange.
		_readerMock!.Read().Returns(Status(DeploymentStatus.Refused, "attestation-failed"));
		_job = new(_readerMock, _scriptsCheckMock!, Options(), _botStateMock!, _loggerMock!)
		{
			RunningVersion = "3.8.31"
		};

		// Act.
		await _job.Execute(_guildMock!, Now);

		// Assert.
		await _channelMock!.Received(1).SendMessageAsync(EmbedArg.Is(MessageSeverity.Error, "Update naar " + NewVersionLink + " niet ge\u00EFnstalleerd: de herkomst van het pakket kon niet worden gecontroleerd. " + OldVersionLink + " blijft draaien."));
		VerifyLogged(LogLevel.Warning, "was not installed (attestation-failed); 3.8.31 keeps running");
		VerifyNoError();
	}

	[TestMethod]
	public async Task Execute_WarnsAndStillReports_WhenTheRunningVersionIsNotTheExpectedOne()
	{
		// Arrange.
		_readerMock!.Read().Returns(Status(DeploymentStatus.Updated));
		_job = new(_readerMock, _scriptsCheckMock!, Options(), _botStateMock!, _loggerMock!)
		{
			RunningVersion = "3.8.30"
		};

		// Act.
		await _job.Execute(_guildMock!, Now);

		// Assert.
		VerifyLogged(LogLevel.Warning, "says version 3.8.32 is running, but this is 3.8.30");
		await _channelMock!.Received(1).SendMessageAsync(Arg.Any<IDiscordEmbed>());
		_botStateMock!.Received().LastReportedDeploymentId = "id-1";
	}

	[TestMethod]
	public async Task Execute_WarnsOnce_AndDoesNotRememberTheId_WhenThePostFails()
	{
		// Arrange.
		_readerMock!.Read().Returns(Status(DeploymentStatus.Updated));
		Exception ex = new InvalidOperationException("no network");
		_channelMock!.SendMessageAsync(Arg.Any<IDiscordEmbed>()).ThrowsAsync(ex);

		// Act.
		await _job!.Execute(_guildMock!, Now);
		await _job.Execute(_guildMock!, Now);

		// Assert.
		await _channelMock!.Received(2).SendMessageAsync(Arg.Any<IDiscordEmbed>());
		_botStateMock!.DidNotReceiveWithAnyArgs().LastReportedDeploymentId = default;
		_loggerMock!.Received(1).Log(LogLevel.Warning, Arg.Any<EventId>(), Arg.Is<object>(o => o.ToString()!.Contains("not reported yet")), ex, Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task Execute_ReportsOnALaterHeartbeat_WhenThePostFailedBefore()
	{
		// Arrange.
		_readerMock!.Read().Returns(Status(DeploymentStatus.Updated));
		_channelMock!.SendMessageAsync(Arg.Any<IDiscordEmbed>()).Returns(Task.FromException<IDiscordMessage>(new InvalidOperationException()), Task.FromResult(Substitute.For<IDiscordMessage>()));

		// Act.
		await _job!.Execute(_guildMock!, Now);
		await _job.Execute(_guildMock!, Now);

		// Assert.
		_botStateMock!.Received(1).LastReportedDeploymentId = "id-1";
	}

	[TestMethod]
	public async Task Execute_WarnsOnce_AndRetries_WhenTheChannelIsMissing()
	{
		// Arrange.
		_readerMock!.Read().Returns(Status(DeploymentStatus.Updated));
		_guildMock!.GetChannel(BotNotificationsChannelId).Returns((IDiscordChannel?) null);

		// Act.
		await _job!.Execute(_guildMock!, Now);
		await _job.Execute(_guildMock!, Now);

		// Assert.
		_botStateMock!.DidNotReceiveWithAnyArgs().LastReportedDeploymentId = default;
		_loggerMock!.Received(1).Log(LogLevel.Warning, Arg.Any<EventId>(), Arg.Is<object>(o => o.ToString()!.Contains("not reported yet")), Arg.Any<Exception?>(), Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task Execute_PostsOneWarningAfterTheReport_WhenTheScriptsAreOutdated()
	{
		// Arrange.
		ArrangeOutdatedScripts();

		// Act.
		await _job!.Execute(_guildMock!, Now);
		await _job.Execute(_guildMock!, Now);

		// Assert.
		Received.InOrder(() =>
		{
			_channelMock!.SendMessageAsync(EmbedArg.Is(MessageSeverity.Information, UpdatedMessage));
			_channelMock.SendMessageAsync(EmbedArg.Is(MessageSeverity.Warning, ScriptsWarning));
		});
		await _channelMock!.Received(2).SendMessageAsync(Arg.Any<IDiscordEmbed>());
		Assert.IsNull(_botStateMock!.PendingScriptsWarningDeploymentId);
	}

	[TestMethod]
	public async Task Execute_PostsNoWarning_WhenTheScriptsAreCurrent()
	{
		// Arrange.
		_readerMock!.Read().Returns(Status(DeploymentStatus.Updated));
		_botStateMock!.PendingScriptsWarningDeploymentId = "id-0"; // Of an earlier deployment, never posted.

		// Act.
		await _job!.Execute(_guildMock!, Now);

		// Assert.
		await _channelMock!.Received(1).SendMessageAsync(Arg.Any<IDiscordEmbed>());
		Assert.IsNull(_botStateMock.PendingScriptsWarningDeploymentId);
	}

	[TestMethod]
	public async Task Execute_PostsNoWarning_WhenTheDeploymentWasReportedByAnOlderVersion()
	{
		// Arrange.
		ArrangeOutdatedScripts();
		_botStateMock!.LastReportedDeploymentId = "id-1";

		// Act.
		await _job!.Execute(_guildMock!, Now);

		// Assert.
		await _channelMock!.DidNotReceiveWithAnyArgs().SendMessageAsync(Arg.Any<IDiscordEmbed>());
	}

	[TestMethod]
	[DataRow(false)]
	[DataRow(true)]
	public async Task Execute_OnlyRetriesTheWarning_WhenTheReportSucceededAndTheWarningFailed(bool restart)
	{
		// Arrange.
		ArrangeOutdatedScripts();
		int failures = 2;
		_channelMock!.SendMessageAsync(EmbedArg.Is(MessageSeverity.Warning, ScriptsWarning))
			.Returns(_ => failures-- > 0 ? Task.FromException<IDiscordMessage>(new InvalidOperationException("no network")) : Task.FromResult(Substitute.For<IDiscordMessage>()));

		// Act.
		await _job!.Execute(_guildMock!, Now);
		await _job.Execute(_guildMock!, Now);
		ReportDeploymentJob later = restart ? new(_readerMock!, _scriptsCheckMock!, Options(), _botStateMock!, _loggerMock!) : _job;
		await later.Execute(_guildMock!, Now);
		await later.Execute(_guildMock!, Now);

		// Assert.
		await _channelMock.Received(1).SendMessageAsync(EmbedArg.Is(MessageSeverity.Information, UpdatedMessage));
		await _channelMock.Received(3).SendMessageAsync(EmbedArg.Is(MessageSeverity.Warning, ScriptsWarning));
		VerifyLogged(LogLevel.Warning, "not reported yet (the warning about the deployment scripts)");
	}

	[TestMethod]
	public async Task Execute_PostsBothOnce_WhenTheReportFailedFirst()
	{
		// Arrange.
		ArrangeOutdatedScripts();
		int failures = 1;
		_channelMock!.SendMessageAsync(EmbedArg.Is(MessageSeverity.Information, UpdatedMessage))
			.Returns(_ => failures-- > 0 ? Task.FromException<IDiscordMessage>(new InvalidOperationException("no network")) : Task.FromResult(Substitute.For<IDiscordMessage>()));

		// Act.
		await _job!.Execute(_guildMock!, Now);
		int warningsAfterTheFailure = CountWarnings();
		await _job.Execute(_guildMock!, Now);
		await _job.Execute(_guildMock!, Now);

		// Assert.
		Assert.AreEqual(0, warningsAfterTheFailure);
		Assert.AreEqual(1, CountWarnings());
		await _channelMock.Received(2).SendMessageAsync(EmbedArg.Is(MessageSeverity.Information, UpdatedMessage));
	}

	[TestMethod]
	public async Task Execute_RemembersTheWarningBeforeTheReport_SoACrashInBetweenLosesNothing()
	{
		// Arrange.
		ArrangeOutdatedScripts();

		// Act.
		await _job!.Execute(_guildMock!, Now);

		// Assert.
		Received.InOrder(() =>
		{
			_botStateMock!.PendingScriptsWarningDeploymentId = "id-1";
			_botStateMock.LastReportedDeploymentId = "id-1";
			_botStateMock.PendingScriptsWarningDeploymentId = null;
		});
	}

	[TestMethod]
	public void BuildScriptsWarning_HasNoLinks_WhenTheReleaseUrlIsNotTheExpectedAddress()
	{
		// Arrange.
		DeploymentStatus status = Status(DeploymentStatus.Updated);
		status.ReleaseUrl = "https://example.org/";

		// Act & Assert.
		Assert.AreEqual("De deployscripts op de server zijn ouder dan die van v3.8.32. Een beheerder moet `Update-NlbeDeployScripts.ps1` uitvoeren.", ReportDeploymentJob.BuildScriptsWarning(status));
	}

	[TestMethod]
	[DataRow(null)]
	[DataRow("not a url")]
	[DataRow("http://github.com/example/example/releases/tag/v3.8.32")]
	[DataRow("https://github.com.example.org/example/example/releases/tag/v3.8.32")]
	[DataRow("https://example.org/example/example/releases/tag/v3.8.32")]
	[DataRow("https://github.com/example/example/releases/tag/v3.8.33")]
	[DataRow("https://github.com/example/example/releases/tag/3.8.32")]
	[DataRow("https://github.com/example/example/releases/tag/v3.8.32/extra")]
	[DataRow("https://github.com/example/example/releases/tag/v3.8.32?a=b")]
	[DataRow("https://github.com/example/example/releases/tag/v3.8.32#a")]
	[DataRow("https://github.com/example/example/releases/tag/v3.8.32\n")]
	[DataRow("https://github.com/example/extra/example/releases/tag/v3.8.32")]
	[DataRow("https://github.com/example/../releases/tag/v3.8.32")]
	[DataRow("https://github.com/exa)mple/example/releases/tag/v3.8.32")]
	[DataRow("https://user@github.com/example/example/releases/tag/v3.8.32")]
	public void BuildMessage_HasNoLinks_WhenTheReleaseUrlIsNotTheExpectedAddress(string? url)
	{
		// Arrange.
		DeploymentStatus updated = Status(DeploymentStatus.Updated);
		DeploymentStatus rolledBack = Status(DeploymentStatus.RolledBack, "not-ready");
		DeploymentStatus refused = Status(DeploymentStatus.Refused, "download-failed");
		updated.ReleaseUrl = url;
		rolledBack.ReleaseUrl = url;
		refused.ReleaseUrl = url;

		// Act & Assert.
		Assert.AreEqual("\u2705 Bijgewerkt van v3.8.31 naar v3.8.32.", ReportDeploymentJob.BuildMessage(updated));
		Assert.AreEqual("De update naar v3.8.32 is mislukt (de nieuwe versie startte niet). Teruggezet naar v3.8.31.", ReportDeploymentJob.BuildMessage(rolledBack));
		Assert.AreEqual("Update naar v3.8.32 niet ge\u00EFnstalleerd: het pakket kon niet worden gedownload. v3.8.31 blijft draaien.", ReportDeploymentJob.BuildMessage(refused));
	}

	[TestMethod]
	[DataRow("3.8.31", "3.8.32", true)]
	[DataRow("3.9.0", "3.10.0", true)]
	[DataRow("3.10.0", "3.9.0", false)]
	[DataRow("3.8.32", "3.8.32", false)]
	public void BuildMessage_LinksToTheComparison_OnlyWhenTheNewVersionIsHigher(string previousVersion, string version, bool expected)
	{
		// Arrange.
		DeploymentStatus status = Status(DeploymentStatus.Updated);
		SetVersions(status, previousVersion, version);

		// Act.
		string message = ReportDeploymentJob.BuildMessage(status);

		// Assert.
		string versions = "\u2705 Bijgewerkt van [v" + previousVersion + "](" + Repository + "/releases/tag/v" + previousVersion + ") naar [v" + version + "](" + Repository + "/releases/tag/v" + version + ").";
		string comparison = "\n[Alle wijzigingen](" + Repository + "/compare/v" + previousVersion + "...v" + version + ")";
		Assert.AreEqual(expected ? versions + comparison : versions, message);
	}

	[TestMethod]
	public void BuildMessage_LinksToAPrefilledIssue_WhenRolledBack()
	{
		// Arrange.
		DeploymentStatus status = Status(DeploymentStatus.RolledBack, "not-ready");

		// Act.
		(string title, string body) = ReadIssueLink(ReportDeploymentJob.BuildMessage(status));

		// Assert.
		Assert.AreEqual("Update to v3.8.32 failed and was rolled back", title);
		Assert.AreEqual("""
			The update to v3.8.32 failed, so the previous version was restored.

			- Failed version: v3.8.32
			- Restored version: v3.8.31
			- Reason code: `not-ready`
			- Time: 2026-12-15 19:21 UTC
			- Release: https://github.com/example/example/releases/tag/v3.8.32
			- Comparison: https://github.com/example/example/compare/v3.8.31...v3.8.32

			The details are in the deploy log.
			""".ReplaceLineEndings("\n"), body);
	}

	[TestMethod]
	public void BuildMessage_KeepsTheIssueTitle_WhenTheSameVersionFailsAgain()
	{
		// Arrange.
		DeploymentStatus first = Status(DeploymentStatus.RolledBack, "not-ready");
		DeploymentStatus second = Status(DeploymentStatus.RolledBack, "install-failed");
		second.Id = "id-2";
		second.PreviousVersion = "3.8.30";
		second.TimeUtc = Now;

		// Act.
		(string firstTitle, _) = ReadIssueLink(ReportDeploymentJob.BuildMessage(first));
		(string secondTitle, _) = ReadIssueLink(ReportDeploymentJob.BuildMessage(second));

		// Assert.
		Assert.AreEqual(firstTitle, secondTitle);
	}

	[TestMethod]
	public void BuildMessage_LeavesTheTimeAndComparisonOutOfTheIssue_WhenThereAreNone()
	{
		// Arrange.
		DeploymentStatus status = Status(DeploymentStatus.RolledBack, "not-ready");
		SetVersions(status, "3.10.0", "3.9.0");
		status.TimeUtc = null;

		// Act.
		(_, string body) = ReadIssueLink(ReportDeploymentJob.BuildMessage(status));

		// Assert.
		Assert.DoesNotContain("Time:", body);
		Assert.DoesNotContain("Comparison:", body);
		Assert.Contains("- Release: " + Repository + "/releases/tag/v3.9.0\n", body);
	}

	[TestMethod]
	public void BuildMessage_ShowsTheIssueTimeInUtc_WhenTheStatusHasALocalTime()
	{
		// Arrange.
		DeploymentStatus status = Status(DeploymentStatus.RolledBack, "not-ready");
		status.TimeUtc = status.TimeUtc!.Value.ToLocalTime();

		// Act.
		(_, string body) = ReadIssueLink(ReportDeploymentJob.BuildMessage(status));

		// Assert.
		Assert.Contains("- Time: 2026-12-15 19:21 UTC\n", body);
	}

	[TestMethod]
	[DataRow(null)]
	[DataRow("something-new")]
	[DataRow("Not-Ready")]
	[DataRow("not-ready) @everyone [x](https://example.org) C:\\secret")]
	public void BuildMessage_SaysUnknownInTheIssue_WhenTheReasonIsNotAKnownCode(string? reason)
	{
		// Arrange.
		DeploymentStatus status = Status(DeploymentStatus.RolledBack, reason);

		// Act.
		string message = ReportDeploymentJob.BuildMessage(status);

		// Assert.
		(_, string body) = ReadIssueLink(message);
		Assert.Contains("- Reason code: `unknown`\n", body);
		Assert.Contains("is mislukt (onbekende reden)", message);

		if (reason != null)
		{
			Assert.DoesNotContain(reason, body);
		}
	}

	[TestMethod]
	[DataRow(DeploymentStatus.Updated)]
	[DataRow(DeploymentStatus.Refused)]
	public void BuildMessage_HasNoIssueLink_WhenNotRolledBack(string outcome)
	{
		// Act.
		string message = ReportDeploymentJob.BuildMessage(Status(outcome, "download-failed"));

		// Assert.
		Assert.DoesNotContain("/issues/new", message);
		Assert.Contains(NewVersionLink, message);
	}

	[TestMethod]
	[DataRow(DeploymentStatus.Updated)]
	[DataRow(DeploymentStatus.RolledBack)]
	[DataRow(DeploymentStatus.Refused)]
	public void BuildMessage_StaysFarBelowTheLimitOfDiscord_WhenTheValuesAreAsLongAsPossible(string outcome)
	{
		// Arrange.
		DeploymentStatus status = Status(outcome, "requirements-not-met");
		status.PreviousVersion = "99999.99999.99998";
		status.Version = "99999.99999.99999";
		status.ReleaseUrl = "https://github.com/" + new string('a', 39) + "/" + new string('b', 100) + "/releases/tag/v" + status.Version;

		// Act.
		string message = ReportDeploymentJob.BuildMessage(status);

		// Assert.
		Assert.Contains("](https://github.com/", message);
		Assert.IsLessThan(2500, message.Length);
	}

	[TestMethod]
	[DataRow("not-ready", "de nieuwe versie startte niet")]
	[DataRow("attestation-failed", "de herkomst van het pakket kon niet worden gecontroleerd")]
	[DataRow("requirements-not-met", "de server voldoet niet aan de eisen van de nieuwe versie")]
	[DataRow("download-failed", "het pakket kon niet worden gedownload")]
	[DataRow("package-invalid", "het pakket is onvolledig of ongeldig")]
	[DataRow("install-failed", "de installatie is mislukt")]
	[DataRow("something-new", "onbekende reden")]
	[DataRow(null, "onbekende reden")]
	public void DutchReason_ReturnsTheDutchText(string? code, string expected)
	{
		// Act & Assert.
		Assert.AreEqual(expected, ReportDeploymentJob.DutchReason(code));
	}

	[TestMethod]
	[DataRow("3.8.32", "3.8.32")]
	[DataRow("3.8.32+Sha.ed3470a", "3.8.32")]
	[DataRow("3.8.32-beta.1+abc", "3.8.32")]
	public void ToMajorMinorPatch_RemovesTheSuffix(string version, string expected)
	{
		// Act & Assert.
		Assert.AreEqual(expected, ReportDeploymentJob.ToMajorMinorPatch(version));
	}

	private static void SetVersions(DeploymentStatus status, string previousVersion, string version)
	{
		status.PreviousVersion = previousVersion;
		status.Version = version;
		status.ReleaseUrl = Repository + "/releases/tag/v" + version;
	}

	/// <summary>
	/// Reads the link the way Discord does (up to the first closing parenthesis, without spaces) and decodes its values.
	/// </summary>
	private static (string Title, string Body) ReadIssueLink(string message)
	{
		Match link = IssueLinkPattern().Match(message);
		Assert.IsTrue(link.Success, "No issue link at the end of: " + message);
		return (Uri.UnescapeDataString(link.Groups["title"].Value), Uri.UnescapeDataString(link.Groups["body"].Value));
	}

	[GeneratedRegex(@"\n\[Maak een issue aan\]\(https://github\.com/example/example/issues/new\?title=(?<title>[^&()\s]+)&body=(?<body>[^&()\s]+)\)\z")]
	private static partial Regex IssueLinkPattern();

	private void ArrangeOutdatedScripts()
	{
		DeploymentStatus status = Status(DeploymentStatus.Updated);
		_readerMock!.Read().Returns(status);
		_scriptsCheckMock!.AreOutdated(status).Returns(true);
	}

	private int CountWarnings()
	{
		return _channelMock!.ReceivedCalls().Count(call => call.GetArguments()[0] is IDiscordEmbed embed && embed.Description == MessageStyle.AddSymbol(MessageSeverity.Warning, ScriptsWarning));
	}

	private static IOptions<BotOptions> Options()
	{
		IOptions<BotOptions> options = Substitute.For<IOptions<BotOptions>>();
		options.Value.Returns(new BotOptions() { ChannelIds = new() { BotNotifications = BotNotificationsChannelId } });
		return options;
	}

	/// <summary>
	/// An error would also be posted in Bot Notifications as an alert, next to the message about the deployment.
	/// </summary>
	private void VerifyNoError()
	{
		_loggerMock!.DidNotReceive().Log(LogLevel.Error, Arg.Any<EventId>(), Arg.Any<object>(), Arg.Any<Exception?>(), Arg.Any<Func<object, Exception?, string>>());
	}

	private void VerifyLogged(LogLevel level, string text)
	{
		_loggerMock!.Received(1).Log(level, Arg.Any<EventId>(), Arg.Is<object>(o => o.ToString()!.Contains(text)), Arg.Any<Exception?>(), Arg.Any<Func<object, Exception?, string>>());
	}
}
