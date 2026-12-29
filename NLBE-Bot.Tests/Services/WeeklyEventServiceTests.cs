namespace NLBE_Bot.Tests.Services;

using DSharpPlus.Entities;
using DSharpPlus.Exceptions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Newtonsoft.Json;
using NLBE_Bot.Configuration;
using NLBE_Bot.Helpers;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Models;
using NLBE_Bot.Services;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using WorldOfTanksBlitzApi.Interfaces;
using WorldOfTanksBlitzApi.Models;

[TestClass]
public class WeeklyEventServiceTests
{
	private const ulong BotNotificationsChannelId = 1;
	private const ulong GeneralChannelId = 2;
	private const ulong WeeklyEventChannelId = 3;
	private const ulong ReplayResultsChannelId = 4;

	private IUserService? _userServiceMock;
	private IBotState? _botStateMock;
	private ILogger<WeeklyEventService>? _loggerMock;
	private IVehiclesRepository? _vehiclesRepositoryMock;
	private ITankCardService? _tankCardServiceMock;
	private IDiscordGuild? _guildMock;
	private IDiscordChannel? _botNotificationsChannelMock;
	private IDiscordChannel? _generalChannelMock;
	private IDiscordChannel? _weeklyEventChannelMock;
	private WeeklyEventService? _service;

	[TestInitialize]
	public void Setup()
	{
		_userServiceMock = Substitute.For<IUserService>();
		_userServiceMock.GetWotbPlayerNameFromDisplayName(Arg.Any<string>())
			.Returns(ci => new WotbPlayerNameInfo(string.Empty, ci.Arg<string>()!));
		_botStateMock = Substitute.For<IBotState>();
		_loggerMock = Substitute.For<ILogger<WeeklyEventService>>();
		_vehiclesRepositoryMock = Substitute.For<IVehiclesRepository>();
		_tankCardServiceMock = Substitute.For<ITankCardService>();
		_tankCardServiceMock.GetCardAsync(Arg.Any<string>()).Returns(call => Card(call.Arg<string>()));
		_tankCardServiceMock.GetCardAsync(Arg.Any<WotbVehicle>()).Returns(call => Card(call.Arg<WotbVehicle>().Name));
		IOptions<BotOptions> options = Options.Create(new BotOptions()
		{
			ChannelIds = new()
			{
				BotNotifications = BotNotificationsChannelId,
				General = GeneralChannelId,
				ReplayResults = ReplayResultsChannelId,
				WeeklyEvent = WeeklyEventChannelId
			},
			Features = new()
			{
				WeeklyEvent = true
			}
		});

		_botNotificationsChannelMock = Substitute.For<IDiscordChannel>();
		_generalChannelMock = Substitute.For<IDiscordChannel>();
		_weeklyEventChannelMock = Substitute.For<IDiscordChannel>();
		_guildMock = Substitute.For<IDiscordGuild>();
		_guildMock.GetChannel(BotNotificationsChannelId).Returns(_botNotificationsChannelMock);
		_guildMock.GetChannel(GeneralChannelId).Returns(_generalChannelMock);
		_guildMock.GetChannel(WeeklyEventChannelId).Returns(_weeklyEventChannelMock);

		_service = new WeeklyEventService(_userServiceMock, _botStateMock, _loggerMock, options, _vehiclesRepositoryMock, _tankCardServiceMock);
	}

	[TestMethod]
	[DataRow("2025-06-23 13:00", "2025-06-24 08:00")]
	[DataRow("2025-06-23 14:00", "2025-06-24 08:00")]
	[DataRow("2025-06-23 23:00", "2025-06-24 08:00")]
	[DataRow("2025-06-24 00:30", "2025-06-25 08:00")]
	[DataRow("2025-06-24 07:30", "2025-06-25 08:00")]
	[DataRow("2025-06-24 00:00", "2025-06-24 08:00")]
	[DataRow("2025-06-24 08:00", "2025-06-25 08:00")]
	[DataRow("2025-06-23 23:59", "2025-06-24 08:00")]
	public void GetChoiceDeadline_ReturnsFirstEightOClockAtLeastEightHoursLater_WhenAsked(string asked, string expected)
	{
		// Arrange.
		DateTime askedAt = DateTime.SpecifyKind(DateTime.ParseExact(asked, "yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture), DateTimeKind.Local);

		// Act.
		DateTime deadline = WeeklyEventService.GetChoiceDeadline(askedAt);

		// Assert.
		Assert.AreEqual(DateTime.ParseExact(expected, "yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture), deadline);
	}

	[TestMethod]
	public void GetChoiceDeadline_ConvertsToLocalTime_WhenAskedAtIsUtc()
	{
		// Arrange.
		DateTime askedAt = new(2025, 6, 23, 12, 0, 0, DateTimeKind.Utc);

		// Act.
		DateTime deadline = WeeklyEventService.GetChoiceDeadline(askedAt);

		// Assert.
		Assert.AreEqual(8, deadline.Hour);
		Assert.IsTrue(deadline - askedAt.ToLocalTime() >= TimeSpan.FromHours(8));
		Assert.IsTrue(deadline - askedAt.ToLocalTime() < TimeSpan.FromHours(32));
	}

	[TestMethod]
	public void IsChoiceTimeOver_ComparesWithTheDeadline_WhenCalled()
	{
		// Arrange.
		DateTime askedAt = new(2025, 6, 23, 14, 0, 0, DateTimeKind.Local);

		// Act and assert.
		Assert.IsFalse(WeeklyEventService.IsChoiceTimeOver(askedAt, new DateTime(2025, 6, 24, 7, 59, 0, DateTimeKind.Local)));
		Assert.IsTrue(WeeklyEventService.IsChoiceTimeOver(askedAt, new DateTime(2025, 6, 24, 8, 0, 0, DateTimeKind.Local)));
	}

	[TestMethod]
	public async Task WeHaveAWinner_AsksWinnerToChooseAndAnnouncesWinner_WhenWinnerIsServerMember()
	{
		// Arrange.
		IDiscordMember winner = Member(10, "Winner");
		winner.Username.Returns("discord_user");
		winner.Mention.Returns("<@10>");
		IDiscordMember other = Member(11, "Someone else");
		_guildMock!.GetAllMembersAsync().Returns([other, winner]);
		WeeklyEventItem item = new(1500, "Winner", "https://replay", WeeklyEventType.Most_damage);

		// Act.
		bool asked = await _service!.WeHaveAWinner(_guildMock, item, "Tiger I");

		// Assert.
		Assert.IsTrue(asked);
		await winner.Received(1).SendMessageAsync(Arg.Is<string>(s => s.StartsWith("Hoi Winner! ") && !s.Contains("discord_user") && !s.Contains("<@10>") &&
																	   s.Contains("Gefeliciteerd") && s.Contains("**Tiger I**") && s.Contains("**1500**") && s.Contains("Je hebt tot ") && s.Contains(" de tijd") &&
																	   s.Contains("tier VIII-, IX- of X-tank")));
		await _generalChannelMock!.Received(1).SendMessageAsync(Arg.Is<IDiscordEmbed>(e => e.Description.Contains("**Winner**") && e.Description.Contains("**Tiger I**") && e.Description.Contains("De winnaar mag nu de tank") && e.Inner.Color.Value.Value == Constants.WEEKLY_EVENT_COLOR.Value));
		await _botNotificationsChannelMock!.DidNotReceiveWithAnyArgs().SendMessageAsync(default(string)!);
		await _botNotificationsChannelMock!.Received(1).SendMessageAsync(Arg.Is<IDiscordEmbed>(e => e.Title == "Wekelijks event afgelopen: Tiger I" &&
																						  e.Description.StartsWith("Winnaar: **Winner** (<@10>) met `1500` damage.") &&
																						  !e.Description.Contains("discord_user") &&
																						  e.Inner.Color.Value.Value == MessageStyle.InformationColor.Value));
		_botStateMock!.Received(1).WeeklyEventWinner = Arg.Is<WeeklyEventWinner>(w => w.UserId == 10 && w.PlayerName == "Winner");
		VerifyLogged(LogLevel.Information, "Weekly event winner discord_user found; private message asking for the next tank sent: True.");
	}

	[TestMethod]
	public async Task WeHaveAWinner_ReturnsFalse_WhenThereWereNoParticipants()
	{
		// Arrange.
		WeeklyEventItem item = new(WeeklyEventType.Most_damage);

		// Act.
		bool asked = await _service!.WeHaveAWinner(_guildMock!, item, "Tiger I");

		// Assert.
		Assert.IsFalse(asked);
		await _guildMock!.DidNotReceive().GetAllMembersAsync();
		await _generalChannelMock!.DidNotReceiveWithAnyArgs().SendMessageAsync(default(IDiscordEmbed)!);
	}

	[TestMethod]
	public async Task WeHaveAWinner_ReturnsFalseAndLogsWarning_WhenNoMemberMatches()
	{
		// Arrange.
		IDiscordMember other = Member(11, "Someone else");
		_guildMock!.GetAllMembersAsync().Returns([other]);
		WeeklyEventItem item = new(1500, "Winner", "https://replay", WeeklyEventType.Most_damage);

		// Act.
		bool asked = await _service!.WeHaveAWinner(_guildMock, item, "Tiger I");

		// Assert.
		Assert.IsFalse(asked);
		await _generalChannelMock!.DidNotReceiveWithAnyArgs().SendMessageAsync(default(IDiscordEmbed)!);
		await _botNotificationsChannelMock!.DidNotReceiveWithAnyArgs().SendMessageAsync(default(string)!);
		VerifyLogged(LogLevel.Warning, "No server member matches weekly event winner Winner; the next tank is picked at random.");
	}

	[TestMethod]
	public async Task WeHaveAWinner_IgnoresBots_WhenBotHasWinnerName()
	{
		// Arrange.
		IDiscordMember bot = Member(12, "Winner");
		bot.IsBot.Returns(true);
		_guildMock!.GetAllMembersAsync().Returns([bot]);
		WeeklyEventItem item = new(1500, "Winner", "https://replay", WeeklyEventType.Most_damage);

		// Act.
		await _service!.WeHaveAWinner(_guildMock, item, "Tiger I");

		// Assert.
		await bot.DidNotReceiveWithAnyArgs().SendMessageAsync(default!);
		VerifyLogged(LogLevel.Warning, "No server member matches weekly event winner Winner");
	}

	[TestMethod]
	public async Task WeHaveAWinner_AnnouncesWinnerAndReturnsFalse_WhenPrivateMessageFails()
	{
		// Arrange.
		IDiscordMember winner = Member(10, "Winner");
		winner.SendMessageAsync(Arg.Any<string>()).ThrowsAsync(new InvalidOperationException("DMs closed"));
		_guildMock!.GetAllMembersAsync().Returns([winner]);
		WeeklyEventItem item = new(1500, "Winner", "https://replay", WeeklyEventType.Most_damage);

		// Act.
		bool asked = await _service!.WeHaveAWinner(_guildMock, item, "Tiger I");

		// Assert.
		Assert.IsFalse(asked);
		await _generalChannelMock!.Received(1).SendMessageAsync(Arg.Is<IDiscordEmbed>(e => e.Description.Contains("**Winner**") && !e.Description.Contains("De winnaar mag nu de tank")));
		_botStateMock!.DidNotReceive().WeeklyEventWinner = Arg.Any<WeeklyEventWinner?>();
		_loggerMock!.Received(1).Log(LogLevel.Warning, Arg.Any<EventId>(), Arg.Is<object>(o => o!.ToString()!.Contains("Could not send the private message")), Arg.Any<InvalidOperationException>(), Arg.Any<Func<object, Exception?, string>>());
		VerifyLogged(LogLevel.Information, "Weekly event winner Winner found; private message asking for the next tank sent: False.");
	}

	[TestMethod]
	public async Task WeHaveAWinner_LogsError_WhenTheAnnouncementInGeneralFails()
	{
		// Arrange.
		IDiscordMember winner = Member(10, "Winner");
		_guildMock!.GetAllMembersAsync().Returns([winner]);
		_generalChannelMock!.SendMessageAsync(Arg.Any<IDiscordEmbed>()).ThrowsAsync(new InvalidOperationException("No access"));
		WeeklyEventItem item = new(1500, "Winner", "https://replay", WeeklyEventType.Most_damage);

		// Act.
		bool asked = await _service!.WeHaveAWinner(_guildMock, item, "Tiger I");

		// Assert.
		Assert.IsTrue(asked);
		_loggerMock!.Received(1).Log(LogLevel.Error, Arg.Any<EventId>(), Arg.Is<object>(o => o!.ToString()!.Contains("Could not announce the weekly event winner")), Arg.Any<InvalidOperationException>(), Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task WeHaveAWinner_DoesNothing_WhenGeneralChannelIsMissing()
	{
		// Arrange.
		_guildMock!.GetChannel(GeneralChannelId).Returns((IDiscordChannel?) null);
		WeeklyEventItem item = new(1500, "Winner", "https://replay", WeeklyEventType.Most_damage);

		// Act.
		bool asked = await _service!.WeHaveAWinner(_guildMock, item, "Tiger I");

		// Assert.
		Assert.IsFalse(asked);
		await _guildMock.DidNotReceive().GetAllMembersAsync();
		await _botNotificationsChannelMock!.DidNotReceiveWithAnyArgs().SendMessageAsync(default(string)!);
	}

	[TestMethod]
	[DataRow("NoParticipants", "niemand meegedaan", DisplayName = "No participants")]
	[DataRow("WinnerNotReachable", "niet bereiken", DisplayName = "Winner not reachable")]
	[DataRow("NoRunningEvent", "lag een tijdje stil", DisplayName = "No running event")]
	public async Task StartRandomWeeklyEvent_StartsAndAnnouncesTheEvent_WithTheOnlyTechTreeTankOfTier8To10NotUsedRecently(string reasonName, string reasonText)
	{
		// Arrange.
		RandomTankReason reason = Enum.Parse<RandomTankReason>(reasonName);
		SetupVehicles(
			Vehicle(1, "Tiger II", tier: 8),
			Vehicle(2, "Recent tank", tier: 9),
			Vehicle(3, "Premium tank", tier: 8, isPremium: true),
			Vehicle(4, "Tier 7 tank", tier: 7));
		IDiscordMessage recentEvent = WeeklyEventMessage("Recent tank");
		_weeklyEventChannelMock!.GetMessagesAsync(4).Returns([recentEvent]);

		// Act.
		bool started = await _service!.StartRandomWeeklyEvent(_guildMock!, reason);

		// Assert.
		Assert.IsTrue(started);
		await _weeklyEventChannelMock.Received(1).SendMessageAsync(Arg.Is<IDiscordEmbed>(e => e.Title == "Tiger II"));
		await _generalChannelMock!.Received(1).SendMessageAsync(Arg.Is<IDiscordEmbed>(e => e.Title == "\uD83C\uDFB2 Nieuw wekelijks event: de Tiger II!" && e.Description.Contains(reasonText) && e.Description.Contains("<#4>") && e.Description.Contains("<#3>")));
		await _botNotificationsChannelMock!.DidNotReceiveWithAnyArgs().SendMessageAsync(default(string)!);
		await _botNotificationsChannelMock!.Received(1).SendMessageAsync(Arg.Is<IDiscordEmbed>(e => e.Title == "Nieuw wekelijks event" &&
																						  e.Description.Contains(reasonText) &&
																						  e.Description.Contains("willekeurige tank: **Tiger II**.") &&
																						  e.Inner.Color.Value.Value == MessageStyle.InformationColor.Value));
		_botStateMock!.Received(1).WeeklyEventWinner = null;
		VerifyLogged(LogLevel.Information, $"New weekly event started with the random tank Tiger II ({reason}).");
	}

	[TestMethod]
	[DataRow(7, false, DisplayName = "Tier 7")]
	[DataRow(8, true, DisplayName = "Tier 8")]
	[DataRow(9, true, DisplayName = "Tier 9")]
	[DataRow(10, true, DisplayName = "Tier 10")]
	public async Task StartRandomWeeklyEvent_PicksATechTreeTank_WhenItsTierIs8To10(int tier, bool picked)
	{
		// Arrange.
		SetupVehicles(Vehicle(1, "Some tank", tier: tier));
		_weeklyEventChannelMock!.GetMessagesAsync(4).Returns([]);

		// Act.
		bool started = await _service!.StartRandomWeeklyEvent(_guildMock!, RandomTankReason.NoParticipants);

		// Assert.
		Assert.AreEqual(picked, started);
	}

	[TestMethod]
	public async Task StartRandomWeeklyEvent_DoesNotPickACollectorTank()
	{
		// Arrange.
		// BlitzKit tells collector and premium tanks apart, so a collector tank is not marked as premium.
		WotbVehicle collector = Vehicle(18049, "Lion", tier: 10);
		collector.IsCollector = true;
		SetupVehicles(collector);
		_weeklyEventChannelMock!.GetMessagesAsync(4).Returns([]);

		// Act.
		bool started = await _service!.StartRandomWeeklyEvent(_guildMock!, RandomTankReason.NoParticipants);

		// Assert.
		Assert.IsFalse(started);
	}

	[TestMethod]
	public async Task StartRandomWeeklyEvent_ReportsTheEventThatEnded_WhenItsTankIsGiven()
	{
		// Arrange.
		SetupVehicles(Vehicle(1, "Tiger II", tier: 8));
		_weeklyEventChannelMock!.GetMessagesAsync(4).Returns([]);

		// Act.
		bool started = await _service!.StartRandomWeeklyEvent(_guildMock!, RandomTankReason.NoParticipants, "WZ-120");

		// Assert.
		Assert.IsTrue(started);
		await _botNotificationsChannelMock!.Received(1).SendMessageAsync(Arg.Is<IDiscordEmbed>(e => e.Title == "Wekelijks event afgelopen: WZ-120" &&
																						   e.Description.Contains("niemand meegedaan") &&
																						   e.Description.Contains("**Tiger II**")));
	}

	[TestMethod]
	public async Task StartRandomWeeklyEvent_LogsWarning_WhenTheBotNotificationsReportFails()
	{
		// Arrange.
		SetupVehicles(Vehicle(1, "Tiger II", tier: 8));
		_weeklyEventChannelMock!.GetMessagesAsync(4).Returns([]);
		_botNotificationsChannelMock!.SendMessageAsync(Arg.Any<IDiscordEmbed>()).ThrowsAsync(new InvalidOperationException("No access"));

		// Act.
		bool started = await _service!.StartRandomWeeklyEvent(_guildMock!, RandomTankReason.NoParticipants);

		// Assert.
		Assert.IsTrue(started);
		_loggerMock!.Received(1).Log(LogLevel.Warning, Arg.Any<EventId>(), Arg.Is<object>(o => o!.ToString()!.Contains("Could not post the weekly event report in the Bot Notifications channel.")), Arg.Any<InvalidOperationException>(), Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task StartRandomWeeklyEvent_StartsWithoutReport_WhenTheBotNotificationsChannelIsMissing()
	{
		// Arrange.
		_guildMock!.GetChannel(BotNotificationsChannelId).Returns((IDiscordChannel?) null);
		SetupVehicles(Vehicle(1, "Tiger II", tier: 8));
		_weeklyEventChannelMock!.GetMessagesAsync(4).Returns([]);

		// Act.
		bool started = await _service!.StartRandomWeeklyEvent(_guildMock, RandomTankReason.NoParticipants);

		// Assert.
		Assert.IsTrue(started);
		await _botNotificationsChannelMock!.DidNotReceiveWithAnyArgs().SendMessageAsync(default(IDiscordEmbed)!);
	}

	[TestMethod]
	public async Task AnnounceNewWeeklyEventAsync_NamesTheWinnerAndReportsInBotNotifications_WhenTheWinnerChoseWithAKnownInGameName()
	{
		// Act.
		await _service!.AnnounceNewWeeklyEventAsync(_guildMock!, "WZ-120", WeeklyEventChoice.Winner, "Player" + Constants.UNDERSCORE_REPLACEMENT_CHAR + "one");

		// Assert.
		await _generalChannelMock!.Received(1).SendMessageAsync(Arg.Is<IDiscordEmbed>(e => e.Title.EndsWith("Nieuw wekelijks event: de WZ-120!") && e.Description.Contains("\n**Player\\_one** heeft deze tank gekozen als winnaar van vorige week.\n")));
		await _botNotificationsChannelMock!.Received(1).SendMessageAsync(Arg.Is<IDiscordEmbed>(e => e.Title == "Nieuw wekelijks event: WZ-120" &&
																						   e.Description == "**Player\\_one** heeft de **WZ-120** gekozen. Het nieuwe wekelijkse event is gestart." &&
																						   e.Inner.Color.Value.Value == MessageStyle.InformationColor.Value));
		VerifyLogged(LogLevel.Information, "New weekly event with the chosen tank WZ-120 announced in the General channel.");
	}

	[TestMethod]
	public async Task AnnounceNewWeeklyEventAsync_ReportsWithoutName_WhenTheWinnersInGameNameIsUnknown()
	{
		// Act.
		await _service!.AnnounceNewWeeklyEventAsync(_guildMock!, "WZ-120", WeeklyEventChoice.Winner);

		// Assert.
		await _botNotificationsChannelMock!.Received(1).SendMessageAsync(Arg.Is<IDiscordEmbed>(e => e.Description.StartsWith("De winnaar heeft de **WZ-120** gekozen.")));
	}

	[TestMethod]
	public async Task AnnounceNewWeeklyEventAsync_DoesNotReport_WhenAModeratorChose()
	{
		// Act.
		await _service!.AnnounceNewWeeklyEventAsync(_guildMock!, "WZ-120", WeeklyEventChoice.Moderator, "Player");

		// Assert.
		await _generalChannelMock!.Received(1).SendMessageAsync(Arg.Is<IDiscordEmbed>(e => e.Description.Contains("Een moderator heeft deze tank gekozen.") && !e.Description.Contains("Player")));
		await _botNotificationsChannelMock!.DidNotReceiveWithAnyArgs().SendMessageAsync(default(IDiscordEmbed)!);
	}

	[TestMethod]
	public async Task AnnounceNewWeeklyEventAsync_StillReports_WhenTheAnnouncementInGeneralFails()
	{
		// Arrange.
		_generalChannelMock!.SendMessageAsync(Arg.Any<IDiscordEmbed>()).ThrowsAsync(new InvalidOperationException("No access"));

		// Act.
		await _service!.AnnounceNewWeeklyEventAsync(_guildMock!, "WZ-120", WeeklyEventChoice.Winner, "Winner");

		// Assert.
		await _botNotificationsChannelMock!.Received(1).SendMessageAsync(Arg.Any<IDiscordEmbed>());
		_loggerMock!.DidNotReceive().Log(LogLevel.Information, Arg.Any<EventId>(), Arg.Is<object>(o => o!.ToString()!.Contains("announced in the General channel")), Arg.Any<Exception?>(), Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task AnnounceNewWeeklyEventAsync_OnlyReports_WhenTheGeneralChannelIsMissing()
	{
		// Arrange.
		_guildMock!.GetChannel(GeneralChannelId).Returns((IDiscordChannel?) null);

		// Act.
		await _service!.AnnounceNewWeeklyEventAsync(_guildMock, "WZ-120", WeeklyEventChoice.Winner, "Winner");

		// Assert.
		await _generalChannelMock!.DidNotReceiveWithAnyArgs().SendMessageAsync(default(IDiscordEmbed)!);
		await _botNotificationsChannelMock!.Received(1).SendMessageAsync(Arg.Any<IDiscordEmbed>());
	}

	[TestMethod]
	public async Task IsRecentWeeklyEventTankAsync_ReturnsTrue_WhenTheTankIsOneOfTheRecentEventsWithoutRegardToCase()
	{
		// Arrange.
		IDiscordMessage recentEvent = WeeklyEventMessage("Tiger I");
		_weeklyEventChannelMock!.GetMessagesAsync(4).Returns([recentEvent]);

		// Act.
		bool recent = await _service!.IsRecentWeeklyEventTankAsync(Vehicle(1, "tiger i", tier: 7), _weeklyEventChannelMock);

		// Assert.
		Assert.IsTrue(recent);
	}

	[TestMethod]
	public async Task IsRecentWeeklyEventTankAsync_ReturnsFalse_WhenTheTankWasNotUsedRecently()
	{
		// Arrange.
		IDiscordMessage recentEvent = WeeklyEventMessage("Tiger I");
		_weeklyEventChannelMock!.GetMessagesAsync(4).Returns([recentEvent]);

		// Act.
		bool recent = await _service!.IsRecentWeeklyEventTankAsync(Vehicle(2, "Panther", tier: 7), _weeklyEventChannelMock);

		// Assert.
		Assert.IsFalse(recent);
	}

	[TestMethod]
	public async Task StartRandomWeeklyEvent_TellsTheWinner_WhenTheWinnerDidNotChoose()
	{
		// Arrange.
		IDiscordMember winner = Member(10, "[TAG] Winner");
		_guildMock!.GetMemberAsync(10).Returns(winner);
		_botStateMock!.WeeklyEventWinner.Returns(new WeeklyEventWinner { UserId = 10, LastEventDate = DateTime.Now.AddDays(-1) });
		SetupVehicles(Vehicle(1, "Tiger II", tier: 8));
		_weeklyEventChannelMock!.GetMessagesAsync(4).Returns([]);

		// Act.
		bool started = await _service!.StartRandomWeeklyEvent(_guildMock, RandomTankReason.WinnerDidNotChoose);

		// Assert.
		Assert.IsTrue(started);
		await winner.Received(1).SendMessageAsync(Arg.Is<string>(s => s.StartsWith(@"Hoi \[TAG\] Winner! ") && s.Contains("niet op tijd een tank gekozen") && s.Contains("**Tiger II**")));
		await _generalChannelMock!.Received(1).SendMessageAsync(Arg.Is<IDiscordEmbed>(e => e.Description.Contains("niet op tijd een tank gekozen")));
	}

	[TestMethod]
	public async Task StartRandomWeeklyEvent_LogsWarning_WhenTheWinnerCannotBeTold()
	{
		// Arrange.
		IDiscordMember winner = Member(10, "Winner");
		winner.SendMessageAsync(Arg.Any<string>()).ThrowsAsync(new InvalidOperationException("DMs closed"));
		_guildMock!.GetMemberAsync(10).Returns(winner);
		_botStateMock!.WeeklyEventWinner.Returns(new WeeklyEventWinner { UserId = 10 });
		SetupVehicles(Vehicle(1, "Tiger II", tier: 8));
		_weeklyEventChannelMock!.GetMessagesAsync(4).ThrowsAsync(new InvalidOperationException("No access"));

		// Act.
		bool started = await _service!.StartRandomWeeklyEvent(_guildMock, RandomTankReason.WinnerDidNotChoose);

		// Assert.
		Assert.IsTrue(started);
		_loggerMock!.Received(1).Log(LogLevel.Warning, Arg.Any<EventId>(), Arg.Is<object>(o => o!.ToString()!.Contains("Could not tell the weekly event winner 10")), Arg.Any<InvalidOperationException>(), Arg.Any<Func<object, Exception?, string>>());
		_loggerMock!.Received(1).Log(LogLevel.Warning, Arg.Any<EventId>(), Arg.Is<object>(o => o!.ToString()!.Contains("Could not read the recent weekly events")), Arg.Any<InvalidOperationException>(), Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task StartRandomWeeklyEvent_LogsError_WhenTheAnnouncementInGeneralFails()
	{
		// Arrange.
		SetupVehicles(Vehicle(1, "Tiger II", tier: 8));
		_weeklyEventChannelMock!.GetMessagesAsync(4).Returns([]);
		_generalChannelMock!.SendMessageAsync(Arg.Any<IDiscordEmbed>()).ThrowsAsync(new InvalidOperationException("No access"));

		// Act.
		bool started = await _service!.StartRandomWeeklyEvent(_guildMock!, RandomTankReason.NoParticipants);

		// Assert.
		Assert.IsTrue(started);
		_loggerMock!.Received(1).Log(LogLevel.Error, Arg.Any<EventId>(), Arg.Is<object>(o => o!.ToString()!.Contains("Could not announce the new weekly event with the tank Tiger II")), Arg.Any<InvalidOperationException>(), Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	[DataRow(true, false, DisplayName = "Vehicle list not loaded")]
	[DataRow(false, false, DisplayName = "No tank available")]
	[DataRow(false, true, DisplayName = "Event message not posted")]
	public async Task StartRandomWeeklyEvent_ReportsInBotNotifications_WhenNoEventCanBeStarted(bool vehiclesMissing, bool postFails)
	{
		// Arrange.
		_botStateMock!.WeeklyEventWinner.Returns(new WeeklyEventWinner { UserId = 10 });

		if (vehiclesMissing)
		{
			_vehiclesRepositoryMock!.GetAllAsync().Returns((Dictionary<string, WotbVehicle>?) null);
		}
		else
		{
			SetupVehicles(postFails ? Vehicle(1, "Tiger II", tier: 8) : Vehicle(4, "Tier 7 tank", tier: 7));
		}

		_weeklyEventChannelMock!.GetMessagesAsync(4).Returns([]);
		_weeklyEventChannelMock.SendMessageAsync(Arg.Any<IDiscordEmbed>()).ThrowsAsync(new InvalidOperationException("No access"));

		// Act.
		bool started = await _service!.StartRandomWeeklyEvent(_guildMock!, RandomTankReason.NoParticipants);

		// Assert.
		Assert.IsFalse(started);
		_botStateMock.Received(1).WeeklyEventWinner = null; // Not retried on every heartbeat.
		await _botNotificationsChannelMock!.Received(1).SendMessageAsync(Arg.Is<IDiscordEmbed>(e => e.Description.Contains("nlbe weekly <tank>") && e.Inner.Color.Value.Value == MessageStyle.WarningColor.Value));
		await _generalChannelMock!.DidNotReceiveWithAnyArgs().SendMessageAsync(default(IDiscordEmbed)!);
		VerifyLogged(LogLevel.Error, "No new weekly event started with a random tank (NoParticipants)");
	}

	[TestMethod]
	public async Task StartRandomWeeklyEvent_DoesNothing_WhenTheWeeklyEventChannelIsMissing()
	{
		// Arrange.
		_guildMock!.GetChannel(WeeklyEventChannelId).Returns((IDiscordChannel?) null);

		// Act.
		bool started = await _service!.StartRandomWeeklyEvent(_guildMock, RandomTankReason.NoParticipants);

		// Assert.
		Assert.IsFalse(started);
		await _vehiclesRepositoryMock!.DidNotReceive().GetAllAsync();
	}

	[TestMethod]
	public async Task ReadWeeklyEvent_LoadsEventFromLastMessage_WhenChannelHasMessage()
	{
		// Arrange.
		IDiscordMessage message = WeeklyEventMessage("Tiger I");
		_weeklyEventChannelMock!.GetMessagesAsync(1).Returns([message]);

		// Act.
		await _service!.ReadWeeklyEvent(_guildMock!);

		// Assert.
		Assert.AreSame(message, _service.DiscordMessage);
		Assert.AreEqual("Tiger I", _service.WeeklyEvent!.Tank);
	}

	[TestMethod]
	public async Task GetStringForWeeklyEvent_AddsTheFirstScore_WhenTheEventHasNoScoresYet()
	{
		// Arrange.
		// As Discord returns the message of a new event: without fields.
		DiscordEmbed embed = JsonConvert.DeserializeObject<DiscordEmbed>("{\"title\":\"Tiger I\",\"description\":\"Germany\\nVan maandag\"}")!;
		IDiscordMessage message = WeeklyEventMessage("Tiger I");
		message.Embeds.Returns([new DiscordEmbedWrapper(embed)]);
		_weeklyEventChannelMock!.GetMessagesAsync(1).Returns([message]);
		_vehiclesRepositoryMock!.GetByIdAsync(5).Returns(new WotbVehicle() { TankId = 5, Name = "Tiger I" });
		DateTime start = WeeklyEvent.LastWeeklyReset(message.CreationTimestamp.UtcDateTime);
		WotInspectorBattle battle = new()
		{
			Id = "battle",
			PlayerName = "Winner",
			DetailsUrl = "https://replay",
			VehicleDescr = 5,
			DamageMade = 2500,
			RoomType = 1,
			BattleStartTime = start.AddHours(1)
		};

		// Act.
		await _service!.GetStringForWeeklyEvent(_guildMock!, battle);

		// Assert.
		await message.Received(1).ModifyAsync(Arg.Is<IDiscordEmbed>(e => e.Fields.Count == 1 && e.Fields[0].Value == "1. [Winner](https://replay) `2500` damage"));
	}

	[TestMethod]
	public async Task ReadWeeklyEvent_KeepsTheEventAndItsMessageTogether_WhenTheNewMessageCannotBeRead()
	{
		// Arrange.
		IDiscordMessage previous = WeeklyEventMessage("Tiger I");
		IDiscordMessage unreadable = WeeklyEventMessage("Maus");
		unreadable.CreationTimestamp.Returns(_ => throw new InvalidOperationException("unreadable"));
		_weeklyEventChannelMock!.GetMessagesAsync(1).Returns([previous], [unreadable]);
		await _service!.ReadWeeklyEvent(_guildMock!);

		// Act.
		await _service.ReadWeeklyEvent(_guildMock!);

		// Assert.
		Assert.AreEqual("Tiger I", _service.WeeklyEvent!.Tank);
		Assert.AreSame(previous, _service.DiscordMessage); // Otherwise the scores of the previous event overwrite the new message.
	}

	[TestMethod]
	public async Task ReadWeeklyEvent_LoadsTheLatestEventOfTheBot_WhenTheLastMessageIsNotTheEvent()
	{
		// Arrange.
		IDiscordMessage remark = Substitute.For<IDiscordMessage>();
		remark.Author.Id.Returns(99UL);
		remark.Embeds.Returns([]);
		IDiscordMessage embedOfSomeoneElse = WeeklyEventMessage("Maus");
		embedOfSomeoneElse.Author.Id.Returns(99UL);
		IDiscordMessage newest = WeeklyEventMessage("Tiger I");
		IDiscordMessage older = WeeklyEventMessage("Leopard 1");
		_weeklyEventChannelMock!.GetMessagesAsync(1).Returns([remark]);
		_weeklyEventChannelMock.GetMessagesAsync(Arg.Is<int>(i => i > 1)).Returns([remark, embedOfSomeoneElse, newest, older]);

		// Act.
		await _service!.ReadWeeklyEvent(_guildMock!);

		// Assert.
		Assert.AreSame(newest, _service.DiscordMessage);
		Assert.AreEqual("Tiger I", _service.WeeklyEvent!.Tank);
		VerifyLogged(LogLevel.Warning, "is not the weekly event; looking for it");
	}

	[TestMethod]
	public async Task ReadWeeklyEvent_LogsError_WhenNoRecentMessageIsTheEvent()
	{
		// Arrange.
		IDiscordMessage remark = Substitute.For<IDiscordMessage>();
		remark.Author.Id.Returns(99UL);
		remark.Embeds.Returns([]);
		_weeklyEventChannelMock!.GetMessagesAsync(Arg.Any<int>()).Returns([remark]);

		// Act.
		await _service!.ReadWeeklyEvent(_guildMock!);

		// Assert.
		Assert.IsNull(_service.WeeklyEvent);
		Assert.IsNull(_service.DiscordMessage);
		VerifyLogged(LogLevel.Error, "No weekly event message found in the last");
	}

	[TestMethod]
	public async Task ReadWeeklyEvent_LogsWarning_WhenChannelHasNoMessages()
	{
		// Arrange.
		_weeklyEventChannelMock!.GetMessagesAsync(1).Returns([]);

		// Act.
		await _service!.ReadWeeklyEvent(_guildMock!);

		// Assert.
		Assert.IsNull(_service.WeeklyEvent);
		VerifyLogged(LogLevel.Warning, "The weekly event channel has no messages");
	}

	[TestMethod]
	public async Task ReadWeeklyEvent_LogsErrorAndKeepsRunning_WhenLoadingMessagesFails()
	{
		// Arrange.
		// Only the exception type counts, not a message that looks like a 404.
		_weeklyEventChannelMock!.GetMessagesAsync(1).ThrowsAsync(new InvalidOperationException("Not found: 404"));

		// Act.
		await _service!.ReadWeeklyEvent(_guildMock!);

		// Assert.
		Assert.IsNull(_service.WeeklyEvent);
		_loggerMock!.Received(1).Log(LogLevel.Error, Arg.Any<EventId>(), Arg.Any<object>(), Arg.Any<InvalidOperationException>(), Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task ReadWeeklyEvent_LogsWarningAndKeepsRunning_WhenTheMessageIsNotFound()
	{
		// Arrange.
		// DSharpPlus throws NotFoundException for a missing message; it has no public constructor.
		NotFoundException notFound = (NotFoundException) RuntimeHelpers.GetUninitializedObject(typeof(NotFoundException));
		_weeklyEventChannelMock!.GetMessagesAsync(1).ThrowsAsync(notFound);

		// Act.
		await _service!.ReadWeeklyEvent(_guildMock!);

		// Assert.
		Assert.IsNull(_service.WeeklyEvent);
		_loggerMock!.Received(1).Log(LogLevel.Warning, Arg.Any<EventId>(), Arg.Is<object>(o => o!.ToString()!.Contains("was not found")), notFound, Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task ReadWeeklyEvent_DoesNothing_WhenChannelIsMissing()
	{
		// Arrange.
		_guildMock!.GetChannel(WeeklyEventChannelId).Returns((IDiscordChannel?) null);

		// Act.
		await _service!.ReadWeeklyEvent(_guildMock);

		// Assert.
		await _weeklyEventChannelMock!.DidNotReceiveWithAnyArgs().GetMessagesAsync(default);
		Assert.IsNull(_service.WeeklyEvent);
	}

	[TestMethod]
	public async Task CreateNewWeeklyEvent_PostsTheTankCardAndNoScores_WhenTheEventStarts()
	{
		// Act.
		await _service!.CreateNewWeeklyEvent("Tiger I", _weeklyEventChannelMock!);

		// Assert.
		await _weeklyEventChannelMock!.Received(1).SendMessageAsync(Arg.Is<IDiscordEmbed>(e =>
			e.Title == "Tiger I" &&
			e.Fields.Count == 0 &&
			e.Description.StartsWith("Details of Tiger I\nVan ", StringComparison.Ordinal) &&
			e.Description.Contains("Nog geen replays ingestuurd") &&
			e.Thumbnail.Url.ToString() == "https://tank.example/image.webp"));
		VerifyLogged(LogLevel.Information, "New weekly event with tank Tiger I posted");
	}

	[TestMethod]
	public async Task CreateNewWeeklyEvent_PostsTheEventWithTheNameOnly_WhenTheTankCardCannotBeBuilt()
	{
		// Arrange.
		_tankCardServiceMock!.GetCardAsync("Tiger I").ThrowsAsync(new InvalidOperationException("API down"));

		// Act.
		await _service!.CreateNewWeeklyEvent("Tiger I", _weeklyEventChannelMock!);

		// Assert.
		await _weeklyEventChannelMock!.Received(1).SendMessageAsync(Arg.Is<IDiscordEmbed>(e => e.Title == "Tiger I" && e.Thumbnail == null));
		_loggerMock!.Received(1).Log(LogLevel.Warning, Arg.Any<EventId>(), Arg.Is<object>(o => o!.ToString()!.Contains("The tank card of Tiger I could not be built")), Arg.Any<InvalidOperationException>(), Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task CreateNewWeeklyEvent_LogsError_WhenPostingFails()
	{
		// Arrange.
		_weeklyEventChannelMock!.SendMessageAsync(Arg.Any<IDiscordEmbed>()).ThrowsAsync(new InvalidOperationException("Discord is down"));
		_weeklyEventChannelMock.Name.Returns("weekly-event");

		// Act.
		await _service!.CreateNewWeeklyEvent("Tiger I", _weeklyEventChannelMock);

		// Assert.
		_loggerMock!.Received(1).Log(LogLevel.Error, Arg.Any<EventId>(), Arg.Is<object>(o => o!.ToString()! == "Could not post the new weekly event with tank Tiger I in weekly-event; the event was not started. Start it with the weekly command."), Arg.Any<InvalidOperationException>(), Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	[DataRow("Winner", "De winnaar van vorige week heeft deze tank gekozen.", DisplayName = "Chosen by the winner")]
	[DataRow("Moderator", "Een moderator heeft deze tank gekozen.", DisplayName = "Chosen by a moderator")]
	public async Task AnnounceNewWeeklyEventAsync_PostsOneGoldEmbedInGeneral_WhenTheTankWasChosen(string choiceName, string introduction)
	{
		// Act.
		await _service!.AnnounceNewWeeklyEventAsync(_guildMock!, "Tiger I", Enum.Parse<WeeklyEventChoice>(choiceName));

		// Assert.
		await _generalChannelMock!.Received(1).SendMessageAsync(Arg.Any<IDiscordEmbed>());
		await _generalChannelMock!.DidNotReceiveWithAnyArgs().SendMessageAsync(default!, default!);
		IDiscordEmbed embed = (IDiscordEmbed) _generalChannelMock!.ReceivedCalls().Single(call => call.GetArguments().FirstOrDefault() is IDiscordEmbed).GetArguments()[0]!;
		Assert.AreEqual("\uD83C\uDF89 Nieuw wekelijks event: de Tiger I!", embed.Title);
		Assert.AreEqual(Constants.WEEKLY_EVENT_COLOR.Value, embed.Inner.Color.Value.Value);
		Assert.AreEqual("Details of Tiger I\n" + introduction + "\n" +
			"De speler met de meeste damage in \u00E9\u00E9n battle wint en mag de tank van volgende week kiezen.\n" +
			"Stuur je replays in via <#4> en volg de stand in <#3>. Veel succes! \uD83D\uDCAA", embed.Description);
	}

	[TestMethod]
	[DataRow(4UL, 0UL, "Stuur je replays in via <#4>. Veel succes! \uD83D\uDCAA", DisplayName = "Only the replay channel")]
	[DataRow(0UL, 3UL, "Volg de stand in <#3>. Veel succes! \uD83D\uDCAA", DisplayName = "Only the weekly event channel")]
	[DataRow(0UL, 0UL, "Veel succes! \uD83D\uDCAA", DisplayName = "No channels")]
	public async Task AnnounceNewWeeklyEventAsync_LeavesOutTheLink_WhenTheChannelIsNotConfigured(ulong replayResults, ulong weeklyEvent, string lastLine)
	{
		// Arrange.
		IOptions<BotOptions> options = Options.Create(new BotOptions()
		{
			ChannelIds = new() { General = GeneralChannelId, ReplayResults = replayResults, WeeklyEvent = weeklyEvent },
			Features = new() { WeeklyEvent = true }
		});
		WeeklyEventService service = new(_userServiceMock!, _botStateMock!, _loggerMock!, options, _vehiclesRepositoryMock!, _tankCardServiceMock!);

		// Act.
		await service.AnnounceNewWeeklyEventAsync(_guildMock!, "Tiger I", WeeklyEventChoice.Winner);

		// Assert.
		await _generalChannelMock!.Received(1).SendMessageAsync(Arg.Is<IDiscordEmbed>(e => e.Description.EndsWith("\n" + lastLine, StringComparison.Ordinal)));
	}

	[TestMethod]
	public async Task AnnounceNewWeeklyEventAsync_PostsNothing_WhenTheGeneralChannelIsMissing()
	{
		// Arrange.
		_guildMock!.GetChannel(GeneralChannelId).Returns((IDiscordChannel?) null);

		// Act.
		await _service!.AnnounceNewWeeklyEventAsync(_guildMock, "Tiger I", WeeklyEventChoice.Winner);

		// Assert.
		await _generalChannelMock!.DidNotReceiveWithAnyArgs().SendMessageAsync(default(IDiscordEmbed)!);
	}

	[TestMethod]
	public async Task AnnounceNewWeeklyEventAsync_LogsError_WhenThePostFails()
	{
		// Arrange.
		_generalChannelMock!.SendMessageAsync(Arg.Any<IDiscordEmbed>()).ThrowsAsync(new InvalidOperationException("No access"));

		// Act.
		await _service!.AnnounceNewWeeklyEventAsync(_guildMock!, "Tiger I", WeeklyEventChoice.Moderator);

		// Assert.
		_loggerMock!.Received(1).Log(LogLevel.Error, Arg.Any<EventId>(), Arg.Is<object>(o => o!.ToString()!.Contains("Could not announce the new weekly event with the tank Tiger I")), Arg.Any<InvalidOperationException>(), Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task UpdateLastWeeklyEvent_LogsError_WhenNoEventIsLoaded()
	{
		// Act.
		await _service!.UpdateLastWeeklyEvent();

		// Assert.
		VerifyLogged(LogLevel.Error, "No weekly event loaded; the weekly event message was not updated.");
	}

	[TestMethod]
	public async Task UpdateLastWeeklyEvent_UpdatesMessage_WhenEventIsLoaded()
	{
		// Arrange.
		IDiscordMessage message = WeeklyEventMessage("Tiger I");
		_weeklyEventChannelMock!.GetMessagesAsync(1).Returns([message]);
		await _service!.ReadWeeklyEvent(_guildMock!);

		// Act.
		await _service.UpdateLastWeeklyEvent();

		// Assert.
		await message.Received(1).ModifyAsync(Arg.Is<IDiscordEmbed>(e => e.Title == "Tiger I"));
	}

	[TestMethod]
	public async Task CheckAndHandleWeeklyEvent_LogsErrorAndReturnsNothing_WhenNoEventIsLoaded()
	{
		// Act.
		List<WeeklyEventType> result = await _service!.CheckAndHandleWeeklyEvent(new WotInspectorBattle());

		// Assert.
		Assert.IsEmpty(result);
		VerifyLogged(LogLevel.Error, "No weekly event loaded");
	}

	[TestMethod]
	public async Task CheckAndHandleWeeklyEvent_RecordsBetterScoresAndUpdatesMessage_WhenReplayIsInEventTank()
	{
		// Arrange.
		IDiscordMessage message = WeeklyEventMessage("Tiger I");
		_weeklyEventChannelMock!.GetMessagesAsync(1).Returns([message]);
		await _service!.ReadWeeklyEvent(_guildMock!);
		_vehiclesRepositoryMock!.GetByIdAsync(5).Returns(new WotbVehicle() { TankId = 5, Name = "Tiger I" });
		WotInspectorBattle battle = new()
		{
			Id = "battle",
			PlayerName = "Winner",
			DetailsUrl = "https://replay",
			VehicleDescr = 5,
			DamageMade = 2500,
			ExpBase = 900,
			CreditsBase = 0
		};

		// Act.
		List<WeeklyEventType> result = await _service.CheckAndHandleWeeklyEvent(battle);

		// Assert.
		CollectionAssert.AreEqual(new[] { WeeklyEventType.Most_damage, WeeklyEventType.Most_exp }, result);
		Assert.AreEqual("Winner", _service.WeeklyEvent!.WeeklyEventItems[0].Player);
		Assert.AreEqual(2500, _service.WeeklyEvent.WeeklyEventItems[0].Value);
		await message.Received(1).ModifyAsync(Arg.Any<IDiscordEmbed>());
		VerifyLogged(LogLevel.Information, "New weekly event best score(s) by Winner");
	}

	[TestMethod]
	public async Task GetStringForWeeklyEvent_CountsTheReplay_WhenTheEventHasTheOldNameOfTheTank()
	{
		// Arrange.
		WotInspectorBattle battle = await SetupCountingBattle(damage: 2500, exp: 900);
		_vehiclesRepositoryMock!.GetByIdAsync(5).Returns(new WotbVehicle() { TankId = 5, Name = "Tiger 1", Aliases = ["Tiger I"] });

		// Act.
		string result = await _service!.GetStringForWeeklyEvent(_guildMock!, battle);

		// Assert.
		Assert.IsFalse(string.IsNullOrEmpty(result));
		Assert.AreEqual(2500, _service.WeeklyEvent!.WeeklyEventItems[0].Value);
	}

	[TestMethod]
	public async Task StartRandomWeeklyEvent_SkipsARecentTank_WhenItsEventHasTheOldName()
	{
		// Arrange.
		WotbVehicle recent = Vehicle(1, "Obj. 140", tier: 10);
		recent.Aliases = ["Object 140"];
		SetupVehicles(recent);
		IDiscordMessage recentEvent = WeeklyEventMessage("Object 140");
		_weeklyEventChannelMock!.GetMessagesAsync(4).Returns([recentEvent]);

		// Act.
		bool started = await _service!.StartRandomWeeklyEvent(_guildMock!, RandomTankReason.NoParticipants);

		// Assert.
		Assert.IsFalse(started);
	}

	[TestMethod]
	public async Task CheckAndHandleWeeklyEvent_ReturnsNothing_WhenReplayIsInAnotherTank()
	{
		// Arrange.
		IDiscordMessage message = WeeklyEventMessage("Tiger I");
		_weeklyEventChannelMock!.GetMessagesAsync(1).Returns([message]);
		await _service!.ReadWeeklyEvent(_guildMock!);
		_vehiclesRepositoryMock!.GetByIdAsync(6).Returns(new WotbVehicle() { TankId = 6, Name = "Panther" });
		WotInspectorBattle battle = new()
		{
			VehicleDescr = 6,
			DamageMade = 2500
		};

		// Act.
		List<WeeklyEventType> result = await _service.CheckAndHandleWeeklyEvent(battle);

		// Assert.
		Assert.IsEmpty(result);
		Assert.AreEqual(0, _service.WeeklyEvent!.WeeklyEventItems[0].Value);
	}

	[TestMethod]
	public async Task CheckAndHandleWeeklyEvent_LogsWarning_WhenVehicleIsUnknown()
	{
		// Arrange.
		IDiscordMessage message = WeeklyEventMessage("Tiger I");
		_weeklyEventChannelMock!.GetMessagesAsync(1).Returns([message]);
		await _service!.ReadWeeklyEvent(_guildMock!);
		_vehiclesRepositoryMock!.GetByIdAsync(7).Returns((WotbVehicle?) null);

		// Act.
		List<WeeklyEventType> result = await _service.CheckAndHandleWeeklyEvent(new WotInspectorBattle() { VehicleDescr = 7 });

		// Assert.
		Assert.IsEmpty(result);
		VerifyLogged(LogLevel.Warning, "Vehicle 7 of replay");
	}

	[TestMethod]
	public async Task GetStringForWeeklyEvent_ReturnsNothingAndReadsNothing_WhenTheFeatureIsOff()
	{
		// Arrange.
		IOptions<BotOptions> options = Options.Create(new BotOptions() { ChannelIds = new() { WeeklyEvent = WeeklyEventChannelId } });
		WeeklyEventService service = new(_userServiceMock!, _botStateMock!, _loggerMock!, options, _vehiclesRepositoryMock!, _tankCardServiceMock!);

		// Act.
		string result = await service.GetStringForWeeklyEvent(_guildMock!, new WotInspectorBattle());

		// Assert.
		Assert.AreEqual(string.Empty, result);
		await _weeklyEventChannelMock!.DidNotReceiveWithAnyArgs().GetMessagesAsync(default);
		await _vehiclesRepositoryMock!.DidNotReceiveWithAnyArgs().GetByIdAsync(default);
	}

	[TestMethod]
	public async Task GetStringForWeeklyEvent_CongratulatesOnTheFirstPlace_WhenOnlyTheDamageIsBeaten()
	{
		// Arrange.
		WotInspectorBattle battle = await SetupCountingBattle(damage: 2500, exp: 0);

		// Act.
		string result = await _service!.GetStringForWeeklyEvent(_guildMock!, battle);

		// Assert.
		Assert.AreEqual("\uD83C\uDF89 Gefeliciteerd, je staat nu op **plek 1** in de top 10 van het wekelijkse event!", result);
	}

	[TestMethod]
	public async Task GetStringForWeeklyEvent_ListsTheRecordsApart_WhenOtherScoresAreBeatenToo()
	{
		// Arrange.
		WotInspectorBattle battle = await SetupCountingBattle(damage: 2500, exp: 900);

		// Act.
		string result = await _service!.GetStringForWeeklyEvent(_guildMock!, battle);

		// Assert.
		Assert.AreEqual("\uD83C\uDF89 Gefeliciteerd, je staat nu op **plek 1** in de top 10 van het wekelijkse event!\n\uD83C\uDF96\uFE0F Records (voor de eer): XP", result);
	}

	[TestMethod]
	public async Task GetStringForWeeklyEvent_NamesThePlace_WhenTheReplayEntersTheTop10WithoutARecord()
	{
		// Arrange.
		WotInspectorBattle battle = await SetupCountingBattle(damage: 1500, exp: 0, existingDamage: 3000);

		// Act.
		string result = await _service!.GetStringForWeeklyEvent(_guildMock!, battle);

		// Assert.
		Assert.AreEqual("Je staat nu op **plek 2** in de top 10 van het wekelijkse event!", result);
		Assert.AreEqual("Winner", _service.WeeklyEvent!.TopDamage[1].Player);
	}

	[TestMethod]
	public async Task GetStringForWeeklyEvent_NamesThePlaceAndTheRecords_WhenTheReplayIsARecordAndInTheTop10()
	{
		// Arrange.
		WotInspectorBattle battle = await SetupCountingBattle(damage: 1500, exp: 900, existingDamage: 3000);

		// Act.
		string result = await _service!.GetStringForWeeklyEvent(_guildMock!, battle);

		// Assert.
		Assert.AreEqual("Je staat nu op **plek 2** in de top 10 van het wekelijkse event!\n\uD83C\uDF96\uFE0F Records (voor de eer): XP", result);
	}

	[TestMethod]
	public async Task GetStringForWeeklyEvent_PutsTheReplayInTheTop10OfTheMessage_WhenTheReplayCounts()
	{
		// Arrange.
		IDiscordMessage message = WeeklyEventMessage("Tiger I");
		_weeklyEventChannelMock!.GetMessagesAsync(1).Returns([message]);
		await _service!.ReadWeeklyEvent(_guildMock!);
		_vehiclesRepositoryMock!.GetByIdAsync(5).Returns(new WotbVehicle() { TankId = 5, Name = "Tiger I" });
		WotInspectorBattle battle = new()
		{
			Id = "battle",
			PlayerName = "Winner",
			DetailsUrl = "https://replay",
			VehicleDescr = 5,
			DamageMade = 2500,
			RoomType = 1,
			BattleStartTime = _service.WeeklyEvent!.StartDate.AddHours(1)
		};

		// Act.
		await _service.GetStringForWeeklyEvent(_guildMock!, battle);

		// Assert.
		await message.Received(1).ModifyAsync(Arg.Is<IDiscordEmbed>(e => e.Fields.Count == 1 && e.Fields[0].Value == "1. [Winner](https://replay) `2500` damage" && e.Thumbnail.Url.ToString() == "https://tank.example/image.webp"));
		VerifyLogged(LogLevel.Information, "Winner is number 1 in the weekly event top 10");
	}

	[TestMethod]
	public async Task CheckAndHandleWeeklyEvent_KeepsTheCardOfTheMessage_WhenTheTankCardCannotBeBuilt()
	{
		// Arrange.
		WotInspectorBattle battle = await SetupCountingBattle(damage: 2500, exp: 0);
		_tankCardServiceMock!.GetCardAsync(Arg.Any<WotbVehicle>()).ThrowsAsync(new InvalidOperationException("API down"));

		// Act.
		List<WeeklyEventType> result = await _service!.CheckAndHandleWeeklyEvent(battle);

		// Assert.
		CollectionAssert.AreEqual(new[] { WeeklyEventType.Most_damage }, result);
		_loggerMock!.Received(1).Log(LogLevel.Warning, Arg.Any<EventId>(), Arg.Is<object>(o => o!.ToString()!.Contains("The tank card of Tiger I could not be built; the weekly event message keeps the card it had.")), Arg.Any<InvalidOperationException>(), Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task GetStringForWeeklyEvent_ReturnsEmptyString_WhenNoBestScoreIsBeaten()
	{
		// Arrange.
		WotInspectorBattle battle = await SetupCountingBattle(damage: 0, exp: 0);

		// Act.
		string result = await _service!.GetStringForWeeklyEvent(_guildMock!, battle);

		// Assert.
		Assert.AreEqual(string.Empty, result);
	}

	[TestMethod]
	public async Task GetStringForWeeklyEvent_ReturnsEmptyStringWithoutChecking_WhenTheRoomTypeDoesNotCount()
	{
		// Arrange.
		WotInspectorBattle battle = await SetupCountingBattle(damage: 2500, exp: 0, roomType: 2);

		// Act.
		string result = await _service!.GetStringForWeeklyEvent(_guildMock!, battle);

		// Assert.
		Assert.AreEqual(string.Empty, result);
		Assert.AreEqual(0, _service.WeeklyEvent!.WeeklyEventItems[0].Value);
		VerifyLogged(LogLevel.Debug, "does not count for the weekly event");
	}

	[TestMethod]
	public async Task GetStringForWeeklyEvent_ReturnsEmptyString_WhenTheVehicleIsUnknown()
	{
		// Arrange.
		WotInspectorBattle battle = await SetupCountingBattle(damage: 2500, exp: 0);
		_vehiclesRepositoryMock!.GetByIdAsync(5).Returns((WotbVehicle?) null);

		// Act.
		string result = await _service!.GetStringForWeeklyEvent(_guildMock!, battle);

		// Assert.
		Assert.AreEqual(string.Empty, result);
		VerifyLogged(LogLevel.Warning, "Vehicle 5 of replay battle not found");
	}

	[TestMethod]
	[DataRow("NLBE", "NLBE", DisplayName = "NLBE")]
	[DataRow("NLBE2", "NLBE2", DisplayName = "NLBE2")]
	[DataRow("", "", DisplayName = "No clan")]
	[DataRow(null, "", DisplayName = "No player data in the replay")]
	public async Task GetStringForWeeklyEvent_KeepsTheClanTagOfTheReplayWithTheScores(string? clanTag, string expected)
	{
		// Arrange.
		WotInspectorBattle battle = await SetupCountingBattle(damage: 2500, exp: 900);

		if (clanTag != null)
		{
			battle.Protagonist = 7;
			battle.PlayersData = [new WotInspectorPlayerData { DbId = 7, ClanTag = clanTag }];
		}

		// Act.
		await _service!.GetStringForWeeklyEvent(_guildMock!, battle);

		// Assert.
		WeeklyEvent weeklyEvent = _service.WeeklyEvent!;
		Assert.AreEqual("Winner", weeklyEvent.TopDamage[0].Player);
		Assert.AreEqual(expected, weeklyEvent.TopDamage[0].ClanTag);
		Assert.AreEqual(expected, weeklyEvent.WeeklyEventItems[(int) WeeklyEventType.Most_damage].ClanTag);
		Assert.AreEqual(expected, weeklyEvent.WeeklyEventItems[(int) WeeklyEventType.Most_exp].ClanTag);
	}

	[TestMethod]
	[DataRow("[NLBE2] Winner", "NLBE", "NLBE2", @"\[NLBE2\] Winner", DisplayName = "Changed clan since the replay")]
	[DataRow("[NLBE] Winner", "", "NLBE", @"\[NLBE\] Winner", DisplayName = "Score without a tag")]
	[DataRow("[] Winner", "NLBE", "", "Winner", DisplayName = "Left the clan")]
	public async Task WeHaveAWinner_FindsTheWinnerByNameAndShowsTheirCurrentClanTag(string displayName, string scoreTag, string expectedTag, string expectedName)
	{
		// Arrange.
		_userServiceMock!.GetWotbPlayerNameFromDisplayName(displayName).Returns(UserService.ParseDisplayName(displayName));
		IDiscordMember winner = Member(10, displayName);
		_guildMock!.GetAllMembersAsync().Returns([winner]);
		WeeklyEventItem item = new(1500, "Winner", "https://replay", WeeklyEventType.Most_damage, scoreTag);

		// Act.
		bool asked = await _service!.WeHaveAWinner(_guildMock, item, "Tiger I");

		// Assert.
		Assert.IsTrue(asked);
		await winner.Received(1).SendMessageAsync(Arg.Is<string>(s => s.StartsWith("Hoi " + expectedName + "! ")));
		await _generalChannelMock!.Received(1).SendMessageAsync(Arg.Is<IDiscordEmbed>(e => e.Description.Contains("**" + expectedName + "**")));
		await _botNotificationsChannelMock!.Received(1).SendMessageAsync(Arg.Is<IDiscordEmbed>(e => e.Description.StartsWith("Winnaar: **" + expectedName + "**")));
		_botStateMock!.Received(1).WeeklyEventWinner = Arg.Is<WeeklyEventWinner>(w => w.PlayerName == "Winner" && w.ClanTag == expectedTag);
	}

	[TestMethod]
	public async Task AnnounceNewWeeklyEventAsync_ShowsTheClanTagOfTheWinner_WhenItIsKnown()
	{
		// Act.
		await _service!.AnnounceNewWeeklyEventAsync(_guildMock!, "WZ-120", WeeklyEventChoice.Winner, "Player_one", "NLBE2");

		// Assert.
		await _generalChannelMock!.Received(1).SendMessageAsync(Arg.Is<IDiscordEmbed>(e => e.Description.Contains(@"**\[NLBE2\] Player\_one** heeft deze tank gekozen")));
		await _botNotificationsChannelMock!.Received(1).SendMessageAsync(Arg.Is<IDiscordEmbed>(e => e.Description.StartsWith(@"**\[NLBE2\] Player\_one** heeft de **WZ-120** gekozen.")));
	}

	private async Task<WotInspectorBattle> SetupCountingBattle(int damage, int exp, int roomType = 1, int existingDamage = 0)
	{
		IDiscordMessage message = WeeklyEventMessage("Tiger I", existingDamage);
		_weeklyEventChannelMock!.GetMessagesAsync(1).Returns([message]);
		await _service!.ReadWeeklyEvent(_guildMock!);
		_vehiclesRepositoryMock!.GetByIdAsync(5).Returns(new WotbVehicle() { TankId = 5, Name = "Tiger I" });
		return new WotInspectorBattle()
		{
			Id = "battle",
			PlayerName = "Winner",
			DetailsUrl = "https://replay",
			VehicleDescr = 5,
			DamageMade = damage,
			ExpBase = exp,
			RoomType = roomType,
			BattleStartTime = _service.WeeklyEvent!.StartDate.AddHours(1)
		};
	}

	private void SetupVehicles(params WotbVehicle[] vehicles)
	{
		Dictionary<string, WotbVehicle> all = [];
		foreach (WotbVehicle vehicle in vehicles)
		{
			all[vehicle.TankId.ToString()] = vehicle;
		}

		_vehiclesRepositoryMock!.GetAllAsync().Returns(all);
	}

	private static WotbVehicle Vehicle(long id, string name, int tier, bool isPremium = false)
	{
		return new WotbVehicle { TankId = id, Name = name, Tier = tier, IsPremium = isPremium };
	}

	private static IDiscordMember Member(ulong id, string displayName)
	{
		IDiscordMember member = Substitute.For<IDiscordMember>();
		member.Id.Returns(id);
		member.DisplayName.Returns(displayName);
		member.Username.Returns(displayName);
		return member;
	}

	private static IDiscordMessage WeeklyEventMessage(string tank, int existingDamage = 0)
	{
		List<WeeklyEventItem> items = [];
		foreach (WeeklyEventType type in Enum.GetValues<WeeklyEventType>())
		{
			items.Add(new WeeklyEventItem(type));
		}

		WeeklyEvent weeklyEvent = new(tank, items);

		if (existingDamage > 0)
		{
			weeklyEvent.UpdateTopDamage(existingDamage, "Player1", "https://replay/1");
		}

		IDiscordEmbed embed = weeklyEvent.GenerateEmbed();
		IDiscordMessage message = Substitute.For<IDiscordMessage>();
		message.Embeds.Returns([embed]);
		message.CreationTimestamp.Returns(DateTimeOffset.Now);
		return message;
	}

	private void VerifyLogged(LogLevel level, string text)
	{
		_loggerMock!.Received(1).Log(
			level,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains(text)),
			null,
			Arg.Any<Func<object, Exception?, string>>());
	}

	private static TankCard Card(string name)
	{
		return new TankCard(name, "https://tank.example/page", "https://tank.example/image.webp", "Details of " + name);
	}
}
