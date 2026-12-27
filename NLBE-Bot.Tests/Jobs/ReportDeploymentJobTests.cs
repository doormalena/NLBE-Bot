namespace NLBE_Bot.Tests.Jobs;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NLBE_Bot.Configuration;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Jobs;
using NLBE_Bot.Models;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

[TestClass]
public class ReportDeploymentJobTests
{
	private const ulong BotTestChannelId = 1234;

	private static readonly DateTime Now = new(2026, 12, 15, 19, 30, 0, DateTimeKind.Utc);

	private IDeploymentStatusReader? _readerMock;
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
				BotTest = BotTestChannelId
			}
		});
		_readerMock = Substitute.For<IDeploymentStatusReader>();
		_botStateMock = Substitute.For<IBotState>();
		_loggerMock = Substitute.For<ILogger<ReportDeploymentJob>>();
		_guildMock = Substitute.For<IDiscordGuild>();
		_channelMock = Substitute.For<IDiscordChannel>();
		_guildMock.GetChannel(BotTestChannelId).Returns(_channelMock);

		_job = new(_readerMock, options, _botStateMock, _loggerMock)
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
		Assert.ThrowsExactly<ArgumentNullException>(() => new ReportDeploymentJob(null!, options, _botStateMock!, _loggerMock!));
		Assert.ThrowsExactly<ArgumentNullException>(() => new ReportDeploymentJob(_readerMock!, null!, _botStateMock!, _loggerMock!));
		Assert.ThrowsExactly<ArgumentNullException>(() => new ReportDeploymentJob(_readerMock!, options, null!, _loggerMock!));
		Assert.ThrowsExactly<ArgumentNullException>(() => new ReportDeploymentJob(_readerMock!, options, _botStateMock!, null!));
	}

	[TestMethod]
	public void RunningVersion_DefaultsToTheVersionOfTheBot()
	{
		// Arrange.
		IOptions<BotOptions> options = Substitute.For<IOptions<BotOptions>>();
		options.Value.Returns(new BotOptions());

		// Act.
		ReportDeploymentJob job = new(_readerMock!, options, _botStateMock!, _loggerMock!);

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
		await _channelMock!.Received(1).SendMessageAsync(EmbedArg.Is(MessageSeverity.Information, "\u2705 Bijgewerkt van v3.8.31 naar v3.8.32.\n<https://github.com/example/example/releases/tag/v3.8.32>"));
		_botStateMock!.Received().LastReportedDeploymentId = "id-1";
		VerifyLogged(LogLevel.Information, "Deployment reported: updated from 3.8.31 to 3.8.32");
		_loggerMock!.DidNotReceive().Log(LogLevel.Warning, Arg.Any<EventId>(), Arg.Any<object>(), Arg.Any<Exception?>(), Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task Execute_PostsTheRollbackAndLogsAnError_WhenRolledBack()
	{
		// Arrange.
		_readerMock!.Read().Returns(Status(DeploymentStatus.RolledBack, "not-ready"));
		_job = new(_readerMock, Options(), _botStateMock!, _loggerMock!)
		{
			RunningVersion = "3.8.31"
		};

		// Act.
		await _job.Execute(_guildMock!, Now);

		// Assert.
		await _channelMock!.Received(1).SendMessageAsync(EmbedArg.Is(MessageSeverity.Error, "De update naar v3.8.32 is mislukt (de nieuwe versie startte niet). Teruggezet naar v3.8.31."));
		_botStateMock!.Received().LastReportedDeploymentId = "id-1";
		VerifyLogged(LogLevel.Error, "the update to 3.8.32 failed (not-ready); rolled back to 3.8.31");
	}

	[TestMethod]
	public async Task Execute_PostsTheRefusalAndLogsAnError_WhenRefused()
	{
		// Arrange.
		_readerMock!.Read().Returns(Status(DeploymentStatus.Refused, "attestation-failed"));
		_job = new(_readerMock, Options(), _botStateMock!, _loggerMock!)
		{
			RunningVersion = "3.8.31"
		};

		// Act.
		await _job.Execute(_guildMock!, Now);

		// Assert.
		await _channelMock!.Received(1).SendMessageAsync(EmbedArg.Is(MessageSeverity.Error, "Update naar v3.8.32 niet ge\u00EFnstalleerd: de herkomst van het pakket kon niet worden gecontroleerd. v3.8.31 blijft draaien."));
		VerifyLogged(LogLevel.Error, "was not installed (attestation-failed); 3.8.31 keeps running");
	}

	[TestMethod]
	public async Task Execute_WarnsAndStillReports_WhenTheRunningVersionIsNotTheExpectedOne()
	{
		// Arrange.
		_readerMock!.Read().Returns(Status(DeploymentStatus.Updated));
		_job = new(_readerMock, Options(), _botStateMock!, _loggerMock!)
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
		_guildMock!.GetChannel(BotTestChannelId).Returns((IDiscordChannel?) null);

		// Act.
		await _job!.Execute(_guildMock!, Now);
		await _job.Execute(_guildMock!, Now);

		// Assert.
		_botStateMock!.DidNotReceiveWithAnyArgs().LastReportedDeploymentId = default;
		_loggerMock!.Received(1).Log(LogLevel.Warning, Arg.Any<EventId>(), Arg.Is<object>(o => o.ToString()!.Contains("not reported yet")), Arg.Any<Exception?>(), Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	[DataRow(null)]
	[DataRow("http://github.com/example")]
	[DataRow("not a url")]
	public void BuildMessage_LeavesTheLinkOut_WhenTheReleaseUrlIsNotHttps(string? url)
	{
		// Arrange.
		DeploymentStatus status = Status(DeploymentStatus.Updated);
		status.ReleaseUrl = url;

		// Act.
		string message = ReportDeploymentJob.BuildMessage(status);

		// Assert.
		Assert.AreEqual("\u2705 Bijgewerkt van v3.8.31 naar v3.8.32.", message);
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

	private static IOptions<BotOptions> Options()
	{
		IOptions<BotOptions> options = Substitute.For<IOptions<BotOptions>>();
		options.Value.Returns(new BotOptions() { ChannelIds = new() { BotTest = BotTestChannelId } });
		return options;
	}

	private void VerifyLogged(LogLevel level, string text)
	{
		_loggerMock!.Received(1).Log(level, Arg.Any<EventId>(), Arg.Is<object>(o => o.ToString()!.Contains(text)), Arg.Any<Exception?>(), Arg.Any<Func<object, Exception?, string>>());
	}
}
