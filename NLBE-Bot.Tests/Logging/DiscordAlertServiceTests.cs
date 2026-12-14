namespace NLBE_Bot.Tests.Logging;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NLBE_Bot.Configuration;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Logging;
using NSubstitute;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

[TestClass]
public class DiscordAlertServiceTests
{
	private const ulong ServerId = 1000000;
	private const ulong BotTestChannelId = 1234;
	private static readonly DateTimeOffset Now = new(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);

	private IDiscordClient? _discordClientMock;
	private IDiscordGuild? _guildMock;
	private IDiscordChannel? _botTestChannelMock;
	private AlertsOptions? _alertsOptions;
	private ILogger<DiscordAlertService>? _loggerMock;
	private AlertQueue? _queue;
	private DiscordAlertService? _service;

	[TestInitialize]
	public void Setup()
	{
		_botTestChannelMock = Substitute.For<IDiscordChannel>();
		_guildMock = Substitute.For<IDiscordGuild>();
		_guildMock.GetChannel(BotTestChannelId).Returns(_botTestChannelMock);
		_discordClientMock = Substitute.For<IDiscordClient>();
		_discordClientMock.Guilds.Returns(new Dictionary<ulong, IDiscordGuild> { [ServerId] = _guildMock });

		IOptions<BotOptions> botOptions = Substitute.For<IOptions<BotOptions>>();
		botOptions.Value.Returns(new BotOptions { ServerId = ServerId, ChannelIds = new() { BotTest = BotTestChannelId } });

		_alertsOptions = new AlertsOptions { MaxAlertsPerMinute = 2 };
		IOptionsMonitor<AlertsOptions> alertsMonitor = Substitute.For<IOptionsMonitor<AlertsOptions>>();
		alertsMonitor.CurrentValue.Returns(_ => _alertsOptions);

		_loggerMock = Substitute.For<ILogger<DiscordAlertService>>();
		_queue = new AlertQueue();
		_service = new DiscordAlertService(_queue, _discordClientMock, botOptions, alertsMonitor, _loggerMock);
	}

	[TestMethod]
	public async Task ProcessAsync_PostsEmbedInBotTestChannel_WhenNoChannelIsConfigured()
	{
		// Arrange.
		Alert alert = AlertThrottleTests.CreateAlert("Replay failed.") with { Event = "MessageCreated", CorrelationId = "abcd1234", ExceptionType = "HttpRequestException", ExceptionMessage = "timeout" };

		// Act.
		await _service!.ProcessAsync(alert, Now);

		// Assert.
		await _botTestChannelMock!.Received(1).SendMessageAsync(Arg.Is<IDiscordEmbed>(e => e != null &&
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
		await _botTestChannelMock!.DidNotReceive().SendMessageAsync(Arg.Any<IDiscordEmbed>());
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
		await _botTestChannelMock!.Received(2).SendMessageAsync(Arg.Any<IDiscordEmbed>());
		await _botTestChannelMock!.Received(1).SendMessageAsync(Arg.Is<IDiscordEmbed>(e => e!.Inner.Footer != null && e.Inner.Footer.Text.Contains("1 eerdere melding(en) onderdrukt.")));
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
		await _botTestChannelMock!.Received(1).SendMessageAsync(Arg.Is<IDiscordEmbed>(e => e!.Description.StartsWith("2 melding(en)")));
	}

	[TestMethod]
	public async Task ProcessNextAsync_PostsTheNextAlert_WhenOneIsQueued()
	{
		// Arrange.
		_queue!.TryEnqueue(AlertThrottleTests.CreateAlert("Failed."));

		// Act.
		await _service!.ProcessNextAsync(TimeSpan.FromMinutes(1), CancellationToken.None);

		// Assert.
		await _botTestChannelMock!.Received(1).SendMessageAsync(Arg.Any<IDiscordEmbed>());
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
		await _botTestChannelMock!.Received(1).SendMessageAsync(Arg.Is<IDiscordEmbed>(e => e!.Description.StartsWith("1 melding(en)")));
	}

	[TestMethod]
	public async Task ProcessNextAsync_LogsErrorAndDoesNotThrow_WhenTheAlertCannotBeProcessed()
	{
		// Arrange.
		// Discord rejects an embed field value over 1024 characters.
		_queue!.TryEnqueue(AlertThrottleTests.CreateAlert("Failed.") with { CorrelationId = new string('x', 2000) });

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
		await _botTestChannelMock!.DidNotReceive().SendMessageAsync(Arg.Any<IDiscordEmbed>());
	}

	[TestMethod]
	public async Task ProcessAsync_LogsWarningAndDoesNotThrow_WhenPostingFails()
	{
		// Arrange.
		Exception exception = new("Discord unavailable");
		_botTestChannelMock!.SendMessageAsync(Arg.Any<IDiscordEmbed>()).Returns(Task.FromException<IDiscordMessage>(exception));

		// Act.
		await _service!.ProcessAsync(AlertThrottleTests.CreateAlert("Failed."), Now);

		// Assert.
		Assert.IsFalse(AlertQueue.IsSending);
		_loggerMock!.Received(1).Log(
			LogLevel.Warning,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains("Alert could not be posted in channel 1234.")),
			exception,
			Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task ProcessAsync_LogsWarning_WhenChannelIsMissing()
	{
		// Arrange.
		_guildMock!.GetChannel(BotTestChannelId).Returns((IDiscordChannel?) null);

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
}
