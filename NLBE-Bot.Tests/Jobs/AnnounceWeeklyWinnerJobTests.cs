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
				BotNotifications = 1234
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
	public async Task Execute_AsksTheWinnerToChoose_WhenTheWeeklyEventEndedAtTheReset()
	{
		// Arrange.
		IDiscordChannel channelMock = Substitute.For<IDiscordChannel>();
		_guildMock!.GetChannel(_optionsMock!.Value.ChannelIds.BotNotifications).Returns(channelMock);
		WeeklyEventItem mostDmgItem = new(WeeklyEventType.Most_damage)
		{
			Player = "TestPlayer"
		};
		_weeklyEventServiceMock!.WeeklyEvent.Returns(EndedEvent(mostDmgItem));
		_weeklyEventServiceMock.WeHaveAWinner(_guildMock!, mostDmgItem, "TestTank").Returns(true);
		_botStateMock!.LastWeeklyWinnerAnnouncement.Returns((DateTime?) null); // Set up state to trigger announcement.

		// Act.
		await _job!.Execute(_guildMock, Reset.AddMinutes(1));

		// Assert.
		Assert.IsFalse(channelMock.ReceivedCalls().Any(), "The service reports the outcome in one message; the job posts nothing itself.");
		await _weeklyEventServiceMock.Received(1).WeHaveAWinner(_guildMock, mostDmgItem, "TestTank");
		await _weeklyEventServiceMock.DidNotReceiveWithAnyArgs().StartRandomWeeklyEvent(default!, default);
	}

	[TestMethod]
	public async Task Execute_StartsAnEventWithARandomTank_WhenTheWinnerCannotBeAsked()
	{
		// Arrange.
		_guildMock!.GetChannel(_optionsMock!.Value.ChannelIds.BotNotifications).Returns(Substitute.For<IDiscordChannel>());
		WeeklyEventItem mostDmgItem = new(WeeklyEventType.Most_damage)
		{
			Player = "TestPlayer"
		};
		_weeklyEventServiceMock!.WeeklyEvent.Returns(EndedEvent(mostDmgItem));
		_weeklyEventServiceMock.WeHaveAWinner(_guildMock!, mostDmgItem, "TestTank").Returns(false);
		_botStateMock!.LastWeeklyWinnerAnnouncement.Returns((DateTime?) null);

		// Act.
		await _job!.Execute(_guildMock, Reset.AddMinutes(1));

		// Assert.
		await _weeklyEventServiceMock.Received(1).StartRandomWeeklyEvent(_guildMock, RandomTankReason.WinnerNotReachable, "TestTank");
	}

	[TestMethod]
	public async Task Execute_StartsAnEventWithARandomTank_WhenNobodyTookPart()
	{
		// Arrange.
		_guildMock!.GetChannel(_optionsMock!.Value.ChannelIds.BotNotifications).Returns(Substitute.For<IDiscordChannel>());
		_weeklyEventServiceMock!.WeeklyEvent.Returns(EndedEvent(new WeeklyEventItem(WeeklyEventType.Most_damage)));
		_botStateMock!.LastWeeklyWinnerAnnouncement.Returns((DateTime?) null);

		// Act.
		await _job!.Execute(_guildMock, Reset.AddMinutes(1));

		// Assert.
		await _weeklyEventServiceMock.DidNotReceiveWithAnyArgs().WeHaveAWinner(default!, default!, default!);
		await _weeklyEventServiceMock.Received(1).StartRandomWeeklyEvent(_guildMock, RandomTankReason.NoParticipants, "TestTank");
		VerifyLogged(LogLevel.Information, "Weekly event with the TestTank finished without participants; the next tank is picked at random.");
	}

	[TestMethod]
	public async Task Execute_StartsAnEventWithARandomTank_WhenTheWinnerDidNotChooseInTime()
	{
		// Arrange.
		DateTime asked = new(2025, 6, 23, 14, 0, 0, DateTimeKind.Local);
		DateTime tuesday = new(2025, 6, 24, 8, 0, 0, DateTimeKind.Local);
		_botStateMock!.LastWeeklyWinnerAnnouncement.Returns(Reset);
		_botStateMock.WeeklyEventWinner.Returns(new WeeklyEventWinner { UserId = 10, LastEventDate = asked });

		// Act.
		await _job!.Execute(_guildMock!, tuesday);

		// Assert.
		await _weeklyEventServiceMock!.Received(1).StartRandomWeeklyEvent(_guildMock!, RandomTankReason.WinnerDidNotChoose);
		await _weeklyEventServiceMock!.DidNotReceive().ReadWeeklyEvent(Arg.Any<IDiscordGuild>());
		VerifyLogged(LogLevel.Information, "The weekly event winner did not choose a tank before");
	}

	[TestMethod]
	public async Task Execute_WaitsForTheWinner_WhenTheChoiceTimeIsNotOver()
	{
		// Arrange.
		DateTime asked = new(2025, 6, 23, 14, 0, 0, DateTimeKind.Local);
		DateTime tuesday = new(2025, 6, 24, 7, 59, 0, DateTimeKind.Local);
		_botStateMock!.LastWeeklyWinnerAnnouncement.Returns(Reset);
		_botStateMock.WeeklyEventWinner.Returns(new WeeklyEventWinner { UserId = 10, LastEventDate = asked });

		// Act.
		await _job!.Execute(_guildMock!, tuesday);

		// Assert.
		await _weeklyEventServiceMock!.DidNotReceiveWithAnyArgs().StartRandomWeeklyEvent(default!, default);
	}

	[TestMethod]
	public async Task Execute_LogsError_WhenTheRandomTankCannotBePicked()
	{
		// Arrange.
		DateTime tuesday = Reset.AddDays(1);
		InvalidOperationException ex = new("Test exception");
		_botStateMock!.LastWeeklyWinnerAnnouncement.Returns(Reset);
		_botStateMock.WeeklyEventWinner.Returns(new WeeklyEventWinner { UserId = 10, LastEventDate = Reset });
		_weeklyEventServiceMock!.StartRandomWeeklyEvent(_guildMock!, RandomTankReason.WinnerDidNotChoose).ThrowsAsync(ex);

		// Act.
		await _job!.Execute(_guildMock!, tuesday);

		// Assert.
		_loggerMock!.Received(1).Log(LogLevel.Error, Arg.Any<EventId>(), Arg.Is<object>(o => o!.ToString()!.Contains("An error occurred while starting a new weekly event with a random tank (WinnerDidNotChoose).")), ex, Arg.Any<Func<object, Exception?, string>>());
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
		_guildMock!.GetChannel(_optionsMock!.Value.ChannelIds.BotNotifications).Returns((IDiscordChannel?) null);

		// Act.
		await _job!.Execute(_guildMock, monday15);

		// Assert.
		await _weeklyEventServiceMock!.DidNotReceive().ReadWeeklyEvent(_guildMock!);
		_loggerMock!.Received().Log(
			LogLevel.Error,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains("Bot Notifications channel is missing; the action is skipped. Check its configured ID.")),
			null,
			Arg.Any<Func<object, Exception?, string>>()
		);
		_loggerMock!.Received(1).Log(
			LogLevel.Error,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains("Weekly winner not announced: the Bot Notifications channel 1234 is missing. It is not retried this week.")),
			null,
			Arg.Any<Func<object, Exception?, string>>()
		);
	}

	[TestMethod]
	public async Task Execute_StartsAnEventWithARandomTank_WhenThereIsNoWeeklyEvent()
	{
		// Arrange.
		IDiscordChannel channelMock = Substitute.For<IDiscordChannel>();
		_guildMock!.GetChannel(_optionsMock!.Value.ChannelIds.BotNotifications).Returns(channelMock);
		_weeklyEventServiceMock!.WeeklyEvent.Returns((WeeklyEvent?) null);
		_botStateMock!.LastWeeklyWinnerAnnouncement.Returns((DateTime?) null);

		// Act.
		await _job!.Execute(_guildMock, Reset.AddHours(3));

		// Assert.
		await channelMock.DidNotReceive().SendMessageAsync(Arg.Any<IDiscordEmbed>());
		await _weeklyEventServiceMock.DidNotReceiveWithAnyArgs().WeHaveAWinner(default!, default!, default!);
		await _weeklyEventServiceMock.Received(1).StartRandomWeeklyEvent(_guildMock, RandomTankReason.NoRunningEvent);
		VerifyLogged(LogLevel.Warning, "there is no weekly event in the weekly event channel; a new one is started with a random tank.");
	}

	[TestMethod]
	[DataRow(-14, DisplayName = "Started two weeks ago")]
	[DataRow(-450, DisplayName = "Started more than a year ago")]
	[DataRow(-6, DisplayName = "Started at another time than a reset")]
	public async Task Execute_StartsAnEventWithARandomTank_WhenTheLastWeeklyEventEndedEarlier(int startedDaysAgo)
	{
		// Arrange.
		IDiscordChannel channelMock = Substitute.For<IDiscordChannel>();
		_guildMock!.GetChannel(_optionsMock!.Value.ChannelIds.BotNotifications).Returns(channelMock);
		DateTime monday15 = Reset.AddHours(3);
		_weeklyEventServiceMock!.WeeklyEvent.Returns(StartedEvent(startedDaysAgo));
		_botStateMock!.LastWeeklyWinnerAnnouncement.Returns((DateTime?) null);

		// Act.
		await _job!.Execute(_guildMock, monday15);

		// Assert.
		await channelMock.DidNotReceive().SendMessageAsync(Arg.Any<IDiscordEmbed>());
		await _weeklyEventServiceMock.DidNotReceiveWithAnyArgs().WeHaveAWinner(default!, default!, default!);
		await _weeklyEventServiceMock.Received(1).StartRandomWeeklyEvent(_guildMock, RandomTankReason.NoRunningEvent);
		_botStateMock.Received().LastWeeklyWinnerAnnouncement = monday15; // Not retried this week.
		VerifyLogged(LogLevel.Information, "not in the week before the last weekly reset; a new one is started with a random tank.");
	}

	[TestMethod]
	public async Task Execute_WaitsForTheTankChoice_WhenTheLastWeeklyEventEndedEarlierAndSomeoneIsChoosing()
	{
		// Arrange.
		_guildMock!.GetChannel(_optionsMock!.Value.ChannelIds.BotNotifications).Returns(Substitute.For<IDiscordChannel>());
		_weeklyEventServiceMock!.WeeklyEvent.Returns(StartedEvent(-14));
		_botStateMock!.LastWeeklyWinnerAnnouncement.Returns(Reset.AddDays(-7));
		_botStateMock.WeeklyEventWinner.Returns(new WeeklyEventWinner { UserId = 10, LastEventDate = Reset.AddHours(-1) });

		// Act.
		await _job!.Execute(_guildMock, Reset.AddMinutes(1));

		// Assert.
		await _weeklyEventServiceMock.DidNotReceiveWithAnyArgs().StartRandomWeeklyEvent(default!, default);
		VerifyLogged(LogLevel.Information, "and the next tank is still being chosen.");
	}

	[TestMethod]
	public async Task Execute_DoesNotAnnounce_WhenTheWeeklyEventStartedAtTheReset()
	{
		// Arrange.
		IDiscordChannel channelMock = Substitute.For<IDiscordChannel>();
		_guildMock!.GetChannel(_optionsMock!.Value.ChannelIds.BotNotifications).Returns(channelMock);
		_weeklyEventServiceMock!.WeeklyEvent.Returns(StartedEvent(0));
		_botStateMock!.LastWeeklyWinnerAnnouncement.Returns((DateTime?) null);

		// Act.
		await _job!.Execute(_guildMock, Reset.AddHours(3));

		// Assert.
		await channelMock.DidNotReceive().SendMessageAsync(Arg.Any<IDiscordEmbed>());
		await _weeklyEventServiceMock.DidNotReceiveWithAnyArgs().WeHaveAWinner(default!, default!, default!);
		await _weeklyEventServiceMock.DidNotReceiveWithAnyArgs().StartRandomWeeklyEvent(default!, default);
		VerifyLogged(LogLevel.Information, "Weekly winner not announced: the weekly event (TestTank) started at the last weekly reset and is still running.");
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

	private static WeeklyEvent EndedEvent(WeeklyEventItem mostDmgItem)
	{
		return new WeeklyEvent("TestTank", [mostDmgItem])
		{
			StartDate = Reset.AddDays(-7) // The event started at the previous reset.
		};
	}

	private static WeeklyEvent StartedEvent(int startedDaysAgo)
	{
		return new WeeklyEvent("TestTank", [new WeeklyEventItem(1500, "TestPlayer", "https://replay", WeeklyEventType.Most_damage)])
		{
			StartDate = Reset.AddDays(startedDaysAgo)
		};
	}

	private void VerifyLogged(LogLevel level, string text)
	{
		_loggerMock!.Received(1).Log(level, Arg.Any<EventId>(), Arg.Is<object>(o => o!.ToString()!.Contains(text)), null, Arg.Any<Func<object, Exception?, string>>());
	}
}
