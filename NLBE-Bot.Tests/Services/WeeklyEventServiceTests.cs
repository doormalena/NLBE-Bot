namespace NLBE_Bot.Tests.Services;

using DSharpPlus.Exceptions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NLBE_Bot.Configuration;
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
	private const ulong BotTestChannelId = 1;
	private const ulong GeneralChannelId = 2;
	private const ulong WeeklyEventChannelId = 3;

	private IUserService? _userServiceMock;
	private IBotState? _botStateMock;
	private ILogger<WeeklyEventService>? _loggerMock;
	private IVehiclesRepository? _vehiclesRepositoryMock;
	private IDiscordGuild? _guildMock;
	private IDiscordChannel? _botTestChannelMock;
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
		IOptions<BotOptions> options = Options.Create(new BotOptions()
		{
			ChannelIds = new()
			{
				BotTest = BotTestChannelId,
				General = GeneralChannelId,
				WeeklyEvent = WeeklyEventChannelId
			}
		});

		_botTestChannelMock = Substitute.For<IDiscordChannel>();
		_generalChannelMock = Substitute.For<IDiscordChannel>();
		_weeklyEventChannelMock = Substitute.For<IDiscordChannel>();
		_guildMock = Substitute.For<IDiscordGuild>();
		_guildMock.GetChannel(BotTestChannelId).Returns(_botTestChannelMock);
		_guildMock.GetChannel(GeneralChannelId).Returns(_generalChannelMock);
		_guildMock.GetChannel(WeeklyEventChannelId).Returns(_weeklyEventChannelMock);

		_service = new WeeklyEventService(_userServiceMock, _botStateMock, _loggerMock, options, _vehiclesRepositoryMock);
	}

	[TestMethod]
	public async Task WeHaveAWinner_SendsPrivateMessageAndAnnouncesWinner_WhenWinnerIsServerMember()
	{
		// Arrange.
		IDiscordMember winner = Member(10, "Winner");
		IDiscordMember other = Member(11, "Someone else");
		_guildMock!.GetAllMembersAsync().Returns([other, winner]);
		WeeklyEventItem item = new(1500, "Winner", "https://replay", WeeklyEventType.Most_damage);

		// Act.
		await _service!.WeHaveAWinner(_guildMock, item, "Tiger I");

		// Assert.
		await winner.Received(1).SendMessageAsync(Arg.Is<string>(s => s.Contains("**Tiger I**") && s.Contains("**1500**")));
		await _generalChannelMock!.Received(1).SendMessageAsync(Arg.Is<string>(s => s.Contains("**Winner**")));
		await _botTestChannelMock!.Received(1).SendMessageAsync("Weekly event winnaar gevonden!");
		_botStateMock!.Received(1).WeeklyEventWinner = Arg.Is<WeeklyEventWinner>(w => w.UserId == 10);
		VerifyLogged(LogLevel.Information, "Weekly event winner Winner found; private message asking for the next tank sent: True.");
	}

	[TestMethod]
	public async Task WeHaveAWinner_ReportsInBotTestChannelWithoutWarning_WhenThereWereNoParticipants()
	{
		// Arrange.
		IDiscordMember other = Member(11, "Someone else");
		_guildMock!.GetAllMembersAsync().Returns([other]);
		WeeklyEventItem item = new(WeeklyEventType.Most_damage);

		// Act.
		await _service!.WeHaveAWinner(_guildMock, item, "Tiger I");

		// Assert.
		await _generalChannelMock!.Received(1).SendMessageAsync(Arg.Is<string>(s => s.Contains("__niemand__")));
		await _botTestChannelMock!.Received(1).SendMessageAsync(Arg.Is<string>(s => s.Contains("handmatig")));
		VerifyLogged(LogLevel.Information, "Weekly event finished without participants.");
		_loggerMock!.DidNotReceive().Log(LogLevel.Warning, Arg.Any<EventId>(), Arg.Any<object>(), Arg.Any<Exception?>(), Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task WeHaveAWinner_ReportsInBotTestChannelAndLogsWarning_WhenNoMemberMatches()
	{
		// Arrange.
		IDiscordMember other = Member(11, "Someone else");
		_guildMock!.GetAllMembersAsync().Returns([other]);
		WeeklyEventItem item = new(1500, "Winner", "https://replay", WeeklyEventType.Most_damage);

		// Act.
		await _service!.WeHaveAWinner(_guildMock, item, "Tiger I");

		// Assert.
		await _generalChannelMock!.DidNotReceiveWithAnyArgs().SendMessageAsync(default(string)!);
		await _botTestChannelMock!.Received(1).SendMessageAsync(Arg.Is<string>(s => s.Contains("handmatig")));
		VerifyLogged(LogLevel.Warning, "No server member matches weekly event winner Winner");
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
	public async Task WeHaveAWinner_StillAnnouncesWinner_WhenPrivateMessageFails()
	{
		// Arrange.
		IDiscordMember winner = Member(10, "Winner");
		winner.SendMessageAsync(Arg.Any<string>()).ThrowsAsync(new InvalidOperationException("DMs closed"));
		_guildMock!.GetAllMembersAsync().Returns([winner]);
		WeeklyEventItem item = new(1500, "Winner", "https://replay", WeeklyEventType.Most_damage);

		// Act.
		await _service!.WeHaveAWinner(_guildMock, item, "Tiger I");

		// Assert.
		await _generalChannelMock!.Received(1).SendMessageAsync(Arg.Is<string>(s => s.Contains("**Winner**")));
		_loggerMock!.Received(1).Log(LogLevel.Error, Arg.Any<EventId>(), Arg.Is<object>(o => o!.ToString()!.Contains("Could not send the private message")), Arg.Any<InvalidOperationException>(), Arg.Any<Func<object, Exception?, string>>());
		VerifyLogged(LogLevel.Information, "Weekly event winner Winner found; private message asking for the next tank sent: False.");
	}

	[TestMethod]
	public async Task WeHaveAWinner_DoesNothing_WhenGeneralChannelIsMissing()
	{
		// Arrange.
		_guildMock!.GetChannel(GeneralChannelId).Returns((IDiscordChannel?) null);
		WeeklyEventItem item = new(1500, "Winner", "https://replay", WeeklyEventType.Most_damage);

		// Act.
		await _service!.WeHaveAWinner(_guildMock, item, "Tiger I");

		// Assert.
		await _guildMock.DidNotReceive().GetAllMembersAsync();
		await _botTestChannelMock!.DidNotReceiveWithAnyArgs().SendMessageAsync(default(string)!);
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
	public async Task CreateNewWeeklyEvent_PostsEventWithAllCategories()
	{
		// Act.
		await _service!.CreateNewWeeklyEvent("Tiger I", _weeklyEventChannelMock!);

		// Assert.
		await _weeklyEventChannelMock!.Received(1).SendMessageAsync(Arg.Is<IDiscordEmbed>(e => e.Title == "Tiger I" && e.Fields.Count == Enum.GetValues<WeeklyEventType>().Length));
		VerifyLogged(LogLevel.Information, "New weekly event with tank Tiger I posted");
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
	public async Task GetStringForWeeklyEvent_CongratulatesOnTheCategory_WhenOneBestScoreIsBeaten()
	{
		// Arrange.
		WotInspectorBattle battle = await SetupCountingBattle(damage: 2500, exp: 0);

		// Act.
		string result = await _service!.GetStringForWeeklyEvent(_guildMock!, battle);

		// Assert.
		Assert.AreEqual("Proficiat, je hebt de beste score voor `most damage` van het wekelijkse event." + Environment.NewLine, result);
	}

	[TestMethod]
	public async Task GetStringForWeeklyEvent_ListsTheCategories_WhenSeveralBestScoresAreBeaten()
	{
		// Arrange.
		WotInspectorBattle battle = await SetupCountingBattle(damage: 2500, exp: 900);

		// Act.
		string result = await _service!.GetStringForWeeklyEvent(_guildMock!, battle);

		// Assert.
		Assert.AreEqual("Proficiat, je hebt de beste score voor meerdere onderdelen van het wekelijkse event:\n• Most damage\n• Most exp\n" + Environment.NewLine, result);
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

	private async Task<WotInspectorBattle> SetupCountingBattle(int damage, int exp, int roomType = 1)
	{
		IDiscordMessage message = WeeklyEventMessage("Tiger I");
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

	private static IDiscordMember Member(ulong id, string displayName)
	{
		IDiscordMember member = Substitute.For<IDiscordMember>();
		member.Id.Returns(id);
		member.DisplayName.Returns(displayName);
		member.Username.Returns(displayName);
		return member;
	}

	private static IDiscordMessage WeeklyEventMessage(string tank)
	{
		List<WeeklyEventItem> items = [];
		foreach (WeeklyEventType type in Enum.GetValues<WeeklyEventType>())
		{
			items.Add(new WeeklyEventItem(type));
		}

		IDiscordEmbed embed = new WeeklyEvent(tank, items).GenerateEmbed();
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
}
