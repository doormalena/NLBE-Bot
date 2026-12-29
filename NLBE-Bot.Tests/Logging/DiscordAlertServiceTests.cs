namespace NLBE_Bot.Tests.Logging;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NLBE_Bot.Configuration;
using NLBE_Bot.Helpers;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Logging;
using NLBE_Bot.Models;
using NLBE_Bot.Services;
using NSubstitute;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;

[TestClass]
public class DiscordAlertServiceTests
{
	private const ulong ServerId = 1000000;
	private const ulong BotNotificationsChannelId = 1234;
	private static readonly DateTimeOffset Now = new(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);

	private IDiscordClient? _discordClientMock;
	private IDiscordGuild? _guildMock;
	private IDiscordChannel? _botNotificationsChannelMock;
	private AlertsOptions? _alertsOptions;
	private ILogger<DiscordAlertService>? _loggerMock;
	private DiscordConnectionState? _connectionState;
	private AlertQueue? _queue;
	private DiscordAlertService? _service;

	[TestInitialize]
	public void Setup()
	{
		_botNotificationsChannelMock = Substitute.For<IDiscordChannel>();
		_guildMock = Substitute.For<IDiscordGuild>();
		_guildMock.GetChannel(BotNotificationsChannelId).Returns(_botNotificationsChannelMock);
		_discordClientMock = Substitute.For<IDiscordClient>();
		_discordClientMock.Guilds.Returns(new Dictionary<ulong, IDiscordGuild> { [ServerId] = _guildMock });

		IOptions<BotOptions> botOptions = Substitute.For<IOptions<BotOptions>>();
		botOptions.Value.Returns(new BotOptions { ServerId = ServerId, ChannelIds = new() { BotNotifications = BotNotificationsChannelId } });

		_alertsOptions = new AlertsOptions { MaxAlertsPerMinute = 2 };
		IOptionsMonitor<AlertsOptions> alertsMonitor = Substitute.For<IOptionsMonitor<AlertsOptions>>();
		alertsMonitor.CurrentValue.Returns(_ => _alertsOptions);

		_loggerMock = Substitute.For<ILogger<DiscordAlertService>>();
		_queue = new AlertQueue();
		_connectionState = new DiscordConnectionState();
		_connectionState.SetConnected(Now.AddHours(-1));
		_service = new DiscordAlertService(_queue, _discordClientMock, _connectionState, botOptions, alertsMonitor, _loggerMock);
	}

	[TestMethod]
	public async Task ProcessAsync_PostsEmbedInBotNotificationsChannel_WhenNoChannelIsConfigured()
	{
		// Arrange.
		Alert alert = AlertThrottleTests.CreateAlert("Replay failed.") with
		{
			Event = "MessageCreated",
			CorrelationId = "abcd1234",
			ExceptionType = "HttpRequestException",
			ExceptionMessage = "timeout"
		};

		// Act.
		await _service!.ProcessAsync(alert, Now);

		// Assert.
		await _botNotificationsChannelMock!.Received(1).SendMessageAsync(Arg.Is<IDiscordEmbed>(e => e != null &&
			e.Title == "❌ Fout in HallOfFameService" &&
			e.Description.Contains("Replay failed.") &&
			e.Description.Contains("HttpRequestException: timeout") &&
			e.Fields.Any(f => f.Name == "Correlatie-ID" && f.Value == "abcd1234") &&
			e.Fields.Any(f => f.Name == "Gebeurtenis" && f.Value == "MessageCreated")));
	}

	[TestMethod]
	public async Task ProcessAsync_PostsInConfiguredChannel()
	{
		// Arrange.
		IDiscordChannel alertChannel = Substitute.For<IDiscordChannel>();
		_guildMock!.GetChannel(999UL).Returns(alertChannel);
		_alertsOptions!.ChannelId = 999;

		// Act.
		await _service!.ProcessAsync(AlertThrottleTests.CreateAlert("Failed."), Now);

		// Assert.
		await alertChannel.Received(1).SendMessageAsync(Arg.Any<IDiscordEmbed>());
		await _botNotificationsChannelMock!.DidNotReceive().SendMessageAsync(Arg.Any<IDiscordEmbed>());
	}

	[TestMethod]
	public async Task ProcessAsync_DoesNotPostDuplicate_AndReportsItInNextAlert()
	{
		// Arrange.
		Alert alert = AlertThrottleTests.CreateAlert("Failed.");

		// Act.
		await _service!.ProcessAsync(alert, Now);
		await _service.ProcessAsync(alert, Now.AddMinutes(1));
		await _service.ProcessAsync(AlertThrottleTests.CreateAlert("Other failure."), Now.AddMinutes(2));

		// Assert.
		await _botNotificationsChannelMock!.Received(2).SendMessageAsync(Arg.Any<IDiscordEmbed>());
		await _botNotificationsChannelMock!.Received(1).SendMessageAsync(Arg.Is<IDiscordEmbed>(e => e!.Inner.Footer != null && e.Inner.Footer.Text.Contains("1 eerdere melding(en) onderdrukt.")));
	}

	[TestMethod]
	public async Task PostSummaryAsync_PostsSuppressedCount_WhenAlertsWereHeldBack()
	{
		// Arrange.
		Alert alert = AlertThrottleTests.CreateAlert("Failed.");
		await _service!.ProcessAsync(alert, Now);
		await _service.ProcessAsync(alert, Now);
		await _service.ProcessAsync(alert, Now);

		// Act.
		await _service.PostSummaryAsync();
		await _service.PostSummaryAsync(); // Nothing new held back: no second summary.

		// Assert.
		await _botNotificationsChannelMock!.Received(1).SendMessageAsync(Arg.Is<IDiscordEmbed>(e => e!.Description.StartsWith("2 melding(en)")));
	}

	[TestMethod]
	public async Task ProcessNextAsync_PostsTheNextAlert_WhenOneIsQueued()
	{
		// Arrange.
		_queue!.TryEnqueue(AlertThrottleTests.CreateAlert("Failed."));

		// Act.
		await _service!.ProcessNextAsync(TimeSpan.FromMinutes(1), CancellationToken.None);

		// Assert.
		await _botNotificationsChannelMock!.Received(1).SendMessageAsync(Arg.Any<IDiscordEmbed>());
	}

	[TestMethod]
	public async Task ProcessNextAsync_PostsSummary_WhenNoAlertArrivesInTime()
	{
		// Arrange.
		Alert alert = AlertThrottleTests.CreateAlert("Failed.");
		await _service!.ProcessAsync(alert, Now);
		await _service.ProcessAsync(alert, Now);

		// Act.
		await _service.ProcessNextAsync(TimeSpan.FromMilliseconds(1), CancellationToken.None);

		// Assert.
		await _botNotificationsChannelMock!.Received(1).SendMessageAsync(Arg.Is<IDiscordEmbed>(e => e!.Description.StartsWith("1 melding(en)")));
	}

	[TestMethod]
	public async Task ProcessNextAsync_LogsErrorAndDoesNotThrow_WhenTheAlertCannotBeProcessed()
	{
		// Arrange.
		// Discord rejects an embed field value over 1024 characters.
		_queue!.TryEnqueue(AlertThrottleTests.CreateAlert("Failed.") with
		{
			CorrelationId = new string('x', 2000)
		});

		// Act.
		await _service!.ProcessNextAsync(TimeSpan.FromMinutes(1), CancellationToken.None);

		// Assert.
		_loggerMock!.Received(1).Log(
			LogLevel.Error,
			Arg.Any<EventId>(),
			Arg.Is<object>(v => v!.ToString()! == "Alert could not be processed and is dropped; alerting continues."),
			Arg.Any<ArgumentException>(),
			Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task ProcessNextAsync_Throws_WhenTheBotIsStopping()
	{
		// Arrange.
		using CancellationTokenSource stopping = new();
		await stopping.CancelAsync();

		// Act & Assert.
		await Assert.ThrowsAsync<OperationCanceledException>(() => _service!.ProcessNextAsync(TimeSpan.FromMinutes(1), stopping.Token));
	}

	[TestMethod]
	public async Task ProcessAsync_DoesNotPost_WhenAlertsAreDisabled()
	{
		// Arrange.
		_alertsOptions!.Enabled = false;

		// Act.
		await _service!.ProcessAsync(AlertThrottleTests.CreateAlert("Failed."), Now);

		// Assert.
		await _botNotificationsChannelMock!.DidNotReceive().SendMessageAsync(Arg.Any<IDiscordEmbed>());
	}

	[TestMethod]
	public async Task ProcessAsync_KeepsTheAlert_WhenPostingFailsTemporarily()
	{
		// Arrange.
		HttpRequestException exception = new("No such host is known. (discord.com:443)");
		_botNotificationsChannelMock!.SendMessageAsync(Arg.Any<IDiscordEmbed>()).Returns(Task.FromException<IDiscordMessage>(exception));

		// Act.
		await _service!.ProcessAsync(AlertThrottleTests.CreateAlert("Failed."), Now);

		// Assert.
		Assert.IsFalse(AlertQueue.IsSending);
		Assert.AreEqual(1, _service.KeptCount);
		_loggerMock!.Received(1).Log(
			LogLevel.Warning,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains("Alert could not be posted in channel 1234; it is kept and posted later.")),
			exception,
			Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task ProcessAsync_LogsWarning_WhenChannelIsMissing()
	{
		// Arrange.
		_guildMock!.GetChannel(BotNotificationsChannelId).Returns((IDiscordChannel?) null);

		// Act.
		await _service!.ProcessAsync(AlertThrottleTests.CreateAlert("Failed."), Now);

		// Assert.
		_loggerMock!.Received(1).Log(
			LogLevel.Warning,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains("Alert not posted: channel 1234 not found.")),
			null,
			Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public void IsConnected_ReturnsFalse_WhenServerIsNotAvailable()
	{
		// Arrange.
		_discordClientMock!.Guilds.Returns(new Dictionary<ulong, IDiscordGuild>());

		// Act & Assert.
		Assert.IsFalse(_service!.IsConnected());
	}

	[TestMethod]
	public void IsConnected_ReturnsTrue_WhenServerIsAvailable()
	{
		// Act & Assert.
		Assert.IsTrue(_service!.IsConnected());
	}

	[TestMethod]
	public void CreateEmbed_TruncatesLongMessages()
	{
		// Arrange.
		Alert alert = AlertThrottleTests.CreateAlert(new string('x', 5000), LogLevel.Critical);

		// Act.
		IDiscordEmbed embed = DiscordAlertService.CreateEmbed(alert, 0);

		// Assert.
		Assert.AreEqual(DiscordAlertService.MaxDescriptionLength, embed.Description.Length);
		Assert.AreEqual("🛑 Kritieke fout in HallOfFameService", embed.Title);
	}

	[TestMethod]
	public async Task ProcessAsync_DropsTheAlert_WhenTheBotHasNoAccessToTheChannel()
	{
		// Arrange.
		Exception exception = (Exception) RuntimeHelpers.GetUninitializedObject(typeof(DSharpPlus.Exceptions.UnauthorizedException));
		_botNotificationsChannelMock!.SendMessageAsync(Arg.Any<IDiscordEmbed>()).Returns(Task.FromException<IDiscordMessage>(exception));

		// Act.
		await _service!.ProcessAsync(AlertThrottleTests.CreateAlert("Failed."), Now);

		// Assert.
		Assert.AreEqual(0, _service.KeptCount);
		_loggerMock!.Received(1).Log(
			LogLevel.Warning,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains("Alert could not be posted in channel 1234 and is dropped.")),
			exception,
			Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public void IsConnected_ReturnsFalse_WhenTheConnectionIsLostAlthoughTheServerIsStillCached()
	{
		// Arrange.
		_connectionState!.SetDisconnected(Now);

		// Act & Assert.
		Assert.IsFalse(_service!.IsConnected());
	}

	[TestMethod]
	public async Task ProcessNextAsync_KeepsTheAlert_WhenTheConnectionIsLost()
	{
		// Arrange.
		_connectionState!.SetDisconnected(Now);
		_queue!.TryEnqueue(AlertThrottleTests.CreateAlert("Failed."));

		// Act.
		await _service!.ProcessNextAsync(TimeSpan.FromMinutes(1), CancellationToken.None);

		// Assert.
		Assert.AreEqual(1, _service.KeptCount);
		await _botNotificationsChannelMock!.DidNotReceive().SendMessageAsync(Arg.Any<IDiscordEmbed>());
	}

	[TestMethod]
	public async Task ProcessNextAsync_PostsTheKeptAlerts_WhenTheConnectionIsBackAndNoAlertArrives()
	{
		// Arrange.
		_connectionState!.SetDisconnected(Now);
		_service!.Keep(AlertThrottleTests.CreateAlert("Failed."));
		_connectionState.SetConnected(Now.AddSeconds(30));

		// Act.
		await _service.ProcessNextAsync(TimeSpan.FromMilliseconds(1), CancellationToken.None);

		// Assert.
		Assert.AreEqual(0, _service.KeptCount);
		await _botNotificationsChannelMock!.Received(1).SendMessageAsync(Arg.Is<IDiscordEmbed>(e => e!.Title == "❌ Verbinding met Discord hersteld"));
	}

	[TestMethod]
	public async Task PostKeptAsync_PostsOneSummary_AfterTheReconnect()
	{
		// Arrange.
		_connectionState!.SetDisconnected(Now);
		Alert alert = AlertThrottleTests.CreateAlert("Socket error.") with
		{
			Event = "Heartbeated",
			CorrelationId = "abcd1234",
			ExceptionType = "HttpRequestException"
		};
		_service!.Keep(alert);
		_service.Keep(alert with
		{
			Message = "Socket error again."
		});
		_service.Keep(AlertThrottleTests.CreateAlert("Other failure.", LogLevel.Warning));
		_connectionState.SetConnected(Now.AddSeconds(30));

		// Act.
		await _service.PostKeptAsync(Now.AddSeconds(31));

		// Assert.
		Assert.AreEqual(0, _service.KeptCount);
		await _botNotificationsChannelMock!.Received(1).SendMessageAsync(Arg.Is<IDiscordEmbed>(e => e != null &&
			e.Title == "❌ Verbinding met Discord hersteld" &&
			e.Inner.Color.Value.Value == MessageStyle.ErrorColor.Value &&
			e.Description.StartsWith("Tijdens het verbindingsverlies van 12:00:00 tot 12:00:30 (30 s): 3 melding(en).") &&
			e.Description.Contains("❌ Fout in HallOfFameService: Socket error. (HttpRequestException) (2×) — Heartbeated abcd1234") &&
			e.Description.Contains("⚠️ Waarschuwing in HallOfFameService: Other failure.") &&
			!e.Description.Contains("niet getoond")));
	}

	[TestMethod]
	public async Task PostKeptAsync_PostsTheKeptAlertsWithoutOutage_WhenPostingFailedWhileConnected()
	{
		// Arrange.
		_service!.Keep(AlertThrottleTests.CreateAlert("Failed."));

		// Act.
		await _service.PostKeptAsync(Now);

		// Assert.
		await _botNotificationsChannelMock!.Received(1).SendMessageAsync(Arg.Is<IDiscordEmbed>(e => e != null &&
			e.Title == "❌ Eerder niet geplaatste meldingen" &&
			e.Description.StartsWith("1 melding(en) konden eerder niet geplaatst worden.")));
	}

	[TestMethod]
	public async Task PostKeptAsync_ReportsTheOutage_WhenItLastedLongerThanTheThreshold()
	{
		// Arrange.
		_connectionState!.SetDisconnected(Now);
		_connectionState.SetConnected(Now.AddMinutes(2));

		// Act.
		await _service!.PostKeptAsync(Now.AddMinutes(2));

		// Assert.
		await _botNotificationsChannelMock!.Received(1).SendMessageAsync(Arg.Is<IDiscordEmbed>(e => e!.Description.StartsWith("Tijdens het verbindingsverlies van 12:00:00 tot 12:02:00 (2 min 0 s): 0 melding(en).")));
	}

	[TestMethod]
	public async Task PostKeptAsync_DoesNotReportTheOutage_WhenItWasShortAndRaisedNoAlerts()
	{
		// Arrange.
		_connectionState!.SetDisconnected(Now);
		_connectionState.SetConnected(Now.AddSeconds(30));

		// Act.
		await _service!.PostKeptAsync(Now.AddSeconds(30));
		_alertsOptions!.OutageThresholdInSeconds = 0;
		await _service.PostKeptAsync(Now.AddSeconds(31)); // The outage was handled: it is not reported later.

		// Assert.
		await _botNotificationsChannelMock!.DidNotReceive().SendMessageAsync(Arg.Any<IDiscordEmbed>());
	}

	[TestMethod]
	public async Task PostKeptAsync_DoesNotPost_WhileTheConnectionIsLost()
	{
		// Arrange.
		_connectionState!.SetDisconnected(Now);
		_service!.Keep(AlertThrottleTests.CreateAlert("Failed."));

		// Act.
		await _service.PostKeptAsync(Now.AddSeconds(10));

		// Assert.
		Assert.AreEqual(1, _service.KeptCount);
		await _botNotificationsChannelMock!.DidNotReceive().SendMessageAsync(Arg.Any<IDiscordEmbed>());
	}

	[TestMethod]
	public async Task PostKeptAsync_KeepsTheAlertsAndTriesAgainAMinuteLater_WhenPostingFailsAgain()
	{
		// Arrange.
		_service!.Keep(AlertThrottleTests.CreateAlert("Failed."));
		_botNotificationsChannelMock!.SendMessageAsync(Arg.Any<IDiscordEmbed>()).Returns(
			Task.FromException<IDiscordMessage>(new HttpRequestException("Discord is down.")),
			Task.FromResult(Substitute.For<IDiscordMessage>()));

		// Act.
		await _service.PostKeptAsync(Now);
		int keptAfterFailure = _service.KeptCount;
		await _service.PostKeptAsync(Now.AddSeconds(30)); // Too soon: not tried.
		await _service.PostKeptAsync(Now.AddMinutes(1));

		// Assert.
		Assert.AreEqual(1, keptAfterFailure);
		Assert.AreEqual(0, _service.KeptCount);
		await _botNotificationsChannelMock.Received(2).SendMessageAsync(Arg.Any<IDiscordEmbed>());
	}

	[TestMethod]
	public async Task PostKeptAsync_DropsTheKeptAlerts_WhenAlertsAreDisabled()
	{
		// Arrange.
		_service!.Keep(AlertThrottleTests.CreateAlert("Failed."));
		_alertsOptions!.Enabled = false;
		_service.Keep(AlertThrottleTests.CreateAlert("Not kept."));

		// Act.
		await _service.PostKeptAsync(Now);

		// Assert.
		Assert.AreEqual(0, _service.KeptCount);
		await _botNotificationsChannelMock!.DidNotReceive().SendMessageAsync(Arg.Any<IDiscordEmbed>());
	}

	[TestMethod]
	public void Keep_OnlyCountsAlerts_BeyondTheLimit()
	{
		// Arrange.
		_connectionState!.SetDisconnected(Now);

		// Act.
		for (int i = 0; i < DiscordAlertService.MaxKeptAlerts + 5; i++)
		{
			_service!.Keep(AlertThrottleTests.CreateAlert($"Failure {i}."));
		}

		IDiscordEmbed embed = DiscordAlertService.CreateKeptSummaryEmbed([AlertThrottleTests.CreateAlert("Failed.")], 5, null, Now);

		// Assert.
		Assert.AreEqual(DiscordAlertService.MaxKeptAlerts + 5, _service!.KeptCount);
		Assert.Contains("6 melding(en) konden eerder niet geplaatst worden.", embed.Description);
		Assert.Contains("5 melding(en) niet getoond; zie het logbestand.", embed.Description);
	}

	[TestMethod]
	public void CreateKeptSummaryEmbed_StaysWithinTheDescriptionLimit_WhenManyAlertsAreKept()
	{
		// Arrange.
		List<Alert> kept = [.. Enumerable.Range(0, DiscordAlertService.MaxKeptAlerts).Select(i => AlertThrottleTests.CreateAlert($"Failure {i} " + new string('x', 400)))];

		// Act.
		IDiscordEmbed embed = DiscordAlertService.CreateKeptSummaryEmbed(kept, 0, new ConnectionOutage(Now, Now.AddHours(2).AddMinutes(5)), Now);

		// Assert.
		Assert.IsLessThanOrEqualTo(DiscordAlertService.MaxDescriptionLength, embed.Description.Length);
		Assert.Contains("(2 u 5 min)", embed.Description);
		Assert.Contains("melding(en) niet getoond; zie het logbestand.", embed.Description);
	}
}
