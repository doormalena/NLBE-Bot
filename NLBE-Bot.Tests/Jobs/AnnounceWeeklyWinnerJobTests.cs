namespace NLBE_Bot.Tests.Jobs;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NLBE_Bot.Configuration;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Jobs;
using NLBE_Bot.Models;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using System;

[TestClass]
public class AnnounceWeeklyWinnerJobTests
{
	private IOptions<BotOptions>? _optionsMock;
	private IWeeklyEventService? _weeklyEventServiceMock;
	private IBotState? _botStateMock;
	private ILogger<AnnounceWeeklyWinnerJob>? _loggerMock;
	private IDiscordGuild? _guildMock;
	private AnnounceWeeklyWinnerJob? _job;

	// A weekly reset of Wargaming: Monday 12:00 UTC.
	private static readonly DateTime Reset = new(2025, 6, 23, 12, 0, 0, DateTimeKind.Utc);

	[TestInitialize]
	public void Setup()
	{
		_optionsMock = Substitute.For<IOptions<BotOptions>>();
		_optionsMock.Value.Returns(new BotOptions()
		{
			ChannelIds = new()
			{
				BotTest = 1234
			},
			Features = new()
			{
				WeeklyEvent = true
			},
			ServerId = 1000000
		});
		_weeklyEventServiceMock = Substitute.For<IWeeklyEventService>();
		_botStateMock = Substitute.For<IBotState>();
		_loggerMock = Substitute.For<ILogger<AnnounceWeeklyWinnerJob>>();
		_guildMock = Substitute.For<IDiscordGuild>();

		_job = new(_weeklyEventServiceMock, _optionsMock, _botStateMock, _loggerMock);
	}

	[TestMethod]
	public async Task Execute_AnnouncesWeeklyWinner_WhenTheWeeklyResetPassedAndNotAnnouncedSince()
	{
		// Arrange.
		_botStateMock!.LastWeeklyWinnerAnnouncement.Returns(Reset.AddDays(-7)); // Announced at the previous reset.
		_weeklyEventServiceMock!.ReadWeeklyEvent(_guildMock!).Returns(Task.CompletedTask);

		// Act.
		await _job!.Execute(_guildMock!, Reset);

		// Assert.
		await _weeklyEventServiceMock!.Received(1).ReadWeeklyEvent(_guildMock!);
		_botStateMock.Received().LastWeeklyWinnerAnnouncement = Reset;
	}

	[TestMethod]
	public async Task Execute_SendsMessage_WhenChannelIsValid()
	{
		// Arrange.
		IDiscordChannel channelMock = Substitute.For<IDiscordChannel>();
		_guildMock!.GetChannel(_optionsMock!.Value.ChannelIds.BotTest).Returns(channelMock);

		// Setup WeeklyEventService to return a valid WeeklyEvent with a Most_damage item and player.
		WeeklyEventItem mostDmgItem = new(WeeklyEventType.Most_damage)
		{
			Player = "TestPlayer"
		};
		WeeklyEvent weeklyEvent = new("TestTank", [mostDmgItem])
		{
			StartDate = Reset.AddDays(-7) // The event started at the previous reset.
		};
		_weeklyEventServiceMock!.WeeklyEvent.Returns(weeklyEvent);
		_weeklyEventServiceMock.WeHaveAWinner(_guildMock!, mostDmgItem, "TestTank").Returns(Task.CompletedTask); // Make WeHaveAWinner a no-op.
		_botStateMock!.LastWeeklyWinnerAnnouncement.Returns((DateTime?) null); // Set up state to trigger announcement.

		// Act.
		await _job!.Execute(_guildMock, Reset.AddMinutes(1));

		// Assert.
		await channelMock.Received().SendMessageAsync(Arg.Any<string>());
		await _weeklyEventServiceMock.Received(1).WeHaveAWinner(Arg.Any<IDiscordGuild>(), mostDmgItem, "TestTank");
	}

	[TestMethod]
	public async Task Execute_DoesNotAnnounce_WhenAlreadyAnnouncedSinceTheReset()
	{
		// Arrange.
		_botStateMock!.LastWeeklyWinnerAnnouncement.Returns(Reset.AddMinutes(1));

		// Act.
		await _job!.Execute(_guildMock!, Reset.AddDays(1)); // Tuesday.

		// Assert.
		await _weeklyEventServiceMock!.DidNotReceive().ReadWeeklyEvent(_guildMock!);
		_botStateMock.DidNotReceive().LastWeeklyWinnerAnnouncement = Arg.Any<DateTime>();
	}

	[TestMethod]
	public async Task Execute_DoesNotAnnounce_WhenTheWeeklyResetHasNotPassed()
	{
		// Arrange.
		_botStateMock!.LastWeeklyWinnerAnnouncement.Returns(Reset.AddDays(-7)); // Announced at the previous reset.

		// Act.
		await _job!.Execute(_guildMock!, Reset.AddMinutes(-1)); // Monday 11:59 UTC.

		// Assert.
		await _weeklyEventServiceMock!.DidNotReceive().ReadWeeklyEvent(_guildMock!);
		_botStateMock.DidNotReceive().LastWeeklyWinnerAnnouncement = Arg.Any<DateTime>();
	}

	[TestMethod]
	public async Task Execute_Announces_WhenTheBotWasNotRunningAtTheReset()
	{
		// Arrange.
		DateTime wednesday = Reset.AddDays(2);
		_botStateMock!.LastWeeklyWinnerAnnouncement.Returns(Reset.AddDays(-7)); // Announced at the previous reset.

		// Act.
		await _job!.Execute(_guildMock!, wednesday);

		// Assert.
		await _weeklyEventServiceMock!.Received(1).ReadWeeklyEvent(_guildMock!);
		_botStateMock.Received().LastWeeklyWinnerAnnouncement = wednesday;
	}

	[TestMethod]
	public async Task Execute_Announces_WhenLastAnnouncementIsNull()
	{
		// Arrange.
		DateTime monday15 = Reset.AddHours(3);
		_botStateMock!.LastWeeklyWinnerAnnouncement.Returns((DateTime?) null);

		// Act.
		await _job!.Execute(_guildMock!, monday15);

		// Assert.
		await _weeklyEventServiceMock!.Received(1).ReadWeeklyEvent(_guildMock!);
		_botStateMock.Received().LastWeeklyWinnerAnnouncement = monday15;
	}

	[TestMethod]
	public async Task Execute_HandlesException()
	{
		// Arrange.
		Exception ex = new("Test exception");
		DateTime monday15 = Reset.AddHours(3);
		DateTime monday15Minus1Day = monday15.AddDays(-1);
		_botStateMock!.LastWeeklyWinnerAnnouncement.Returns(monday15Minus1Day);
		_weeklyEventServiceMock!.ReadWeeklyEvent(_guildMock!).Throws(ex);

		// Act.
		await _job!.Execute(_guildMock!, monday15);

		// Assert.
		_loggerMock!.Received().Log(
			LogLevel.Error,
			Arg.Any<EventId>(),
			Arg.Is<object>(v => v!.ToString()!.Contains("An error occurred while announcing the weekly winner; it will be retried.")),
			ex,
			Arg.Any<Func<object, Exception?, string>>());
		Assert.AreEqual(_botStateMock!.LastWeeklyWinnerAnnouncement, monday15Minus1Day);
	}

	[TestMethod]
	public async Task Execute_DoesNothing_WhenChannelIsNull()
	{
		// Arrange.
		DateTime monday15 = Reset.AddHours(3);
		_botStateMock!.LastWeeklyWinnerAnnouncement.Returns((DateTime?) null);
		_guildMock!.GetChannel(_optionsMock!.Value.ChannelIds.BotTest).Returns((IDiscordChannel?) null);

		// Act.
		await _job!.Execute(_guildMock, monday15);

		// Assert.
		await _weeklyEventServiceMock!.DidNotReceive().ReadWeeklyEvent(_guildMock!);
		_loggerMock!.Received().Log(
			LogLevel.Warning,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains("Bot Test channel is missing; the action is skipped. Check its configured ID.")),
			null,
			Arg.Any<Func<object, Exception?, string>>()
		);
		_loggerMock!.Received(1).Log(
			LogLevel.Warning,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains("Weekly winner not announced: the Bot Test channel 1234 is missing. It is not retried this week.")),
			null,
			Arg.Any<Func<object, Exception?, string>>()
		);
	}

	[TestMethod]
	public async Task Execute_LogsWarningWithoutAnnouncing_WhenThereIsNoWeeklyEvent()
	{
		// Arrange.
		IDiscordChannel channelMock = Substitute.For<IDiscordChannel>();
		_guildMock!.GetChannel(_optionsMock!.Value.ChannelIds.BotTest).Returns(channelMock);
		_weeklyEventServiceMock!.WeeklyEvent.Returns((WeeklyEvent?) null);
		DateTime monday15 = Reset.AddHours(3);
		_botStateMock!.LastWeeklyWinnerAnnouncement.Returns((DateTime?) null);

		// Act.
		await _job!.Execute(_guildMock, monday15);

		// Assert.
		await channelMock.DidNotReceive().SendMessageAsync(Arg.Any<string>());
		await _weeklyEventServiceMock.DidNotReceiveWithAnyArgs().WeHaveAWinner(default!, default!, default!);
		_loggerMock!.Received(1).Log(
			LogLevel.Warning,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains("there is no weekly event in the weekly event channel. It is not retried this week.")),
			null,
			Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	[DataRow(-14, DisplayName = "Started two weeks ago")]
	[DataRow(-450, DisplayName = "Started more than a year ago")]
	[DataRow(0, DisplayName = "Started at this reset")]
	[DataRow(-6, DisplayName = "Started at another time than a reset")]
	public async Task Execute_DoesNotAnnounce_WhenTheWeeklyEventDidNotStartLastWeek(int startedDaysAgo)
	{
		// Arrange.
		IDiscordChannel channelMock = Substitute.For<IDiscordChannel>();
		_guildMock!.GetChannel(_optionsMock!.Value.ChannelIds.BotTest).Returns(channelMock);
		DateTime monday15 = Reset.AddHours(3);
		WeeklyEventItem mostDmgItem = new(WeeklyEventType.Most_damage)
		{
			Player = "TestPlayer"
		};
		_weeklyEventServiceMock!.WeeklyEvent.Returns(new WeeklyEvent("TestTank", [mostDmgItem])
		{
			StartDate = Reset.AddDays(startedDaysAgo)
		});
		_botStateMock!.LastWeeklyWinnerAnnouncement.Returns((DateTime?) null);

		// Act.
		await _job!.Execute(_guildMock, monday15);

		// Assert.
		await channelMock.DidNotReceive().SendMessageAsync(Arg.Any<string>());
		await _weeklyEventServiceMock.DidNotReceiveWithAnyArgs().WeHaveAWinner(default!, default!, default!);
		_botStateMock.Received().LastWeeklyWinnerAnnouncement = monday15; // Not retried this week.
		_loggerMock!.Received(1).Log(
			LogLevel.Information,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains("Weekly winner not announced: the last weekly event (TestTank) started on") &&
								o.ToString()!.Contains("not in the week before the last weekly reset, so no weekly event has ended.")),
			null,
			Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task Execute_DoesNothing_WhenWeeklyEventDisabled()
	{
		// Arrange.
		_optionsMock!.Value.Features.WeeklyEvent = false;
		DateTime monday14 = Reset.AddHours(2);
		_botStateMock!.LastWeeklyWinnerAnnouncement.Returns((DateTime?) null);

		// Act.
		await _job!.Execute(_guildMock!, monday14);

		// Assert.
		await _weeklyEventServiceMock!.DidNotReceive().ReadWeeklyEvent(Arg.Any<IDiscordGuild>());
		_botStateMock.DidNotReceive().LastWeeklyWinnerAnnouncement = Arg.Any<DateTime?>();
	}

	[TestMethod]
	public void Constructor_ThrowsArgumentNullException_WhenAnyDependencyIsNull()
	{
		// Act & Assert.
		Assert.ThrowsExactly<ArgumentNullException>(() =>
			  new AnnounceWeeklyWinnerJob(null!, _optionsMock!, _botStateMock!, _loggerMock!));
		Assert.ThrowsExactly<ArgumentNullException>(() =>
			new AnnounceWeeklyWinnerJob(_weeklyEventServiceMock!, null!, _botStateMock!, _loggerMock!));
		Assert.ThrowsExactly<ArgumentNullException>(() =>
			new AnnounceWeeklyWinnerJob(_weeklyEventServiceMock!, _optionsMock!, null!, _loggerMock!));
		Assert.ThrowsExactly<ArgumentNullException>(() =>
			new AnnounceWeeklyWinnerJob(_weeklyEventServiceMock!, _optionsMock!, _botStateMock!, null!));
	}
}
