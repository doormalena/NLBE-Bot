namespace NLBE_Bot.Tests.EventHandlers;

using DSharpPlus;
using DSharpPlus.AsyncEvents;
using DSharpPlus.EventArgs;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NLBE_Bot.Configuration;
using NLBE_Bot.EventHandlers;
using NLBE_Bot.Helpers;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Models;
using NLBE_Bot.Services;
using NSubstitute;
using System.Globalization;
using WorldOfTanksBlitzApi.Interfaces;
using WorldOfTanksBlitzApi.Models;

[TestClass]
public class MessageEventHandlerTests
{
	private IDiscordClient _discordClientMock = null!;
	private ILogger<MessageEventHandler> _loggerMock = null!;
	private IOptions<BotOptions> _options = null!;
	private IVehiclesRepository _vehiclesRepositoryMock = null!;
	private IUserService _userServiceMock = null!;
	private IDiscordMessageUtils _discordMessageUtilsMock = null!;
	private IWeeklyEventService _weeklyEventServiceMock = null!;
	private IMapService _mapServiceMock = null!;
	private IReplayService _replayServiceMock = null!;
	private ITournamentService _tournamentServiceMock = null!;
	private IHallOfFameService _hallOfFameServiceMock = null!;
	private IMessageService _messageServiceMock = null!;
	private IDiscordGuild _guildMock = null!;
	private MessageEventHandler _handler = null!;

	private IDiscordChannel _rulesChannelMock = null!;
	private IDiscordChannel _generalChannelMock = null!;
	private IDiscordChannel _tournamentSignUpChannelMock = null!;
	private IDiscordChannel _replayChannelMock = null!;
	private IClanRoleRequestService _clanRoleRequestServiceMock = null!;

	#region TestInitialize

	[TestInitialize]
	public void Setup()
	{
		BotOptions botOptions = new()
		{
			ChannelIds = new()
			{
				Rules = 999UL,
				General = 888UL,
				TournamentSignUp = 777UL,
				WeeklyEvent = 666UL,
				MasteryReplays = 555UL,
				ReplayResults = 444UL,
				BotNotifications = 333UL
			},
			RoleIds = new()
			{
				MustReadRules = 111UL,
				Members = 222UL,
				Nlbe = 333UL,
				Nlbe2 = 334UL,
				Noob = 335UL
			},
			Features = new()
			{
				Tournaments = true,
				WeeklyEvent = true
			},
			BotUserId = 4242UL,
			ServerId = 12345
		};

		_options = Options.Create(botOptions);

		_rulesChannelMock = Substitute.For<IDiscordChannel>();
		_rulesChannelMock.Id.Returns(botOptions.ChannelIds.Rules);

		_generalChannelMock = Substitute.For<IDiscordChannel>();
		_generalChannelMock.Id.Returns(botOptions.ChannelIds.General);

		_replayChannelMock = Substitute.For<IDiscordChannel>();
		_replayChannelMock.Id.Returns(botOptions.ChannelIds.ReplayResults);

		_tournamentSignUpChannelMock = Substitute.For<IDiscordChannel>();
		_tournamentSignUpChannelMock.Id.Returns(botOptions.ChannelIds.TournamentSignUp);

		_guildMock = Substitute.For<IDiscordGuild>();
		_guildMock.Id.Returns(botOptions.ServerId);

		_guildMock.GetChannel(botOptions.ChannelIds.Rules).Returns(_rulesChannelMock);
		_guildMock.GetChannel(botOptions.ChannelIds.General).Returns(_generalChannelMock);
		_guildMock.GetChannel(botOptions.ChannelIds.TournamentSignUp).Returns(_tournamentSignUpChannelMock);
		_guildMock.GetChannel(botOptions.ChannelIds.ReplayResults).Returns(_replayChannelMock);

		_discordClientMock = Substitute.For<IDiscordClient>();
		_discordClientMock.GetGuildAsync(botOptions.ServerId).Returns(Task.FromResult(_guildMock));

		_loggerMock = Substitute.For<ILogger<MessageEventHandler>>();
		_vehiclesRepositoryMock = Substitute.For<IVehiclesRepository>();
		_userServiceMock = Substitute.For<IUserService>();
		_discordMessageUtilsMock = Substitute.For<IDiscordMessageUtils>();
		_weeklyEventServiceMock = Substitute.For<IWeeklyEventService>();
		_mapServiceMock = Substitute.For<IMapService>();
		_replayServiceMock = Substitute.For<IReplayService>();
		_clanRoleRequestServiceMock = Substitute.For<IClanRoleRequestService>();
		_replayServiceMock.GetReplayCard(default!, default!).ReturnsForAnyArgs(_ => new EmbedOptions());
		_tournamentServiceMock = Substitute.For<ITournamentService>();
		_hallOfFameServiceMock = Substitute.For<IHallOfFameService>();
		_messageServiceMock = Substitute.For<IMessageService>();

		_handler = new MessageEventHandler(
			_options,
			_loggerMock,
			new BotServices(_messageServiceMock, _userServiceMock, Substitute.For<IClanService>(), _mapServiceMock, _tournamentServiceMock, _hallOfFameServiceMock, _weeklyEventServiceMock),
			_vehiclesRepositoryMock,
			_discordMessageUtilsMock,
			_replayServiceMock,
			_clanRoleRequestServiceMock
		);
	}

	#endregion

	[TestMethod]
	public void Constructor_Throws_WhenTheServicesAreMissing()
	{
		// Act.
		ArgumentNullException exception = Assert.ThrowsExactly<ArgumentNullException>(() => new MessageEventHandler(_options, _loggerMock, null!, _vehiclesRepositoryMock, _discordMessageUtilsMock, _replayServiceMock, _clanRoleRequestServiceMock));

		// Assert.
		Assert.AreEqual("services", exception.ParamName);
	}

	#region Register

	[TestMethod]
	public void Register_RegistersAllEvents()
	{
		// Act.
		_handler.Register(_discordClientMock, Substitute.For<IBotState>());

		// Assert.
		_discordClientMock.Received(1).MessageCreated += Arg.Any<AsyncEventHandler<DiscordClient, MessageCreateEventArgs>>();
		_discordClientMock.Received(1).MessageDeleted += Arg.Any<AsyncEventHandler<DiscordClient, MessageDeleteEventArgs>>();
		_discordClientMock.Received(1).MessageReactionAdded += Arg.Any<AsyncEventHandler<DiscordClient, MessageReactionAddEventArgs>>();
		_discordClientMock.Received(1).MessageReactionRemoved += Arg.Any<AsyncEventHandler<DiscordClient, MessageReactionRemoveEventArgs>>();
	}

	#endregion

	#region HandleMessageCreated

	[TestMethod]
	[DataRow(false, DisplayName = "NLBE")]
	[DataRow(true, DisplayName = "NLBE2")]
	public async Task HandleMessageCreated_ProcessesMasteryReplay_CallsHallOfFame(bool nlbe2)
	{
		// Arrange
		_handler.Register(_discordClientMock, Substitute.For<IBotState>());

		IDiscordChannel weeklyEventChannel = Substitute.For<IDiscordChannel>();
		weeklyEventChannel.Id.Returns(_options.Value.ChannelIds.WeeklyEvent);
		IDiscordChannel masteryChannel = Substitute.For<IDiscordChannel>();
		masteryChannel.Id.Returns(_options.Value.ChannelIds.MasteryReplays);
		IDiscordChannel replayChannel = Substitute.For<IDiscordChannel>();
		replayChannel.Id.Returns(_options.Value.ChannelIds.ReplayResults);
		IDiscordChannel botNotificationsChannel = Substitute.For<IDiscordChannel>();
		botNotificationsChannel.Id.Returns(_options.Value.ChannelIds.BotNotifications);

		_guildMock.GetChannel(_options.Value.ChannelIds.WeeklyEvent).Returns(weeklyEventChannel);
		_guildMock.GetChannel(_options.Value.ChannelIds.MasteryReplays).Returns(masteryChannel);
		_guildMock.GetChannel(_options.Value.ChannelIds.ReplayResults).Returns(replayChannel);
		_guildMock.GetChannel(_options.Value.ChannelIds.BotNotifications).Returns(botNotificationsChannel);

		IDiscordUser author = Substitute.For<IDiscordUser>();
		author.IsBot.Returns(false);
		author.Id.Returns(123UL);

		IDiscordChannel channel = masteryChannel;

		IDiscordAttachment replayAttachment = Substitute.For<IDiscordAttachment>();
		replayAttachment.FileName.Returns("battle.wotbreplay");

		IDiscordMessage message = Substitute.For<IDiscordMessage>();
		message.Attachments.Returns([replayAttachment]);

		IDiscordRole memberRole = CreateRole(nlbe2 ? _options.Value.RoleIds.Nlbe2 : _options.Value.RoleIds.Nlbe);
		IDiscordMember member = Substitute.For<IDiscordMember>();
		member.Roles.Returns([memberRole]);
		_guildMock.GetMemberAsync(author.Id).Returns(member);
		// Like the wrappers, the guild returns a different object for the same role.
		IDiscordRole guildNlbeRole = CreateRole(_options.Value.RoleIds.Nlbe);
		IDiscordRole guildNlbe2Role = CreateRole(_options.Value.RoleIds.Nlbe2);
		_guildMock.GetRole(_options.Value.RoleIds.Nlbe).Returns(guildNlbeRole);
		_guildMock.GetRole(_options.Value.RoleIds.Nlbe2).Returns(guildNlbe2Role);

		// Act
		await _handler.HandleMessageCreated(_guildMock, channel, message, author);

		// Assert
		await _hallOfFameServiceMock.Received(1).ProcessUpload(_guildMock, channel, message, member);
	}

	[TestMethod]
	public async Task HandleMessageCreated_IgnoresTheReplay_WhenPostedInTheBotNotificationsChannel()
	{
		// Arrange.
		_handler.Register(_discordClientMock, Substitute.For<IBotState>());
		IDiscordChannel masteryChannel = Substitute.For<IDiscordChannel>();
		masteryChannel.Id.Returns(_options.Value.ChannelIds.MasteryReplays);
		IDiscordChannel replayChannel = Substitute.For<IDiscordChannel>();
		replayChannel.Id.Returns(_options.Value.ChannelIds.ReplayResults);
		IDiscordChannel botNotificationsChannel = Substitute.For<IDiscordChannel>();
		botNotificationsChannel.Id.Returns(_options.Value.ChannelIds.BotNotifications);
		_guildMock.GetChannel(_options.Value.ChannelIds.MasteryReplays).Returns(masteryChannel);
		_guildMock.GetChannel(_options.Value.ChannelIds.ReplayResults).Returns(replayChannel);
		IDiscordUser author = Substitute.For<IDiscordUser>();
		author.Id.Returns(123UL);
		IDiscordAttachment replayAttachment = Substitute.For<IDiscordAttachment>();
		replayAttachment.FileName.Returns("battle.wotbreplay");
		IDiscordMessage message = Substitute.For<IDiscordMessage>();
		message.Attachments.Returns([replayAttachment]);

		// Act.
		await _handler.HandleMessageCreated(_guildMock, botNotificationsChannel, message, author);

		// Assert.
		await _guildMock.DidNotReceive().GetMemberAsync(author.Id);
		await _replayServiceMock.DidNotReceiveWithAnyArgs().GetReplayInfo(default!, default!, default!);
		await _hallOfFameServiceMock.DidNotReceiveWithAnyArgs().ProcessUpload(default!, default!, default!, default!);
	}

	[TestMethod]
	public async Task HandleMessageCreated_ProcessesReplayResults_CallsReplayAndEmbed()
	{
		// Arrange
		_handler.Register(_discordClientMock, Substitute.For<IBotState>());

		IDiscordChannel weeklyEventChannel = Substitute.For<IDiscordChannel>();
		weeklyEventChannel.Id.Returns(_options.Value.ChannelIds.WeeklyEvent);
		IDiscordChannel masteryChannel = Substitute.For<IDiscordChannel>();
		masteryChannel.Id.Returns(_options.Value.ChannelIds.MasteryReplays);
		IDiscordChannel replayChannel = Substitute.For<IDiscordChannel>();
		replayChannel.Id.Returns(_options.Value.ChannelIds.ReplayResults);
		IDiscordChannel botNotificationsChannel = Substitute.For<IDiscordChannel>();
		botNotificationsChannel.Id.Returns(_options.Value.ChannelIds.BotNotifications);

		_guildMock.GetChannel(_options.Value.ChannelIds.WeeklyEvent).Returns(weeklyEventChannel);
		_guildMock.GetChannel(_options.Value.ChannelIds.MasteryReplays).Returns(masteryChannel);
		_guildMock.GetChannel(_options.Value.ChannelIds.ReplayResults).Returns(replayChannel);
		_guildMock.GetChannel(_options.Value.ChannelIds.BotNotifications).Returns(botNotificationsChannel);

		IDiscordUser author = Substitute.For<IDiscordUser>();
		author.IsBot.Returns(false);
		author.Id.Returns(123UL);

		IDiscordChannel channel = replayChannel;

		IDiscordAttachment replayAttachment = Substitute.For<IDiscordAttachment>();
		replayAttachment.FileName.Returns("battle.wotbreplay");

		IDiscordMessage message = Substitute.For<IDiscordMessage>();
		message.Attachments.Returns([replayAttachment]);

		IDiscordMember member = Substitute.For<IDiscordMember>();
		member.Roles.Returns([]);
		_guildMock.GetMemberAsync(author.Id).Returns(member);

		WotInspectorBattle battle = new();
		_replayServiceMock.GetReplayInfo(Arg.Any<string>(), ReplaySource.OfFile(replayAttachment), Arg.Any<IDiscordMember>()).Returns(battle);
		_replayServiceMock.GetReplayCard(_guildMock, battle).Returns(new EmbedOptions { Description = "desc" });

		// Act
		await _handler.HandleMessageCreated(_guildMock, channel, message, author);

		// Assert
		await _messageServiceMock.Received(1).ConfirmCommandExecuting(message);
		await _replayServiceMock.Received(1).GetReplayInfo(Arg.Any<string>(), ReplaySource.OfFile(replayAttachment), Arg.Any<IDiscordMember>());
		await _messageServiceMock.Received(1).CreateEmbed(
			channel,
			Arg.Is<EmbedOptions>(e => e!.IsForReplay && e.Description == "desc"),
			message);
		await _messageServiceMock.Received(1).ConfirmCommandExecuted(message);
	}

	[TestMethod]
	public async Task HandleMessageCreated_ReplayResults_UsesVehicleRepository()
	{
		// Arrange
		_handler.Register(_discordClientMock, Substitute.For<IBotState>());
		IDiscordUser author = Substitute.For<IDiscordUser>();
		author.IsBot.Returns(false);
		author.Id.Returns(123UL);

		IDiscordMember member = Substitute.For<IDiscordMember>();
		member.Roles.Returns([]);
		_guildMock.GetMemberAsync(author.Id).Returns(member);

		IDiscordAttachment attachment = Substitute.For<IDiscordAttachment>();
		attachment.FileName.Returns("battle.wotbreplay");

		IDiscordMessage msg = Substitute.For<IDiscordMessage>();
		msg.Attachments.Returns([attachment]);

		WotInspectorBattle battle = new()
		{
			VehicleDescr = 777 // tank ID
		};

		_replayServiceMock.GetReplayInfo(Arg.Any<string>(), ReplaySource.OfFile(attachment), Arg.Any<IDiscordMember>()).Returns(battle);

		_vehiclesRepositoryMock.GetByIdAsync(777)
			.Returns(new WotbVehicle { TankId = 777, Name = "IS-7" });

		_replayServiceMock.GetReplayCard(_guildMock, battle)
			.Returns(new EmbedOptions { Description = "Replay description with IS-7" });

		// Act
		await _handler.HandleMessageCreated(_guildMock, _replayChannelMock, msg, author);

		// Assert
		await _messageServiceMock.Received(1).CreateEmbed(
			_replayChannelMock,
			Arg.Is<EmbedOptions>(e => e!.Description.Contains("IS-7")),
			msg);
	}

	[TestMethod]
	public async Task HandleDirectMessage_WeeklyEventDM_SelectsExactTank_AndCreatesNewEvent()
	{
		// Arrange
		IBotState botState = Substitute.For<IBotState>();
		botState.WeeklyEventWinner = new WeeklyEventWinner
		{
			UserId = 123,
			LastEventDate = DateTime.UnixEpoch
		};
		_handler.Register(_discordClientMock, botState);

		IDiscordChannel dmChannel = Substitute.For<IDiscordChannel>();
		dmChannel.IsPrivate.Returns(true);

		IDiscordMessage msg = Substitute.For<IDiscordMessage>();
		msg.Author.IsBot.Returns(false);
		msg.Author.Id.Returns(123UL);
		msg.CreationTimestamp.Returns(DateTimeOffset.UtcNow);
		msg.Content.Returns("Panther");

		Dictionary<string, WotbVehicle> vehicles = new()
		{
			{ "101", new WotbVehicle { TankId = 101, Name = "Panther" } },
			{ "102", new WotbVehicle { TankId = 102, Name = "Panzer" } }
		};
		_vehiclesRepositoryMock.GetAllAsync().Returns(vehicles);

		IDiscordChannel? weeklyEventChannel = _guildMock!.GetChannel(_options.Value.ChannelIds.WeeklyEvent);

		// Act
		await _handler.HandleDirectMessage(_discordClientMock, dmChannel, msg, msg.Author);

		// Assert
		await _weeklyEventServiceMock.Received(1)
			.CreateNewWeeklyEvent("Panther", weeklyEventChannel!);
	}

	[TestMethod]
	public async Task HandleDirectMessage_WeeklyEventDM_MatchesTankWithoutRegardToCase()
	{
		// Arrange
		(IBotState botState, IDiscordChannel dmChannel, IDiscordMessage msg, IDiscordChannel weeklyEventChannel, _) = ArrangeWinnerChoice(" panther ");

		// Act
		await _handler.HandleDirectMessage(_discordClientMock, dmChannel, msg, msg.Author);

		// Assert
		await _weeklyEventServiceMock.Received(1).CreateNewWeeklyEvent("Panther", weeklyEventChannel);
		await dmChannel.Received(1).SendMessageAsync(Arg.Is<string>(s => s!.Contains("**Panther**")));
		Assert.IsNull(botState.WeeklyEventWinner);
	}

	[TestMethod]
	public async Task HandleDirectMessage_WeeklyEventDM_StartsTheEventWithTheNameOfTheTank_WhenAnAliasIsGiven()
	{
		// Arrange
		(_, IDiscordChannel dmChannel, IDiscordMessage msg, IDiscordChannel weeklyEventChannel, _) = ArrangeWinnerChoice("Obj. 140");
		_vehiclesRepositoryMock.GetAllAsync().Returns(new Dictionary<string, WotbVehicle>
		{
			{ "16897", new WotbVehicle { TankId = 16897, Name = "Object 140", Aliases = ["Obj. 140"] } }
		});

		// Act
		await _handler.HandleDirectMessage(_discordClientMock, dmChannel, msg, msg.Author);

		// Assert
		await _weeklyEventServiceMock.Received(1).CreateNewWeeklyEvent("Object 140", weeklyEventChannel);
	}

	[TestMethod]
	public async Task HandleDirectMessage_WeeklyEventDM_ListsTheTanks_WhenTheNameIsAmbiguous()
	{
		// Arrange
		(_, IDiscordChannel dmChannel, IDiscordMessage msg, _, _) = ArrangeWinnerChoice("Chi-Ha");
		_vehiclesRepositoryMock.GetAllAsync().Returns(new Dictionary<string, WotbVehicle>
		{
			{ "2145", new WotbVehicle { TankId = 2145, Name = "Type 97 Chi-Ha", Aliases = ["Chi-Ha"] } },
			{ "4401", new WotbVehicle { TankId = 4401, Name = "Type 2597 Chi-Ha", Aliases = ["Chi-Ha"] } }
		});

		// Act
		await _handler.HandleDirectMessage(_discordClientMock, dmChannel, msg, msg.Author);

		// Assert
		await dmChannel.Received(1).SendMessageAsync(Arg.Is<string>(s => s!.Contains("Type 97 Chi-Ha") && s.Contains("Type 2597 Chi-Ha")));
		await _weeklyEventServiceMock.DidNotReceiveWithAnyArgs().CreateNewWeeklyEvent(default!, default!);
	}

	[TestMethod]
	public async Task HandleDirectMessage_WeeklyEventDM_ListsTheTank_WhenAPartOfItsAliasIsGiven()
	{
		// Arrange
		(_, IDiscordChannel dmChannel, IDiscordMessage msg, _, _) = ArrangeWinnerChoice("Obj. 1");
		_vehiclesRepositoryMock.GetAllAsync().Returns(new Dictionary<string, WotbVehicle>
		{
			{ "16897", new WotbVehicle { TankId = 16897, Name = "Object 140", Aliases = ["Obj. 140"] } }
		});

		// Act
		await _handler.HandleDirectMessage(_discordClientMock, dmChannel, msg, msg.Author);

		// Assert
		await dmChannel.Received(1).SendMessageAsync(Arg.Is<string>(s => s!.Contains("Object 140")));
	}

	[TestMethod]
	public async Task HandleDirectMessage_WeeklyEventDM_AsksForAnotherTank_WhenTheTankWasUsedRecently()
	{
		// Arrange
		(IBotState botState, IDiscordChannel dmChannel, IDiscordMessage msg, IDiscordChannel weeklyEventChannel, _) = ArrangeWinnerChoice("Panther");
		_weeklyEventServiceMock.IsRecentWeeklyEventTankAsync(Arg.Is<WotbVehicle>(vehicle => vehicle!.Name == "Panther"), weeklyEventChannel).Returns(true);

		// Act
		await _handler.HandleDirectMessage(_discordClientMock, dmChannel, msg, msg.Author);

		// Assert
		await dmChannel.Received(1).SendMessageAsync(Arg.Is<string>(s => s!.Contains("al aan de beurt") && s.Contains("andere tank")));
		await _weeklyEventServiceMock.DidNotReceiveWithAnyArgs().CreateNewWeeklyEvent(default!, default!);
		Assert.IsNotNull(botState.WeeklyEventWinner);
	}

	[TestMethod]
	[DataRow(false, "Winner", DisplayName = "Chosen by the winner")]
	[DataRow(true, "Moderator", DisplayName = "Chosen by a moderator who took over")]
	public async Task HandleDirectMessage_WeeklyEventDM_AnnouncesTheNewEventInGeneral_WhenTheEventWasPosted(bool askedByModerator, string choiceName)
	{
		// Arrange
		(IBotState botState, IDiscordChannel dmChannel, IDiscordMessage msg, _, _) = ArrangeWinnerChoice("Panther");
		botState.WeeklyEventWinner!.AskedByModerator = askedByModerator;

		// Act
		await _handler.HandleDirectMessage(_discordClientMock, dmChannel, msg, msg.Author);

		// Assert
		await _weeklyEventServiceMock.Received(1).AnnounceNewWeeklyEventAsync(_guildMock!, "Panther", Enum.Parse<WeeklyEventChoice>(choiceName), "PlayerOne", "NLBE");
	}

	[TestMethod]
	public async Task HandleDirectMessage_WeeklyEventDM_DoesNotAnnounceTheEvent_WhenTheEventCannotBePosted()
	{
		// Arrange
		(_, IDiscordChannel dmChannel, IDiscordMessage msg, IDiscordChannel weeklyEventChannel, _) = ArrangeWinnerChoice("Panther");
		_weeklyEventServiceMock.CreateNewWeeklyEvent("Panther", weeklyEventChannel).Returns(false);

		// Act
		await _handler.HandleDirectMessage(_discordClientMock, dmChannel, msg, msg.Author);

		// Assert
		await _weeklyEventServiceMock.DidNotReceiveWithAnyArgs().AnnounceNewWeeklyEventAsync(default!, default!, default, default);
	}

	[TestMethod]
	public async Task HandleDirectMessage_WeeklyEventDM_TellsWinnerAndBotNotifications_WhenTheEventCannotBePosted()
	{
		// Arrange
		(IBotState botState, IDiscordChannel dmChannel, IDiscordMessage msg, IDiscordChannel weeklyEventChannel, IDiscordChannel botNotificationsChannel) = ArrangeWinnerChoice("Panther");
		_weeklyEventServiceMock.CreateNewWeeklyEvent("Panther", weeklyEventChannel).Returns(false);

		// Act
		await _handler.HandleDirectMessage(_discordClientMock, dmChannel, msg, msg.Author);

		// Assert
		await dmChannel.Received(1).SendMessageAsync(Arg.Is<string>(s => s!.Contains("niet gelukt") && s.Contains("moderator")));
		await botNotificationsChannel.Received(1).SendMessageAsync(Arg.Is<IDiscordEmbed>(e => e.Title == "⚠️ Wekelijks event niet geplaatst: Panther" &&
																					 e.Description.Contains("gekozen door **\\[NLBE\\] PlayerOne**") &&
																					 e.Description.Contains(Constants.Prefix + "weekly Panther") &&
																					 e.Inner.Color.Value.Value == MessageStyle.WarningColor.Value));
		await _weeklyEventServiceMock.DidNotReceiveWithAnyArgs().AnnounceNewWeeklyEventAsync(default!, default!, default, default);
		_loggerMock.Received(1).Log(LogLevel.Error, Arg.Any<EventId>(), Arg.Any<object>(), null, Arg.Any<Func<object, Exception?, string>>());
		Assert.IsNull(botState.WeeklyEventWinner);
	}

	[TestMethod]
	[DataRow("[TAG] Player_One", @"\[TAG\] Player\_One", DisplayName = "On the server")]
	[DataRow(null, @"Onbekend lid \(123\)", DisplayName = "No longer on the server")]
	public async Task HandleDirectMessage_WeeklyEventDM_NamesTheMemberInBotNotifications_WhenTheWinnersNameWasNotSaved(string? displayName, string expectedName)
	{
		// Arrange
		(IBotState botState, IDiscordChannel dmChannel, IDiscordMessage msg, IDiscordChannel weeklyEventChannel, IDiscordChannel botNotificationsChannel) = ArrangeWinnerChoice("Panther");
		botState.WeeklyEventWinner!.PlayerName = null;
		msg.Author.Username.Returns("discord_user");
		IDiscordMember? member = displayName == null ? null : Substitute.For<IDiscordMember>();
		member?.DisplayName.Returns(displayName);
		_guildMock!.GetMemberAsync(123).Returns(member);
		_weeklyEventServiceMock.CreateNewWeeklyEvent("Panther", weeklyEventChannel).Returns(false);

		// Act
		await _handler.HandleDirectMessage(_discordClientMock, dmChannel, msg, msg.Author);

		// Assert
		await botNotificationsChannel.Received(1).SendMessageAsync(Arg.Is<IDiscordEmbed>(e => e.Description.Contains("gekozen door **" + expectedName + "**")));
	}

	[TestMethod]
	public async Task HandleDirectMessage_WeeklyEventDM_AnnouncesTheChosenTank_WithTheWinnersInGameName()
	{
		// Arrange
		(IBotState botState, IDiscordChannel dmChannel, IDiscordMessage msg, IDiscordChannel weeklyEventChannel, _) = ArrangeWinnerChoice("Panther");

		// Act
		await _handler.HandleDirectMessage(_discordClientMock, dmChannel, msg, msg.Author);

		// Assert
		await dmChannel.Received(1).SendMessageAsync(Arg.Is<string>(s => s!.StartsWith("Top keuze!") && s.Contains("**Panther**")));
		await _weeklyEventServiceMock.Received(1).CreateNewWeeklyEvent("Panther", weeklyEventChannel);
		await _weeklyEventServiceMock.Received(1).AnnounceNewWeeklyEventAsync(_guildMock!, "Panther", WeeklyEventChoice.Winner, "PlayerOne", "NLBE");
		Assert.IsNull(botState.WeeklyEventWinner);
	}

	[TestMethod]
	public async Task HandleDirectMessage_WeeklyEventDM_StillTellsWinner_WhenTheEventCannotBePostedAndBotNotificationsIsMissing()
	{
		// Arrange
		(_, IDiscordChannel dmChannel, IDiscordMessage msg, IDiscordChannel weeklyEventChannel, _) = ArrangeWinnerChoice("Panther");
		_weeklyEventServiceMock.CreateNewWeeklyEvent("Panther", weeklyEventChannel).Returns(false);
		_guildMock!.GetChannel(_options.Value.ChannelIds.BotNotifications).Returns((IDiscordChannel?) null);

		// Act
		await _handler.HandleDirectMessage(_discordClientMock, dmChannel, msg, msg.Author);

		// Assert
		await dmChannel.Received(1).SendMessageAsync(Arg.Is<string>(s => s!.Contains("niet gelukt")));
	}

	private (IBotState BotState, IDiscordChannel DmChannel, IDiscordMessage Message, IDiscordChannel WeeklyEventChannel, IDiscordChannel BotNotificationsChannel) ArrangeWinnerChoice(string content)
	{
		IBotState botState = Substitute.For<IBotState>();
		botState.WeeklyEventWinner = new WeeklyEventWinner
		{
			UserId = 123,
			LastEventDate = DateTime.UnixEpoch,
			PlayerName = "PlayerOne",
			ClanTag = "NLBE"
		};
		_handler.Register(_discordClientMock, botState);

		IDiscordChannel dmChannel = Substitute.For<IDiscordChannel>();
		dmChannel.IsPrivate.Returns(true);

		IDiscordMessage msg = Substitute.For<IDiscordMessage>();
		msg.Author.IsBot.Returns(false);
		msg.Author.Id.Returns(123UL);
		msg.CreationTimestamp.Returns(DateTimeOffset.UtcNow);
		msg.Content.Returns(content);

		_vehiclesRepositoryMock.GetAllAsync().Returns(new Dictionary<string, WotbVehicle>
		{
			{ "101", new WotbVehicle { TankId = 101, Name = "Panther" } },
			{ "102", new WotbVehicle { TankId = 102, Name = "Panzer" } }
		});

		IDiscordChannel weeklyEventChannel = _guildMock!.GetChannel(_options.Value.ChannelIds.WeeklyEvent)!;
		IDiscordChannel botNotificationsChannel = _guildMock.GetChannel(_options.Value.ChannelIds.BotNotifications)!;
		_weeklyEventServiceMock.CreateNewWeeklyEvent(Arg.Any<string>(), Arg.Any<IDiscordChannel>()).Returns(true);

		return (botState, dmChannel, msg, weeklyEventChannel, botNotificationsChannel);
	}
	[TestMethod]
	public async Task HandleDirectMessage_WeeklyEventDM_TooManyMatches_ShowsWarning()
	{
		// Arrange
		IBotState botState = Substitute.For<IBotState>();
		botState.WeeklyEventWinner = new WeeklyEventWinner
		{
			UserId = 123,
			LastEventDate = DateTime.UnixEpoch
		};
		_handler.Register(_discordClientMock, botState);

		IDiscordChannel dmChannel = Substitute.For<IDiscordChannel>();
		dmChannel.IsPrivate.Returns(true);

		IDiscordMessage msg = Substitute.For<IDiscordMessage>();
		msg.Author.IsBot.Returns(false);
		msg.Author.Id.Returns(123UL);
		msg.CreationTimestamp.Returns(DateTimeOffset.UtcNow);
		msg.Content.Returns("Pan");

		Dictionary<string, WotbVehicle> vehicles = [];
		for (int i = 0; i < 30; i++)
		{
			vehicles.Add(i.ToString(), new WotbVehicle { Name = "Panther" });
		}

		_vehiclesRepositoryMock.GetAllAsync().Returns(vehicles);

		// Act
		await _handler.HandleDirectMessage(_discordClientMock, dmChannel, msg, msg.Author);

		// Assert
		await dmChannel.Received(1).SendMessageAsync(
			Arg.Is<string>(s => s!.Contains("te veel tanks")));
	}

	[TestMethod]
	public async Task HandleDirectMessage_WeeklyEventDM_NoMatches_ShowsNotFound()
	{
		// Arrange
		IBotState botState = Substitute.For<IBotState>();
		botState.WeeklyEventWinner = new WeeklyEventWinner
		{
			UserId = 123,
			LastEventDate = DateTime.UnixEpoch
		};
		_handler.Register(_discordClientMock, botState);

		IDiscordChannel dmChannel = Substitute.For<IDiscordChannel>();
		dmChannel.IsPrivate.Returns(true);

		IDiscordMessage msg = Substitute.For<IDiscordMessage>();
		msg.Author.IsBot.Returns(false);
		msg.Author.Id.Returns(123UL);
		msg.CreationTimestamp.Returns(DateTimeOffset.UtcNow);
		msg.Content.Returns("UnknownTank");
		_vehiclesRepositoryMock.GetAllAsync().Returns([]);

		// Act
		await _handler.HandleDirectMessage(_discordClientMock, dmChannel, msg, msg.Author);

		// Assert
		await dmChannel.Received(1).SendMessageAsync(
			Arg.Is<string>(s => s!.Contains("Ik kan geen tank vinden")));
	}

	[TestMethod]
	public async Task HandleDirectMessage_WeeklyEventDM_MultipleMatches_ShowsList()
	{
		// Arrange
		IBotState botState = Substitute.For<IBotState>();
		botState.WeeklyEventWinner = new WeeklyEventWinner
		{
			UserId = 123,
			LastEventDate = DateTime.UnixEpoch
		};
		_handler.Register(_discordClientMock, botState);

		IDiscordChannel dmChannel = Substitute.For<IDiscordChannel>();
		dmChannel.IsPrivate.Returns(true);

		IDiscordMessage msg = Substitute.For<IDiscordMessage>();
		msg.Author.IsBot.Returns(false);
		msg.Author.Id.Returns(123UL);
		msg.CreationTimestamp.Returns(DateTimeOffset.UtcNow);
		msg.Content.Returns("Pan");

		_vehiclesRepositoryMock.GetAllAsync().Returns(new Dictionary<string, WotbVehicle>
		{
			{ "101", new WotbVehicle { TankId = 101, Name = "Panther" } },
			{ "102", new WotbVehicle { TankId = 102, Name = "Panzer" } }
		});

		// Act
		await _handler.HandleDirectMessage(_discordClientMock, dmChannel, msg, msg.Author);

		// Assert
		await dmChannel.Received(2).SendMessageAsync(Arg.Any<string>());
	}

	[TestMethod]
	public async Task HandleDirectMessage_IgnoresTankChoice_WhenAuthorIsNotTheWinner()
	{
		// Arrange
		IBotState botState = Substitute.For<IBotState>();
		botState.WeeklyEventWinner = new WeeklyEventWinner
		{
			UserId = 123,
			LastEventDate = DateTime.UnixEpoch
		};
		_handler.Register(_discordClientMock, botState);

		IDiscordChannel dmChannel = Substitute.For<IDiscordChannel>();
		dmChannel.IsPrivate.Returns(true);

		IDiscordMessage msg = Substitute.For<IDiscordMessage>();
		msg.Author.IsBot.Returns(false);
		msg.Author.Id.Returns(456UL);
		msg.CreationTimestamp.Returns(DateTimeOffset.UtcNow);
		msg.Content.Returns("Panther");

		// Act
		await _handler.HandleDirectMessage(_discordClientMock, dmChannel, msg, msg.Author);

		// Assert
		await _vehiclesRepositoryMock.DidNotReceive().GetAllAsync();
		await _weeklyEventServiceMock.DidNotReceive().CreateNewWeeklyEvent(Arg.Any<string>(), Arg.Any<IDiscordChannel>());
	}

	[TestMethod]
	public async Task HandleDirectMessage_LogsError_WhenGuildCannotBeLoaded()
	{
		// Arrange
		_handler.Register(_discordClientMock, Substitute.For<IBotState>());
		Exception exception = new("guild failed");
		_discordClientMock.GetGuildAsync(_options.Value.ServerId).Returns(Task.FromException<IDiscordGuild>(exception));

		IDiscordUser author = Substitute.For<IDiscordUser>();
		author.Username.Returns("user");

		// Act
		await _handler.HandleDirectMessage(_discordClientMock, Substitute.For<IDiscordChannel>(), Substitute.For<IDiscordMessage>(), author);

		// Assert
		_loggerMock.Received(1).Log(
			LogLevel.Error,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains("Direct message from user not handled")),
			exception,
			Arg.Any<Func<object, Exception?, string>>());
	}

	#endregion

	#region HandleMessageDeleted

	[TestMethod]
	public async Task HandleMessageDeleted_DeletesLogMessage_WhenTournamentChannel()
	{
		// Arrange
		_handler.Register(_discordClientMock, Substitute.For<IBotState>());

		IDiscordChannel tournamentChannel = Substitute.For<IDiscordChannel>();
		tournamentChannel.Id.Returns(_options.Value.ChannelIds.TournamentSignUp);
		IDiscordChannel tournamentLogChannel = Substitute.For<IDiscordChannel>();

		_guildMock.GetChannel(_options.Value.ChannelIds.TournamentSignUp).Returns(tournamentChannel);
		_guildMock.GetChannel(_options.Value.ChannelIds.TournamentLog).Returns(tournamentLogChannel);

		DateTime now = DateTime.Now;
		IDiscordMessage deletedMessage = Substitute.For<IDiscordMessage>();
		deletedMessage.Timestamp.Returns(new DateTimeOffset(now));

		IDiscordMessage logMsg = Substitute.For<IDiscordMessage>();
		logMsg.Content.Returns($"{now.ToString("dd-MM-yyyy HH:mm:ss", new CultureInfo("nl-NL"))}|rest");
		logMsg.DeleteAsync().Returns(Task.CompletedTask);

		tournamentLogChannel.GetMessagesAsync(100).Returns([logMsg]);

		// Act
		await _handler.HandleMessageDeleted(deletedMessage, _guildMock, tournamentChannel);

		// Assert
		await logMsg.Received(1).DeleteAsync();
	}

	#endregion

	#region HandleMessageReactionAdded

	[TestMethod]
	public async Task HandleMessageReactionAdded_TournamentSignUp_CallsGenerateLogMessage()
	{
		// Arrange
		_handler.Register(_discordClientMock, Substitute.For<IBotState>());

		IDiscordChannel tournamentChannel = Substitute.For<IDiscordChannel>();
		tournamentChannel.Id.Returns(_options.Value.ChannelIds.TournamentSignUp);
		IDiscordChannel rulesChannel = Substitute.For<IDiscordChannel>();
		rulesChannel.Id.Returns(_options.Value.ChannelIds.Rules);
		IDiscordChannel generalChannel = Substitute.For<IDiscordChannel>();
		generalChannel.Id.Returns(_options.Value.ChannelIds.General);
		IDiscordRole membersRole = Substitute.For<IDiscordRole>();

		_guildMock.GetChannel(_options.Value.ChannelIds.TournamentSignUp).Returns(tournamentChannel);
		_guildMock.GetChannel(_options.Value.ChannelIds.Rules).Returns(rulesChannel);
		_guildMock.GetChannel(_options.Value.ChannelIds.General).Returns(generalChannel);
		_guildMock.GetRole(_options.Value.RoleIds.Members).Returns(membersRole);

		IDiscordMessage message = Substitute.For<IDiscordMessage>();
		IDiscordUser user = Substitute.For<IDiscordUser>();
		user.IsBot.Returns(false);
		user.Id.Returns(123UL);

		IDiscordEmoji emoji = Substitute.For<IDiscordEmoji>();
		emoji.Name.Returns("ok");
		_discordMessageUtilsMock.GetDiscordEmoji("ok").Returns(emoji);

		// Act
		await _handler.HandleMessageReactionAdded(message, _guildMock, tournamentChannel, user, emoji);

		// Assert
		await _tournamentServiceMock.Received(1).GenerateLogMessage(
			Arg.Any<IDiscordMessage>(),
			tournamentChannel,
			user.Id,
			Arg.Any<string>());
	}

	[TestMethod]
	public async Task HandleMessageReactionAdded_NonRulesEmoji_DeletesReactionsFromNonBotUsers()
	{
		// Arrange
		_handler.Register(_discordClientMock, Substitute.For<IBotState>());

		IDiscordChannel tournamentChannel = Substitute.For<IDiscordChannel>();
		tournamentChannel.Id.Returns(_options.Value.ChannelIds.TournamentSignUp);
		IDiscordChannel rulesChannel = Substitute.For<IDiscordChannel>();
		rulesChannel.Id.Returns(_options.Value.ChannelIds.Rules);
		IDiscordChannel generalChannel = Substitute.For<IDiscordChannel>();
		generalChannel.Id.Returns(_options.Value.ChannelIds.General);
		IDiscordRole membersRole = Substitute.For<IDiscordRole>();

		_guildMock.GetChannel(_options.Value.ChannelIds.TournamentSignUp).Returns(tournamentChannel);
		_guildMock.GetChannel(_options.Value.ChannelIds.Rules).Returns(rulesChannel);
		_guildMock.GetChannel(_options.Value.ChannelIds.General).Returns(generalChannel);
		_guildMock.GetRole(_options.Value.RoleIds.Members).Returns(membersRole);

		IDiscordMessage message = Substitute.For<IDiscordMessage>();
		IDiscordUser user = Substitute.For<IDiscordUser>();
		user.IsBot.Returns(false);

		IDiscordEmoji emoji = Substitute.For<IDiscordEmoji>();
		emoji.GetDiscordName().Returns(":other:");

		IDiscordUser reactingUser = Substitute.For<IDiscordUser>();
		reactingUser.IsBot.Returns(false);
		message.GetReactionsAsync(emoji).Returns([reactingUser]);

		// Act
		await _handler.HandleMessageReactionAdded(message, _guildMock, rulesChannel, user, emoji);

		// Assert
		await message.Received(1).DeleteReactionAsync(emoji, reactingUser);
	}

	#endregion

	#region Clan role requests

	[TestMethod]
	[DataRow(false)]
	[DataRow(true)] // Reactions of other bots are removed too.
	public async Task HandleMessageReactionAdded_HandlesTheAnswer_InTheDeputiesChannel(bool userIsBot)
	{
		// Arrange.
		_handler.Register(_discordClientMock, Substitute.For<IBotState>());
		(IDiscordChannel channel, IDiscordMessage message, IDiscordUser user) = ArrangeDeputiesReaction(userIsBot);
		IDiscordEmoji emoji = Substitute.For<IDiscordEmoji>();

		// Act.
		await _handler.HandleMessageReactionAdded(message, _guildMock, channel, user, emoji);

		// Assert.
		await _clanRoleRequestServiceMock.Received(1).HandleReactionAddedAsync(_guildMock, 77, user, emoji);
	}

	[TestMethod]
	public async Task HandleMessageReactionRemoved_ChecksTheRequest_InTheDeputiesChannel()
	{
		// Arrange.
		_handler.Register(_discordClientMock, Substitute.For<IBotState>());
		(IDiscordChannel channel, IDiscordMessage message, IDiscordUser user) = ArrangeDeputiesReaction(false);

		// Act.
		await _handler.HandleMessageReactionRemoved(message, _guildMock, channel, user, Substitute.For<IDiscordEmoji>());

		// Assert.
		await _clanRoleRequestServiceMock.Received(1).HandleReactionRemovedAsync(_guildMock, 77);
	}

	[TestMethod]
	public async Task HandleMessageReaction_IgnoresClanRoleRequests_InAnotherChannel()
	{
		// Arrange.
		_handler.Register(_discordClientMock, Substitute.For<IBotState>());
		(IDiscordChannel channel, IDiscordMessage message, IDiscordUser user) = ArrangeDeputiesReaction(false);
		channel.Id.Returns(778UL);

		// Act.
		await _handler.HandleMessageReactionAdded(message, _guildMock, channel, user, Substitute.For<IDiscordEmoji>());
		await _handler.HandleMessageReactionRemoved(message, _guildMock, channel, user, Substitute.For<IDiscordEmoji>());

		// Assert.
		await _clanRoleRequestServiceMock.DidNotReceiveWithAnyArgs().HandleReactionAddedAsync(default!, default, default!, default!);
		await _clanRoleRequestServiceMock.DidNotReceiveWithAnyArgs().HandleReactionRemovedAsync(default!, default);
	}

	[TestMethod]
	[DataRow(false, 1)]
	[DataRow(true, 0)]
	public async Task CatchUpClanRoleAnswers_HandlesTheMissedAnswers_UnlessEventsAreIgnored(bool ignoreEvents, int expected)
	{
		// Arrange.
		IBotState botState = Substitute.For<IBotState>();
		botState.IgnoreEvents.Returns(ignoreEvents);
		_handler.Register(_discordClientMock, botState);

		// Act.
		await _handler.CatchUpClanRoleAnswers(_guildMock);

		// Assert.
		await _clanRoleRequestServiceMock.Received(expected).CatchUpAnswersAsync(_guildMock);
	}

	private (IDiscordChannel Channel, IDiscordMessage Message, IDiscordUser User) ArrangeDeputiesReaction(bool userIsBot)
	{
		_options.Value.ChannelIds.Deputies = 777UL;
		IDiscordChannel channel = Substitute.For<IDiscordChannel>();
		channel.Id.Returns(777UL);
		IDiscordMessage message = Substitute.For<IDiscordMessage>();
		message.Id.Returns(77UL);
		IDiscordUser user = Substitute.For<IDiscordUser>();
		user.IsBot.Returns(userIsBot);
		return (channel, message, user);
	}

	#endregion

	#region HandleMessageReactionRemoved

	[TestMethod]
	public async Task HandleMessageReactionRemoved_DoesNotReAdd_WhenUsersRemain()
	{
		// Arrange
		_handler.Register(_discordClientMock, Substitute.For<IBotState>());

		IDiscordChannel tournamentChannel = Substitute.For<IDiscordChannel>();
		tournamentChannel.Id.Returns(_options.Value.ChannelIds.TournamentSignUp);
		IDiscordChannel tournamentLogChannel = Substitute.For<IDiscordChannel>();

		_guildMock.GetChannel(_options.Value.ChannelIds.TournamentSignUp).Returns(tournamentChannel);
		_guildMock.GetChannel(_options.Value.ChannelIds.TournamentLog).Returns(tournamentLogChannel);

		IDiscordEmoji emoji = Substitute.For<IDiscordEmoji>();
		IDiscordMessage msg = Substitute.For<IDiscordMessage>();
		msg.Id.Returns(123UL);

		IDiscordMessage messageTmp = Substitute.For<IDiscordMessage>();
		IDiscordUser botUser = Substitute.For<IDiscordUser>();
		botUser.Id.Returns(_options.Value.BotUserId);
		messageTmp.Author.Returns(botUser);
		_tournamentSignUpChannelMock.GetMessageAsync(msg.Id).Returns(messageTmp);

		IDiscordUser remainingUser = Substitute.For<IDiscordUser>();
		msg.GetReactionsAsync(emoji).Returns([remainingUser]);

		tournamentLogChannel.GetMessagesAsync(100).Returns([]);

		IDiscordUser user = Substitute.For<IDiscordUser>();
		user.Id.Returns(999UL);

		// Act
		await _handler.HandleMessageReactionRemoved(msg, _guildMock, tournamentChannel, user, emoji);

		// Assert
		await msg.DidNotReceive().CreateReactionAsync(emoji);
	}

	[TestMethod]
	public async Task HandleMessageReactionRemoved_ReAddsTheReaction_WhenNoUsersRemain()
	{
		// Arrange.
		(IDiscordChannel _, IDiscordChannel tournamentLogChannel, IDiscordMessage message, IDiscordEmoji emoji, IDiscordUser user) = SetupSignUpReactionRemoval(_options.Value.BotUserId);
		message.GetReactionsAsync(emoji).Returns([]);
		tournamentLogChannel.GetMessagesAsync(100).Returns([]);

		// Act.
		await _handler.HandleMessageReactionRemoved(message, _guildMock, _tournamentSignUpChannelMock, user, emoji);

		// Assert.
		await message.Received(1).CreateReactionAsync(emoji);
	}

	[TestMethod]
	public async Task HandleMessageReactionRemoved_LeavesTheLogAlone_WhenSomeoneElsePostedTheSignUpMessage()
	{
		// Arrange.
		(IDiscordChannel _, IDiscordChannel tournamentLogChannel, IDiscordMessage message, IDiscordEmoji emoji, IDiscordUser user) = SetupSignUpReactionRemoval(5UL);

		// Act.
		await _handler.HandleMessageReactionRemoved(message, _guildMock, _tournamentSignUpChannelMock, user, emoji);

		// Assert.
		await tournamentLogChannel.DidNotReceive().GetMessagesAsync(Arg.Any<int>());
		await message.DidNotReceive().CreateReactionAsync(emoji);
	}

	[TestMethod]
	public async Task HandleMessageReactionRemoved_KeepsTheLogEntry_WhenItBelongsToAnotherMemberOrNobodyIsFound()
	{
		// Arrange.
		(IDiscordChannel _, IDiscordChannel tournamentLogChannel, IDiscordMessage message, IDiscordEmoji emoji, IDiscordUser user) = SetupSignUpReactionRemoval(_options.Value.BotUserId);
		message.GetReactionsAsync(emoji).Returns([Substitute.For<IDiscordUser>()]);
		message.CreationTimestamp.Returns(new DateTimeOffset(2026, 5, 1, 20, 0, 0, TimeSpan.Zero));
		IDiscordMessage logMessage = Substitute.For<IDiscordMessage>();
		logMessage.Content.Returns("Teams|Bob|:eight:|Org|1");
		DateTime key = message.CreationTimestamp.LocalDateTime;
		_discordMessageUtilsMock.SortMessages(Arg.Any<IReadOnlyList<IDiscordMessage>>()).Returns(new Dictionary<DateTime, List<IDiscordMessage>> { [key] = [logMessage] });
		_discordMessageUtilsMock.GetEmojiAsString(Arg.Any<string>()).Returns(call => call.Arg<string>());
		IDiscordMember member = Substitute.For<IDiscordMember>();
		member.DisplayName.Returns("Alice");
		_userServiceMock.GetDiscordMember(_guildMock, user.Id).Returns(member, (IDiscordMember?) null);
		emoji.Name.Returns(":eight:");

		// Act.
		await _handler.HandleMessageReactionRemoved(message, _guildMock, _tournamentSignUpChannelMock, user, emoji);
		await _handler.HandleMessageReactionRemoved(message, _guildMock, _tournamentSignUpChannelMock, user, emoji);

		// Assert.
		await _userServiceMock.Received(2).GetDiscordMember(_guildMock, user.Id);
		_loggerMock.DidNotReceive().Log(LogLevel.Error, Arg.Any<EventId>(), Arg.Any<object>(), Arg.Any<Exception?>(), Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task HandleMessageReactionRemoved_LogsErrorAndContinues_WhenALogEntryCannotBeRead()
	{
		// Arrange.
		(IDiscordChannel _, IDiscordChannel tournamentLogChannel, IDiscordMessage message, IDiscordEmoji emoji, IDiscordUser user) = SetupSignUpReactionRemoval(_options.Value.BotUserId);
		message.GetReactionsAsync(emoji).Returns([Substitute.For<IDiscordUser>()]);
		message.CreationTimestamp.Returns(new DateTimeOffset(2026, 5, 1, 20, 0, 0, TimeSpan.Zero));
		IDiscordMessage logMessage = Substitute.For<IDiscordMessage>();
		logMessage.Content.Returns(_ => throw new InvalidOperationException("Unreadable."));
		_discordMessageUtilsMock.SortMessages(Arg.Any<IReadOnlyList<IDiscordMessage>>()).Returns(new Dictionary<DateTime, List<IDiscordMessage>> { [new DateTimeOffset(2026, 5, 1, 20, 0, 0, TimeSpan.Zero).LocalDateTime] = [logMessage] });
		IDiscordMember member = Substitute.For<IDiscordMember>();
		_userServiceMock.GetDiscordMember(_guildMock, user.Id).Returns(member);
		emoji.Name.Returns(":eight:");

		// Act.
		await _handler.HandleMessageReactionRemoved(message, _guildMock, _tournamentSignUpChannelMock, user, emoji);

		// Assert.
		_loggerMock.Received(1).Log(LogLevel.Error, Arg.Any<EventId>(), Arg.Any<object>(), Arg.Any<InvalidOperationException>(), Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task HandleMessageReactionAdded_DoesNothing_WhenTheTournamentChannelIsMissing()
	{
		// Arrange.
		_handler.Register(_discordClientMock, Substitute.For<IBotState>());
		_guildMock.GetChannel(_options.Value.ChannelIds.TournamentSignUp).Returns((IDiscordChannel?) null);
		IDiscordMessage message = Substitute.For<IDiscordMessage>();
		IDiscordUser user = Substitute.For<IDiscordUser>();
		IDiscordEmoji emoji = Substitute.For<IDiscordEmoji>();

		// Act.
		await _handler.HandleMessageReactionAdded(message, _guildMock, _tournamentSignUpChannelMock, user, emoji);

		// Assert.
		await _tournamentServiceMock.DidNotReceiveWithAnyArgs().GenerateLogMessage(default!, default!, default, default!);
	}

	[TestMethod]
	public async Task HandleMessageReactionAdded_IgnoresChannelsOtherThanTheRulesChannel()
	{
		// Arrange.
		_handler.Register(_discordClientMock, Substitute.For<IBotState>());
		IDiscordChannel otherChannel = Substitute.For<IDiscordChannel>();
		otherChannel.Id.Returns(123UL);
		IDiscordRole membersRole = Substitute.For<IDiscordRole>();
		_guildMock.GetRole(_options.Value.RoleIds.Members).Returns(membersRole);
		IDiscordMessage message = Substitute.For<IDiscordMessage>();
		IDiscordUser user = Substitute.For<IDiscordUser>();
		IDiscordEmoji emoji = Substitute.For<IDiscordEmoji>();
		emoji.GetDiscordName().Returns(":ok:");

		// Act.
		await _handler.HandleMessageReactionAdded(message, _guildMock, otherChannel, user, emoji);

		// Assert.
		await message.DidNotReceiveWithAnyArgs().GetReactionsAsync(default!);
		await message.DidNotReceiveWithAnyArgs().DeleteReactionAsync(default!, default!);
	}

	private (IDiscordChannel SignUpChannel, IDiscordChannel TournamentLogChannel, IDiscordMessage Message, IDiscordEmoji Emoji, IDiscordUser User) SetupSignUpReactionRemoval(ulong signUpAuthorId)
	{
		_handler.Register(_discordClientMock, Substitute.For<IBotState>());
		IDiscordChannel tournamentLogChannel = Substitute.For<IDiscordChannel>();
		_guildMock.GetChannel(_options.Value.ChannelIds.TournamentLog).Returns(tournamentLogChannel);
		IDiscordMessage message = Substitute.For<IDiscordMessage>();
		message.Id.Returns(123UL);
		IDiscordMessage signUpMessage = Substitute.For<IDiscordMessage>();
		IDiscordUser author = Substitute.For<IDiscordUser>();
		author.Id.Returns(signUpAuthorId);
		signUpMessage.Author.Returns(author);
		_tournamentSignUpChannelMock.GetMessageAsync(message.Id).Returns(signUpMessage);
		IDiscordEmoji emoji = Substitute.For<IDiscordEmoji>();
		IDiscordUser user = Substitute.For<IDiscordUser>();
		user.Id.Returns(999UL);
		return (_tournamentSignUpChannelMock, tournamentLogChannel, message, emoji, user);
	}

	[TestMethod]
	public async Task HandleMessageReactionRemoved_IgnoresNonTournamentChannel()
	{
		// Arrange
		_handler.Register(_discordClientMock, Substitute.For<IBotState>());

		IDiscordChannel tournamentChannel = Substitute.For<IDiscordChannel>();
		tournamentChannel.Id.Returns(_options.Value.ChannelIds.TournamentSignUp);
		IDiscordChannel tournamentLogChannel = Substitute.For<IDiscordChannel>();

		_guildMock.GetChannel(_options.Value.ChannelIds.TournamentSignUp).Returns(tournamentChannel);
		_guildMock.GetChannel(_options.Value.ChannelIds.TournamentLog).Returns(tournamentLogChannel);

		IDiscordEmoji emoji = Substitute.For<IDiscordEmoji>();
		IDiscordMessage msg = Substitute.For<IDiscordMessage>();
		IDiscordChannel otherChannel = Substitute.For<IDiscordChannel>();
		otherChannel.Id.Returns(123UL);

		IDiscordUser user = Substitute.For<IDiscordUser>();

		// Act
		await _handler.HandleMessageReactionRemoved(msg, _guildMock, otherChannel, user, emoji);

		// Assert
		await msg.DidNotReceive().CreateReactionAsync(emoji);
	}

	#endregion

	#region Features

	[TestMethod]
	public async Task HandleMessageReactionAdded_AcceptsRules_WhenTournamentChannelIsMissing()
	{
		// Arrange
		_guildMock.GetChannel(_options.Value.ChannelIds.TournamentSignUp).Returns((IDiscordChannel?) null);
		RulesAcceptance rules = ArrangeRulesAcceptance("Player", new WotbPlayerNameInfo(string.Empty, "Player"));
		_userServiceMock.GetExpectedNicknameAsync("Player").Returns("[TAG] Player");

		// Act
		await _handler.HandleMessageReactionAdded(rules.Message, _guildMock, _rulesChannelMock, rules.User, rules.Emoji);

		// Assert
		await rules.Member.Received(1).RevokeRoleAsync(rules.MustReadRulesRole);
		await rules.Member.Received(1).GrantRoleAsync(rules.MembersRole);
		await _userServiceMock.Received(1).ChangeMemberNickname(rules.Member, "[TAG] Player");
	}

	[TestMethod]
	[DataRow("[NLBE] Player", "[NLBE]")]
	[DataRow("[] Player", "[]")]
	public async Task HandleMessageReactionAdded_KeepsNickname_WhenItHasClanTag(string nickname, string clanTag)
	{
		// Arrange
		RulesAcceptance rules = ArrangeRulesAcceptance(nickname, new WotbPlayerNameInfo(clanTag, "Player"));

		// Act
		await _handler.HandleMessageReactionAdded(rules.Message, _guildMock, _rulesChannelMock, rules.User, rules.Emoji);

		// Assert
		await rules.Member.Received(1).GrantRoleAsync(rules.MembersRole);
		await _userServiceMock.DidNotReceiveWithAnyArgs().GetExpectedNicknameAsync(default!);
		await _userServiceMock.DidNotReceiveWithAnyArgs().ChangeMemberNickname(default!, default!);
	}

	[TestMethod]
	public async Task HandleMessageReactionAdded_KeepsNickname_WhenNoWotbPlayerMatches()
	{
		// Arrange
		RulesAcceptance rules = ArrangeRulesAcceptance("Unknown", new WotbPlayerNameInfo(string.Empty, "Unknown"));
		_userServiceMock.GetExpectedNicknameAsync("Unknown").Returns((string?) null);

		// Act
		await _handler.HandleMessageReactionAdded(rules.Message, _guildMock, _rulesChannelMock, rules.User, rules.Emoji);

		// Assert
		await rules.Member.Received(1).GrantRoleAsync(rules.MembersRole);
		await _userServiceMock.DidNotReceiveWithAnyArgs().ChangeMemberNickname(default!, default!);
		_loggerMock.Received(1).Log(
			LogLevel.Information,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o.ToString()!.Contains("matches no WoTB player")),
			null,
			Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task HandleMessageReactionAdded_LogsWarning_WhenNicknameChangeIsNotAllowed()
	{
		// Arrange
		RulesAcceptance rules = ArrangeRulesAcceptance("Player", new WotbPlayerNameInfo(string.Empty, "Player"));
		_userServiceMock.GetExpectedNicknameAsync("Player").Returns("[] Player");
		UnauthorizedAccessException ex = new();
		_userServiceMock.ChangeMemberNickname(rules.Member, "[] Player").Returns<bool>(_ => throw ex);

		// Act
		await _handler.HandleMessageReactionAdded(rules.Message, _guildMock, _rulesChannelMock, rules.User, rules.Emoji);

		// Assert
		await rules.Member.Received(1).GrantRoleAsync(rules.MembersRole);
		_loggerMock.Received(1).Log(
			LogLevel.Error,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o.ToString()!.Contains("Not allowed to change the nickname")),
			ex,
			Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task HandleMessageReactionAdded_WelcomesMemberByMention_WhenRulesAccepted()
	{
		// Arrange.
		RulesAcceptance rules = ArrangeRulesAcceptance("[] Player", new WotbPlayerNameInfo("[]", "Player"));
		rules.Member.Mention.Returns("<@123>");

		// Act.
		await _handler.HandleMessageReactionAdded(rules.Message, _guildMock, _rulesChannelMock, Substitute.For<IDiscordUser>(), rules.Emoji);

		// Assert.
		await _generalChannelMock.Received(1).SendMessageAsync("<@123>", EmbedArg.Contains(MessageSeverity.Information, "Welkom"));
	}

	[TestMethod]
	public async Task HandleMessageReactionAdded_SaysInGeneralThatADeputyChecksTheClanRole_WhenTheDeputiesWereAsked()
	{
		// Arrange.
		RulesAcceptance rules = ArrangeRulesAcceptance("[] Player", new WotbPlayerNameInfo("[]", "Player"));
		rules.Member.Mention.Returns("<@123>");
		_clanRoleRequestServiceMock.RequestClanRoleAsync(_guildMock, rules.Member).Returns(true);

		// Act.
		await _handler.HandleMessageReactionAdded(rules.Message, _guildMock, _rulesChannelMock, rules.User, rules.Emoji);

		// Assert.
		await rules.Member.Received(1).GrantRoleAsync(rules.MembersRole);
		await _generalChannelMock.Received(1).SendMessageAsync("<@123>", EmbedArg.Is(MessageSeverity.Information,
			"Welkom op de NLBE discord server. Good luck, have fun!\n\nDe clanrol van dit lid wordt nog gecontroleerd door een deputy."));
	}

	[TestMethod]
	public async Task HandleMessageReactionAdded_OnlyWelcomesInGeneral_WhenTheDeputiesWereNotAsked()
	{
		// Arrange.
		RulesAcceptance rules = ArrangeRulesAcceptance("[] Player", new WotbPlayerNameInfo("[]", "Player"));
		rules.Member.Mention.Returns("<@123>");
		_clanRoleRequestServiceMock.RequestClanRoleAsync(_guildMock, rules.Member).Returns(false);

		// Act.
		await _handler.HandleMessageReactionAdded(rules.Message, _guildMock, _rulesChannelMock, rules.User, rules.Emoji);

		// Assert.
		await _clanRoleRequestServiceMock.Received(1).RequestClanRoleAsync(_guildMock, rules.Member);
		await rules.Member.Received(1).GrantRoleAsync(rules.MembersRole);
		await _generalChannelMock.Received(1).SendMessageAsync("<@123>", EmbedArg.Is(MessageSeverity.Information, "Welkom op de NLBE discord server. Good luck, have fun!"));
	}

	[TestMethod]
	public async Task HandleMessageReactionAdded_DoesNotWelcomeAgain_WhenAlreadyMember()
	{
		// Arrange.
		RulesAcceptance rules = ArrangeRulesAcceptance("[] Player", new WotbPlayerNameInfo("[]", "Player"));
		IDiscordRole existingMembersRole = Substitute.For<IDiscordRole>();
		existingMembersRole.Id.Returns(_options.Value.RoleIds.Members);
		rules.Member.Roles.Returns([existingMembersRole]);

		// Act.
		await _handler.HandleMessageReactionAdded(rules.Message, _guildMock, _rulesChannelMock, rules.User, rules.Emoji);

		// Assert.
		await rules.Message.Received(1).DeleteReactionAsync(rules.Emoji, rules.User);
		await rules.Member.DidNotReceiveWithAnyArgs().GrantRoleAsync(default!);
		await _generalChannelMock.DidNotReceiveWithAnyArgs().SendMessageAsync(default!, default!);
		await _clanRoleRequestServiceMock.DidNotReceiveWithAnyArgs().RequestClanRoleAsync(default!, default!);
		_loggerMock.Received(1).Log(
			LogLevel.Information,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o.ToString()!.Contains("already a member; not welcomed again")),
			null,
			Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task HandleMessageReactionAdded_DoesNotMakeAMember_WhileStillRegistering()
	{
		// Arrange.
		RulesAcceptance rules = ArrangeRulesAcceptance("Player", new WotbPlayerNameInfo(string.Empty, "Player"));
		IDiscordRole noobRole = Substitute.For<IDiscordRole>();
		noobRole.Id.Returns(_options.Value.RoleIds.Noob);
		rules.Member.Roles.Returns([noobRole]);

		// Act.
		await _handler.HandleMessageReactionAdded(rules.Message, _guildMock, _rulesChannelMock, rules.User, rules.Emoji);

		// Assert.
		await rules.Message.Received(1).DeleteReactionAsync(rules.Emoji, rules.User);
		await rules.Member.DidNotReceiveWithAnyArgs().GrantRoleAsync(default!);
		await _generalChannelMock.DidNotReceiveWithAnyArgs().SendMessageAsync(default!, default!);
		_loggerMock.Received(1).Log(
			LogLevel.Information,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o.ToString()!.Contains("accepted the rules while still registering")),
			null,
			Arg.Any<Func<object, Exception?, string>>());
	}

	#region CatchUpRulesAcceptances / CatchUpUploads / CatchUpTournamentSignUps

	private static readonly DateTimeOffset CatchUpStarted = new(2026, 12, 13, 20, 0, 0, TimeSpan.Zero);

	[TestMethod]
	public async Task CatchUpRulesAcceptances_AcceptsTheRules_WhenTheReactionWasMissed()
	{
		// Arrange.
		RulesAcceptance rules = ArrangeRulesAcceptance("[] Player", new WotbPlayerNameInfo("[]", "Player"));
		IDiscordReaction okReaction = Substitute.For<IDiscordReaction>();
		okReaction.Emoji.Returns(rules.Emoji);
		IDiscordEmoji otherEmoji = Substitute.For<IDiscordEmoji>();
		otherEmoji.GetDiscordName().Returns(":thumbsup:");
		IDiscordReaction otherReaction = Substitute.For<IDiscordReaction>();
		otherReaction.Emoji.Returns(otherEmoji);
		rules.Message.Reactions.Returns([otherReaction, okReaction]);
		_rulesChannelMock.GetMessagesAsync(100).Returns([rules.Message]);

		// Act.
		await _handler.CatchUpRulesAcceptances(_guildMock);

		// Assert.
		await rules.Message.Received(1).DeleteReactionAsync(rules.Emoji, rules.User);
		await rules.Member.Received(1).GrantRoleAsync(rules.MembersRole);
		await _generalChannelMock.Received(1).SendMessageAsync(Arg.Any<string>(), EmbedArg.Contains(MessageSeverity.Information, "Welkom op de NLBE discord server"));
		await rules.Message.DidNotReceive().GetReactionsAsync(otherEmoji);
		_loggerMock.Received(1).Log(
			LogLevel.Information,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o.ToString()!.Contains("for missed rules acceptances: 1 found")),
			null,
			Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task CatchUpRulesAcceptances_RemovesTheReactionWithoutAnError_WhenTheUserLeftTheServer()
	{
		// Arrange.
		RulesAcceptance rules = ArrangeRulesAcceptance("[] Player", new WotbPlayerNameInfo("[]", "Player"));
		rules.User.Username.Returns("LeftUser");
		_guildMock.GetMemberAsync(rules.User.Id).Returns((IDiscordMember?) null);
		IDiscordReaction okReaction = Substitute.For<IDiscordReaction>();
		okReaction.Emoji.Returns(rules.Emoji);
		rules.Message.Reactions.Returns([okReaction]);
		_rulesChannelMock.GetMessagesAsync(100).Returns([rules.Message]);

		// Act.
		await _handler.CatchUpRulesAcceptances(_guildMock);

		// Assert.
		await rules.Message.Received(1).DeleteReactionAsync(rules.Emoji, rules.User);
		await rules.Member.DidNotReceiveWithAnyArgs().GrantRoleAsync(default!);
		await _generalChannelMock.DidNotReceiveWithAnyArgs().SendMessageAsync(default!, default!);
		_loggerMock.Received(1).Log(
			LogLevel.Information,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o.ToString()!.Contains("Rules accepted by LeftUser, who is no longer a member of the server")),
			null,
			Arg.Any<Func<object, Exception?, string>>());
		_loggerMock.DidNotReceive().Log(
			LogLevel.Error,
			Arg.Any<EventId>(),
			Arg.Any<object>(),
			Arg.Any<Exception?>(),
			Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task CatchUpRulesAcceptances_DoesNothing_WhenTheRulesChannelIsMissing()
	{
		// Arrange.
		_handler.Register(_discordClientMock, Substitute.For<IBotState>());
		_guildMock.GetChannel(_options.Value.ChannelIds.Rules).Returns((IDiscordChannel?) null);

		// Act.
		await _handler.CatchUpRulesAcceptances(_guildMock);

		// Assert.
		await _rulesChannelMock.DidNotReceiveWithAnyArgs().GetMessagesAsync(default);
	}

	[TestMethod]
	public async Task CatchUpUploads_ChecksSinceTheLastCheck_AndSavesWhenItStarted()
	{
		// Arrange.
		IBotState botState = Substitute.For<IBotState>();
		DateTimeOffset lastCheck = CatchUpStarted.AddDays(-2);
		botState.LastMissedUploadsCheck.Returns(lastCheck);
		_handler.Register(_discordClientMock, botState);
		_hallOfFameServiceMock.ProcessMissedUploads(_guildMock, lastCheck, CatchUpStarted).Returns(new HofRestoreResult());

		// Act.
		await _handler.CatchUpUploads(_guildMock, CatchUpStarted);

		// Assert.
		await _hallOfFameServiceMock.Received(1).ProcessMissedUploads(_guildMock, lastCheck, CatchUpStarted);
		botState.Received(1).LastMissedUploadsCheck = CatchUpStarted;
	}

	[TestMethod]
	public async Task CatchUpUploads_ChecksSinceTheBotJoined_WhenItNeverCheckedBefore()
	{
		// Arrange.
		IBotState botState = Substitute.For<IBotState>();
		botState.LastMissedUploadsCheck.Returns((DateTimeOffset?) null);
		_handler.Register(_discordClientMock, botState);
		DateTimeOffset joined = CatchUpStarted.AddMonths(-4);
		IDiscordMember bot = Substitute.For<IDiscordMember>();
		bot.JoinedAt.Returns(joined);
		_guildMock.CurrentMember.Returns(bot);

		// Act.
		await _handler.CatchUpUploads(_guildMock, CatchUpStarted);

		// Assert.
		await _hallOfFameServiceMock.Received(1).ProcessMissedUploads(_guildMock, joined, CatchUpStarted);
		botState.DidNotReceive().LastMissedUploadsCheck = Arg.Any<DateTimeOffset?>();
	}

	[TestMethod]
	public async Task CatchUpUploads_DoesNotCheck_WhenThereIsNoSavedPointAndNoBotMember()
	{
		// Arrange.
		IBotState botState = Substitute.For<IBotState>();
		botState.LastMissedUploadsCheck.Returns((DateTimeOffset?) null);
		_handler.Register(_discordClientMock, botState);
		_guildMock.CurrentMember.Returns((IDiscordMember?) null);

		// Act.
		await _handler.CatchUpUploads(_guildMock, CatchUpStarted);

		// Assert.
		await _hallOfFameServiceMock.DidNotReceiveWithAnyArgs().ProcessMissedUploads(default!, default, default);
		_loggerMock.Received(1).Log(
			LogLevel.Warning,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o.ToString()!.Contains("Missed replay uploads not checked")),
			null,
			Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task CatchUpUploads_LogsWarning_WhenTheCheckDidNotComplete()
	{
		// Arrange.
		IBotState botState = Substitute.For<IBotState>();
		DateTimeOffset lastCheck = new(2026, 12, 11, 20, 0, 0, TimeSpan.Zero);
		botState.LastMissedUploadsCheck.Returns(lastCheck);
		_handler.Register(_discordClientMock, botState);
		_hallOfFameServiceMock.ProcessMissedUploads(_guildMock, lastCheck, CatchUpStarted).Returns((HofRestoreResult?) null);

		// Act.
		await _handler.CatchUpUploads(_guildMock, CatchUpStarted);

		// Assert.
		botState.DidNotReceive().LastMissedUploadsCheck = Arg.Any<DateTimeOffset?>();
		_loggerMock.Received(1).Log(
			LogLevel.Warning,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o.ToString()!.Contains("did not complete; it is retried from 2026-12-11 20:00")),
			null,
			Arg.Any<Func<object, Exception?, string>>());
	}

	private IDiscordChannel ArrangeMissedReplays(IBotState botState)
	{
		_handler.Register(_discordClientMock, botState);
		IDiscordChannel masteryChannel = Substitute.For<IDiscordChannel>();
		masteryChannel.Id.Returns(_options.Value.ChannelIds.MasteryReplays);
		masteryChannel.GetMessagesAsync(100).Returns([]);
		_guildMock.GetChannel(_options.Value.ChannelIds.MasteryReplays).Returns(masteryChannel);
		_replayChannelMock.GetMessagesAsync(100).Returns([]);
		_discordMessageUtilsMock.GetDiscordEmoji(Arg.Any<string>()).Returns(call => CreateEmoji(call.Arg<string>()));
		_replayServiceMock.GetReplayInfo(Arg.Any<string>(), Arg.Any<ReplaySource>(), Arg.Any<IDiscordMember>()).Returns(new WotInspectorBattle());
		return masteryChannel;
	}

	private static IDiscordEmoji CreateEmoji(string name)
	{
		IDiscordEmoji emoji = Substitute.For<IDiscordEmoji>();
		emoji.Name.Returns(name);
		return emoji;
	}

	private IDiscordMessage CreateReplayMessage(ulong id, DateTimeOffset posted, string? reaction = null, ulong? roleId = null, bool isMember = true)
	{
		IDiscordAttachment attachment = Substitute.For<IDiscordAttachment>();
		attachment.FileName.Returns("battle.wotbreplay");
		IDiscordUser author = Substitute.For<IDiscordUser>();
		author.Id.Returns(id);
		author.IsBot.Returns(false);
		IDiscordMessage message = Substitute.For<IDiscordMessage>();
		message.Id.Returns(id);
		message.Author.Returns(author);
		message.Attachments.Returns([attachment]);
		message.CreationTimestamp.Returns(posted);

		if (reaction != null)
		{
			IDiscordEmoji emoji = CreateEmoji(reaction);
			IDiscordReaction messageReaction = Substitute.For<IDiscordReaction>();
			messageReaction.Emoji.Returns(emoji);
			message.Reactions.Returns([messageReaction]);
		}

		IDiscordRole role = CreateRole(roleId ?? _options.Value.RoleIds.Members);
		IDiscordMember member = Substitute.For<IDiscordMember>();
		member.Id.Returns(id);
		member.Roles.Returns([role]);
		_guildMock.GetMemberAsync(id).Returns(isMember ? member : null);
		return message;
	}

	[TestMethod]
	public async Task CatchUpReplayResults_PostsOnlyTheMissedReplays_AndSavesWhenItStarted()
	{
		// Arrange.
		IBotState botState = Substitute.For<IBotState>();
		botState.LastMissedReplayResultsCheck.Returns(CatchUpStarted.AddHours(-2));
		ArrangeMissedReplays(botState);
		IDiscordMessage missed = CreateReplayMessage(1, CatchUpStarted.AddHours(-1));
		IDiscordMessage interrupted = CreateReplayMessage(2, CatchUpStarted.AddMinutes(-50), Constants.IN_PROGRESS_REACTION);
		IDiscordMessage done = CreateReplayMessage(3, CatchUpStarted.AddMinutes(-40), Constants.ACTION_COMPLETED_REACTION);
		IDiscordMessage refused = CreateReplayMessage(4, CatchUpStarted.AddMinutes(-30), Constants.ERROR_REACTION);
		IDiscordMessage left = CreateReplayMessage(5, CatchUpStarted.AddMinutes(-20), isMember: false);
		IDiscordMessage live = CreateReplayMessage(6, CatchUpStarted.AddSeconds(1));
		IDiscordMessage old = CreateReplayMessage(7, CatchUpStarted.AddHours(-3));
		_replayChannelMock.GetMessagesAsync(100).Returns([live, left, refused, done, interrupted, missed, old]);

		// Act.
		await _handler.CatchUpReplayResults(_guildMock, CatchUpStarted);

		// Assert.
		Received.InOrder(() =>
		{
			_messageServiceMock.CreateEmbed(_replayChannelMock, Arg.Any<EmbedOptions>(), missed);
			_messageServiceMock.CreateEmbed(_replayChannelMock, Arg.Any<EmbedOptions>(), interrupted);
		});
		await _messageServiceMock.ReceivedWithAnyArgs(2).CreateEmbed(default!, default!, default);
		botState.Received(1).LastMissedReplayResultsCheck = CatchUpStarted;
	}

	[TestMethod]
	public async Task CatchUpReplayResults_LeavesClanMembersInTheMasteryChannelToTheHallOfFame()
	{
		// Arrange.
		IBotState botState = Substitute.For<IBotState>();
		botState.LastMissedReplayResultsCheck.Returns(CatchUpStarted.AddHours(-2));
		IDiscordChannel masteryChannel = ArrangeMissedReplays(botState);
		IDiscordMessage clanMember = CreateReplayMessage(1, CatchUpStarted.AddHours(-1), roleId: _options.Value.RoleIds.Nlbe);
		IDiscordMessage otherMember = CreateReplayMessage(2, CatchUpStarted.AddHours(-1));
		masteryChannel.GetMessagesAsync(100).Returns([otherMember, clanMember]);

		// Act.
		await _handler.CatchUpReplayResults(_guildMock, CatchUpStarted);

		// Assert.
		await _messageServiceMock.Received(1).CreateEmbed(masteryChannel, Arg.Any<EmbedOptions>(), otherMember);
		await _messageServiceMock.DidNotReceive().CreateEmbed(masteryChannel, Arg.Any<EmbedOptions>(), clanMember);
		await _hallOfFameServiceMock.DidNotReceiveWithAnyArgs().ProcessUpload(default!, default!, default!, default!);
	}

	[TestMethod]
	[DataRow(true, 1, DisplayName = "From the last check of the uploads")]
	[DataRow(false, 0, DisplayName = "Nothing when the bot never checked before")]
	public async Task CatchUpReplayResults_StartsFromTheUploadsCheck_TheFirstTime(bool uploadsChecked, int expectedResults)
	{
		// Arrange.
		IBotState botState = Substitute.For<IBotState>();
		botState.LastMissedReplayResultsCheck.Returns((DateTimeOffset?) null);
		botState.LastMissedUploadsCheck.Returns(uploadsChecked ? CatchUpStarted.AddHours(-2) : null);
		ArrangeMissedReplays(botState);
		IDiscordMessage missed = CreateReplayMessage(1, CatchUpStarted.AddHours(-1));
		_replayChannelMock.GetMessagesAsync(100).Returns([missed]);

		// Act.
		await _handler.CatchUpReplayResults(_guildMock, CatchUpStarted);

		// Assert.
		await _messageServiceMock.ReceivedWithAnyArgs(expectedResults).CreateEmbed(default!, default!, default);
		botState.Received(1).LastMissedReplayResultsCheck = CatchUpStarted;
	}

	[TestMethod]
	public async Task CatchUpReplayResults_LogsErrorAndReadsTheNextReplay_WhenOneFails()
	{
		// Arrange.
		IBotState botState = Substitute.For<IBotState>();
		botState.LastMissedReplayResultsCheck.Returns(CatchUpStarted.AddHours(-2));
		ArrangeMissedReplays(botState);
		IDiscordMessage failing = CreateReplayMessage(1, CatchUpStarted.AddHours(-1));
		IDiscordMessage next = CreateReplayMessage(2, CatchUpStarted.AddMinutes(-30));
		_replayChannelMock.GetMessagesAsync(100).Returns([next, failing]);
		InvalidOperationException exception = new("reaction failed");
		_messageServiceMock.ConfirmCommandExecuting(failing).Returns(Task.FromException(exception));

		// Act.
		await _handler.CatchUpReplayResults(_guildMock, CatchUpStarted);

		// Assert.
		await _messageServiceMock.Received(1).CreateEmbed(_replayChannelMock, Arg.Any<EmbedOptions>(), next);
		_loggerMock.Received(1).Log(
			LogLevel.Error,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o.ToString()!.Contains("Error while reading missed replay 1.")),
			exception,
			Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task CatchUpReplayResults_DoesNotReadAReplayTwice_WhenItIsStillBeingRead()
	{
		// Arrange.
		IBotState botState = Substitute.For<IBotState>();
		botState.LastMissedReplayResultsCheck.Returns(CatchUpStarted.AddHours(-2));
		ArrangeMissedReplays(botState);
		IDiscordMessage message = CreateReplayMessage(1, CatchUpStarted.AddHours(-1), Constants.IN_PROGRESS_REACTION);
		_replayChannelMock.GetMessagesAsync(100).Returns([message]);
		TaskCompletionSource<WotInspectorBattle?> reading = new();
		_replayServiceMock.GetReplayInfo(Arg.Any<string>(), Arg.Any<ReplaySource>(), Arg.Any<IDiscordMember>()).Returns(reading.Task);
		Task live = _handler.HandleMessageCreated(_guildMock, _replayChannelMock, message, message.Author);

		// Act.
		Task catchUp = _handler.CatchUpReplayResults(_guildMock, CatchUpStarted);
		reading.SetResult(new WotInspectorBattle());
		await Task.WhenAll(live, catchUp);

		// Assert.
		await _messageServiceMock.Received(1).CreateEmbed(_replayChannelMock, Arg.Any<EmbedOptions>(), message);
	}

	[TestMethod]
	public async Task CatchUpReplayResults_DoesNotSave_WhenTheReplayChannelIsMissing()
	{
		// Arrange.
		IBotState botState = Substitute.For<IBotState>();
		ArrangeMissedReplays(botState);
		_guildMock.GetChannel(_options.Value.ChannelIds.ReplayResults).Returns((IDiscordChannel?) null);

		// Act.
		await _handler.CatchUpReplayResults(_guildMock, CatchUpStarted);

		// Assert.
		botState.DidNotReceive().LastMissedReplayResultsCheck = Arg.Any<DateTimeOffset?>();
	}

	private static IDiscordMessage CreateDirectMessage(ulong authorId, string content, int minutesBeforeCatchUp)
	{
		IDiscordMessage message = Substitute.For<IDiscordMessage>();
		message.Author.Id.Returns(authorId);
		message.Content.Returns(content);
		message.CreationTimestamp.Returns(CatchUpStarted.AddMinutes(-minutesBeforeCatchUp));
		return message;
	}

	private (IBotState BotState, IDiscordChannel DmChannel, IDiscordChannel WeeklyEventChannel) ArrangeMissedChoice(params IDiscordMessage[] newestFirst)
	{
		(IBotState botState, IDiscordChannel dmChannel, _, IDiscordChannel weeklyEventChannel, _) = ArrangeWinnerChoice(string.Empty);
		dmChannel.GetMessagesAsync(100).Returns(newestFirst);
		IDiscordMember winner = Substitute.For<IDiscordMember>();
		winner.CreateDmChannelAsync().Returns(dmChannel);
		_guildMock.GetMemberAsync(123UL).Returns(winner);
		return (botState, dmChannel, weeklyEventChannel);
	}

	[TestMethod]
	public async Task CatchUpWeeklyEventChoice_StartsTheEvent_WithTheTankTheWinnerChoseWhileTheBotWasOffline()
	{
		// Arrange.
		ulong bot = _options.Value.BotUserId;
		(IBotState botState, IDiscordChannel dmChannel, IDiscordChannel weeklyEventChannel) = ArrangeMissedChoice(
			CreateDirectMessage(123, "Panzer", 1), CreateDirectMessage(123, "Panther", 2), CreateDirectMessage(bot, "Ik kan geen tank vinden", 3), CreateDirectMessage(123, "Tiger", 4));

		// Act.
		await _handler.CatchUpWeeklyEventChoice(_guildMock, CatchUpStarted);

		// Assert: the answered message is not handled again, and the message after the choice does not start a second event.
		await _weeklyEventServiceMock.Received(1).CreateNewWeeklyEvent("Panther", weeklyEventChannel);
		await _weeklyEventServiceMock.ReceivedWithAnyArgs(1).CreateNewWeeklyEvent(default!, default!);
		await dmChannel.DidNotReceive().SendMessageAsync(Arg.Is<string>(s => s.Contains("Tiger")));
		Assert.IsNull(botState.WeeklyEventWinner);
	}

	[TestMethod]
	public async Task CatchUpWeeklyEventChoice_DoesNothing_WhenTheBotAnsweredEverythingOrTheMessageIsNew()
	{
		// Arrange.
		(IBotState botState, IDiscordChannel dmChannel, _) = ArrangeMissedChoice(
			CreateDirectMessage(123, "Panther", -1), CreateDirectMessage(_options.Value.BotUserId, "Hoi!", 3));

		// Act.
		await _handler.CatchUpWeeklyEventChoice(_guildMock, CatchUpStarted);

		// Assert.
		await dmChannel.DidNotReceiveWithAnyArgs().SendMessageAsync(default(string)!);
		await _weeklyEventServiceMock.DidNotReceiveWithAnyArgs().CreateNewWeeklyEvent(default!, default!);
		Assert.IsNotNull(botState.WeeklyEventWinner);
	}

	[TestMethod]
	[DataRow("disabled", DisplayName = "The feature is off")]
	[DataRow("no winner", DisplayName = "Nobody is choosing")]
	[DataRow("no channel", DisplayName = "The weekly event channel is missing")]
	[DataRow("left", DisplayName = "The winner left the server")]
	public async Task CatchUpWeeklyEventChoice_DoesNotReadMessages_WhenThereIsNothingToChoose(string reason)
	{
		// Arrange.
		(IBotState botState, IDiscordChannel dmChannel, _) = ArrangeMissedChoice(CreateDirectMessage(123, "Panther", 1));

		switch (reason)
		{
			case "disabled":
				_options.Value.Features.WeeklyEvent = false;
				break;
			case "no winner":
				botState.WeeklyEventWinner = null;
				break;
			case "no channel":
				_guildMock.GetChannel(_options.Value.ChannelIds.WeeklyEvent).Returns((IDiscordChannel?) null);
				break;
			default:
				_guildMock.GetMemberAsync(123UL).Returns((IDiscordMember?) null);
				break;
		}

		// Act.
		await _handler.CatchUpWeeklyEventChoice(_guildMock, CatchUpStarted);

		// Assert.
		await dmChannel.DidNotReceiveWithAnyArgs().GetMessagesAsync(default);
		await _weeklyEventServiceMock.DidNotReceiveWithAnyArgs().CreateNewWeeklyEvent(default!, default!);
	}

	[TestMethod]
	public async Task HandleMessageReactionAdded_LogsErrorAndAcceptsTheNextMember_WhenAcceptingTheRulesForAMemberFails()
	{
		// Arrange.
		RulesAcceptance rules = ArrangeRulesAcceptance("[] Player", new WotbPlayerNameInfo("[]", "Player"));
		IDiscordUser failingUser = Substitute.For<IDiscordUser>();
		failingUser.Id.Returns(456UL);
		failingUser.Username.Returns("FailingUser");
		InvalidOperationException exception = new("role failed");
		_guildMock.GetMemberAsync(failingUser.Id).Returns(Task.FromException<IDiscordMember?>(exception));
		rules.Message.GetReactionsAsync(rules.Emoji).Returns([failingUser, rules.User]);

		// Act.
		await _handler.HandleMessageReactionAdded(rules.Message, _guildMock, _rulesChannelMock, rules.User, rules.Emoji);

		// Assert.
		await rules.Member.Received(1).GrantRoleAsync(rules.MembersRole);
		_loggerMock.Received(1).Log(
			LogLevel.Error,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o.ToString()!.Contains("Could not accept the rules for FailingUser: they must react again, or a moderator must give them the Members role.")),
			exception,
			Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task CatchUpTournamentSignUps_CatchesUpTheSignUps_WhenTournamentsAreEnabled()
	{
		// Arrange.
		_handler.Register(_discordClientMock, Substitute.For<IBotState>());

		// Act.
		await _handler.CatchUpTournamentSignUps(_guildMock);

		// Assert.
		await _tournamentServiceMock.Received(1).CatchUpSignUps(_guildMock);
	}

	[TestMethod]
	public async Task CatchUpTournamentSignUps_DoesNothing_WhenTournamentsAreDisabled()
	{
		// Arrange.
		_handler.Register(_discordClientMock, Substitute.For<IBotState>());
		_options.Value.Features.Tournaments = false;

		// Act.
		await _handler.CatchUpTournamentSignUps(_guildMock);

		// Assert.
		await _tournamentServiceMock.DidNotReceiveWithAnyArgs().CatchUpSignUps(default!);
		_loggerMock.Received(1).Log(
			LogLevel.Debug,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o.ToString()!.Contains("the Tournaments feature is disabled")),
			null,
			Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task CatchUpTournamentSignUps_DoesNothing_WhenEventsAreIgnored()
	{
		// Arrange.
		IBotState botState = Substitute.For<IBotState>();
		botState.IgnoreEvents.Returns(true);
		_handler.Register(_discordClientMock, botState);

		// Act.
		await _handler.CatchUpTournamentSignUps(_guildMock);

		// Assert.
		await _tournamentServiceMock.DidNotReceiveWithAnyArgs().CatchUpSignUps(default!);
	}

	#endregion

	private sealed record RulesAcceptance(IDiscordMessage Message, IDiscordUser User, IDiscordEmoji Emoji, IDiscordMember Member, IDiscordRole MustReadRulesRole, IDiscordRole MembersRole);

	private RulesAcceptance ArrangeRulesAcceptance(string nickname, WotbPlayerNameInfo nameInfo)
	{
		_handler.Register(_discordClientMock, Substitute.For<IBotState>());

		IDiscordRole membersRole = Substitute.For<IDiscordRole>();
		_guildMock.GetRole(_options.Value.RoleIds.Members).Returns(membersRole);

		IDiscordRole mustReadRulesRole = Substitute.For<IDiscordRole>();
		mustReadRulesRole.Id.Returns(_options.Value.RoleIds.MustReadRules);

		IDiscordUser user = Substitute.For<IDiscordUser>();
		user.IsBot.Returns(false);
		user.Id.Returns(123UL);

		IDiscordMember member = Substitute.For<IDiscordMember>();
		member.Roles.Returns([mustReadRulesRole]);
		member.DisplayName.Returns(nickname);
		member.Username.Returns("DiscordUser");
		_guildMock.GetMemberAsync(user.Id).Returns(member);
		_userServiceMock.GetWotbPlayerNameFromDisplayName(nickname).Returns(nameInfo);

		IDiscordEmoji emoji = Substitute.For<IDiscordEmoji>();
		emoji.GetDiscordName().Returns(":ok:");

		IDiscordMessage message = Substitute.For<IDiscordMessage>();
		message.GetReactionsAsync(emoji).Returns([user]);

		return new RulesAcceptance(message, user, emoji, member, mustReadRulesRole, membersRole);
	}

	[TestMethod]
	public async Task HandleMessageReactionAdded_DoesNotLogTournamentSignUp_WhenTournamentsDisabled()
	{
		// Arrange
		_options.Value.Features.Tournaments = false;
		_handler.Register(_discordClientMock, Substitute.For<IBotState>());

		IDiscordUser user = Substitute.For<IDiscordUser>();
		user.IsBot.Returns(false);

		// Act
		await _handler.HandleMessageReactionAdded(Substitute.For<IDiscordMessage>(), _guildMock, _tournamentSignUpChannelMock, user, Substitute.For<IDiscordEmoji>());

		// Assert
		await _tournamentServiceMock.DidNotReceiveWithAnyArgs().GenerateLogMessage(default!, default!, default, default!);
	}

	[TestMethod]
	public async Task HandleMessageReactionRemoved_DoesNothing_WhenTournamentsDisabled()
	{
		// Arrange
		_options.Value.Features.Tournaments = false;
		_handler.Register(_discordClientMock, Substitute.For<IBotState>());

		IDiscordMessage message = Substitute.For<IDiscordMessage>();

		// Act
		await _handler.HandleMessageReactionRemoved(message, _guildMock, _tournamentSignUpChannelMock, Substitute.For<IDiscordUser>(), Substitute.For<IDiscordEmoji>());

		// Assert
		await _tournamentSignUpChannelMock.DidNotReceiveWithAnyArgs().GetMessageAsync(default);
		await message.DidNotReceiveWithAnyArgs().CreateReactionAsync(default!);
	}

	[TestMethod]
	public async Task HandleMessageDeleted_DoesNothing_WhenTournamentsDisabled()
	{
		// Arrange
		_options.Value.Features.Tournaments = false;
		_handler.Register(_discordClientMock, Substitute.For<IBotState>());

		IDiscordChannel tournamentLogChannel = Substitute.For<IDiscordChannel>();
		_guildMock.GetChannel(_options.Value.ChannelIds.TournamentLog).Returns(tournamentLogChannel);

		// Act
		await _handler.HandleMessageDeleted(Substitute.For<IDiscordMessage>(), _guildMock, _tournamentSignUpChannelMock);

		// Assert
		await tournamentLogChannel.DidNotReceiveWithAnyArgs().GetMessagesAsync(default);
	}

	[TestMethod]
	public async Task HandleDirectMessage_IgnoresWeeklyEventDM_WhenWeeklyEventDisabled()
	{
		// Arrange
		_options.Value.Features.WeeklyEvent = false;
		IBotState botState = Substitute.For<IBotState>();
		botState.WeeklyEventWinner = new WeeklyEventWinner
		{
			UserId = 123,
			LastEventDate = DateTime.UnixEpoch
		};
		_handler.Register(_discordClientMock, botState);

		IDiscordChannel dmChannel = Substitute.For<IDiscordChannel>();
		dmChannel.IsPrivate.Returns(true);

		IDiscordMessage msg = Substitute.For<IDiscordMessage>();
		msg.Author.IsBot.Returns(false);
		msg.Author.Id.Returns(123UL);
		msg.CreationTimestamp.Returns(DateTimeOffset.UtcNow);
		msg.Content.Returns("Panther");

		// Act
		await _handler.HandleDirectMessage(_discordClientMock, dmChannel, msg, msg.Author);

		// Assert
		await _vehiclesRepositoryMock.DidNotReceive().GetAllAsync();
		await dmChannel.DidNotReceive().SendMessageAsync(Arg.Any<string>());
	}

	[TestMethod]
	public async Task HandleMessageCreated_ReplayResults_DoesNotScoreTheReplayItself()
	{
		// Arrange
		_options.Value.Features.WeeklyEvent = false;
		_handler.Register(_discordClientMock, Substitute.For<IBotState>());

		IDiscordUser author = Substitute.For<IDiscordUser>();
		author.IsBot.Returns(false);
		author.Id.Returns(123UL);

		IDiscordMember member = Substitute.For<IDiscordMember>();
		member.Roles.Returns([]);
		_guildMock.GetMemberAsync(author.Id).Returns(member);

		IDiscordAttachment attachment = Substitute.For<IDiscordAttachment>();
		attachment.FileName.Returns("battle.wotbreplay");

		IDiscordMessage msg = Substitute.For<IDiscordMessage>();
		msg.Attachments.Returns([attachment]);

		WotInspectorBattle battle = new();
		_replayServiceMock.GetReplayInfo(Arg.Any<string>(), ReplaySource.OfFile(attachment), Arg.Any<IDiscordMember>()).Returns(battle);
		_replayServiceMock.GetReplayCard(_guildMock, battle).Returns(new EmbedOptions { Description = "description" });

		// Act
		await _handler.HandleMessageCreated(_guildMock, _replayChannelMock, msg, author);

		// Assert
		await _weeklyEventServiceMock.DidNotReceiveWithAnyArgs().GetStringForWeeklyEvent(default!, default!);
		await _messageServiceMock.Received(1).CreateEmbed(_replayChannelMock, Arg.Is<EmbedOptions>(e => e!.Description == "description"), msg);
	}

	[TestMethod]
	public async Task HandleMessageCreated_ReplayResults_ReactsWithError_WhenTheReplayCannotBeRead()
	{
		// Arrange
		_handler.Register(_discordClientMock, Substitute.For<IBotState>());
		IDiscordMessage msg = SetupReplayMessage(_replayChannelMock, "battle.wotbreplay", out IDiscordAttachment attachment, out IDiscordUser author);
		_replayServiceMock.GetReplayInfo(Arg.Any<string>(), ReplaySource.OfFile(attachment), Arg.Any<IDiscordMember>()).Returns((WotInspectorBattle?) null);
		IDiscordEmoji inProgressEmoji = Substitute.For<IDiscordEmoji>();
		IDiscordEmoji errorEmoji = Substitute.For<IDiscordEmoji>();
		_discordMessageUtilsMock.GetDiscordEmoji(Constants.IN_PROGRESS_REACTION).Returns(inProgressEmoji);
		_discordMessageUtilsMock.GetDiscordEmoji(Constants.ERROR_REACTION).Returns(errorEmoji);

		// Act
		await _handler.HandleMessageCreated(_guildMock, _replayChannelMock, msg, author);

		// Assert
		await msg.Received(1).DeleteReactionsEmojiAsync(inProgressEmoji);
		await msg.Received(1).CreateReactionAsync(errorEmoji);
		await _messageServiceMock.DidNotReceiveWithAnyArgs().CreateEmbed(default!, default!, default);
		await _messageServiceMock.Received(1).SendMessage(_replayChannelMock, Arg.Any<IDiscordMember>(), Arg.Any<string>(), Constants.REPLAY_NOT_READ_MESSAGE, MessageSeverity.Error);
	}

	[TestMethod]
	public async Task HandleMessageCreated_ReplayResults_TellsTheMemberWhy_WhenTheReplayIsRefused()
	{
		// Arrange
		_handler.Register(_discordClientMock, Substitute.For<IBotState>());
		IDiscordMessage msg = SetupReplayMessage(_replayChannelMock, "battle.WOTBREPLAY", out IDiscordAttachment attachment, out IDiscordUser author);
		_replayServiceMock.GetReplayInfo(Arg.Any<string>(), ReplaySource.OfFile(attachment), Arg.Any<IDiscordMember>())
			.Returns(Task.FromException<WotInspectorBattle?>(new ReplayRefusedException("Dit bestand is geen geldige replay van World of Tanks Blitz.")));
		IDiscordEmoji errorEmoji = Substitute.For<IDiscordEmoji>();
		_discordMessageUtilsMock.GetDiscordEmoji(Constants.ERROR_REACTION).Returns(errorEmoji);

		// Act
		await _handler.HandleMessageCreated(_guildMock, _replayChannelMock, msg, author);

		// Assert
		await _messageServiceMock.Received(1).SendMessage(_replayChannelMock, Arg.Any<IDiscordMember>(), Arg.Any<string>(), "Dit bestand is geen geldige replay van World of Tanks Blitz.", MessageSeverity.Warning);
		await msg.Received(1).CreateReactionAsync(errorEmoji);
		await _messageServiceMock.DidNotReceiveWithAnyArgs().CreateEmbed(default!, default!, default);
	}

	[TestMethod]
	public async Task HandleMessageCreated_ReplayResults_ReadsOnlyTheFirstReplay()
	{
		// Arrange
		_handler.Register(_discordClientMock, Substitute.For<IBotState>());
		IDiscordMessage msg = SetupReplayMessage(_replayChannelMock, "first.wotbreplay", out IDiscordAttachment first, out IDiscordUser author);
		IDiscordAttachment second = Substitute.For<IDiscordAttachment>();
		second.FileName.Returns("second.wotbreplay");
		msg.Attachments.Returns([first, second]);

		// Act
		await _handler.HandleMessageCreated(_guildMock, _replayChannelMock, msg, author);

		// Assert
		await _replayServiceMock.Received(1).GetReplayInfo(Arg.Any<string>(), ReplaySource.OfFile(first), Arg.Any<IDiscordMember>());
		await _replayServiceMock.DidNotReceive().GetReplayInfo(Arg.Any<string>(), ReplaySource.OfFile(second), Arg.Any<IDiscordMember>());
	}
	[TestMethod]
	public async Task HandleMessageCreated_ReplayResults_DoesNothing_WhenTheMessageHasNoReplay()
	{
		// Arrange
		_handler.Register(_discordClientMock, Substitute.For<IBotState>());
		IDiscordMessage msg = SetupReplayMessage(_replayChannelMock, "screenshot.png", out _, out IDiscordUser author);

		// Act
		await _handler.HandleMessageCreated(_guildMock, _replayChannelMock, msg, author);

		// Assert
		await _replayServiceMock.DidNotReceiveWithAnyArgs().GetReplayInfo(default!, default!, default!);
		await _messageServiceMock.DidNotReceiveWithAnyArgs().ConfirmCommandExecuting(default!);
	}

	[TestMethod]
	public async Task HandleMessageCreated_MasteryReplay_DoesNothing_WhenTheMessageHasNoReplay()
	{
		// Arrange
		_handler.Register(_discordClientMock, Substitute.For<IBotState>());
		IDiscordChannel masteryChannel = Substitute.For<IDiscordChannel>();
		masteryChannel.Id.Returns(_options.Value.ChannelIds.MasteryReplays);
		_guildMock.GetChannel(_options.Value.ChannelIds.MasteryReplays).Returns(masteryChannel);
		IDiscordMessage msg = SetupReplayMessage(masteryChannel, "screenshot.png", out _, out IDiscordUser author);
		IDiscordRole nlbeRole = CreateRole(_options.Value.RoleIds.Nlbe);
		IDiscordMember member = Substitute.For<IDiscordMember>();
		member.Roles.Returns([nlbeRole]);
		_guildMock.GetMemberAsync(author.Id).Returns(member);

		// Act
		await _handler.HandleMessageCreated(_guildMock, masteryChannel, msg, author);

		// Assert
		await _hallOfFameServiceMock.DidNotReceiveWithAnyArgs().Handle(default!, default!, default!, default!, default!, default!);
	}

	private static IDiscordRole CreateRole(ulong id)
	{
		IDiscordRole role = Substitute.For<IDiscordRole>();
		role.Id.Returns(id);
		return role;
	}

	private IDiscordMessage SetupReplayMessage(IDiscordChannel channel, string fileName, out IDiscordAttachment attachment, out IDiscordUser author)
	{
		author = Substitute.For<IDiscordUser>();
		author.IsBot.Returns(false);
		author.Id.Returns(123UL);

		IDiscordMember member = Substitute.For<IDiscordMember>();
		member.Roles.Returns([]);
		_guildMock.GetMemberAsync(author.Id).Returns(member);

		attachment = Substitute.For<IDiscordAttachment>();
		attachment.FileName.Returns(fileName);

		IDiscordMessage msg = Substitute.For<IDiscordMessage>();
		msg.Attachments.Returns([attachment]);
		msg.Channel.Returns(channel);
		return msg;
	}

	#endregion

	#region Replay links

	private const string LinkedReplayId = "0123456789abcdef0123456789abcdef";
	private const string ReplayLinkText = "https://replays.wotinspector.com/en/blitz/view/" + LinkedReplayId + "/?map_id=43";

	[TestMethod]
	public async Task HandleMessageCreated_ReplayResults_PostsTheResult_OfALinkedReplay()
	{
		// Arrange.
		_handler.Register(_discordClientMock, Substitute.For<IBotState>());
		IDiscordMessage msg = SetupReplayMessage(_replayChannelMock, "screenshot.png", out _, out IDiscordUser author);
		msg.Content.Returns(ReplayLinkText);
		WotInspectorBattle battle = new();
		EmbedOptions card = new();
		_replayServiceMock.GetReplayInfo(Arg.Any<string>(), ReplaySource.OfLink(LinkedReplayId), Arg.Any<IDiscordMember>()).Returns(battle);
		_replayServiceMock.GetReplayCard(_guildMock, battle).Returns(card);

		// Act.
		await _handler.HandleMessageCreated(_guildMock, _replayChannelMock, msg, author);

		// Assert.
		await _messageServiceMock.Received(1).CreateEmbed(_replayChannelMock, card, msg);
		await _messageServiceMock.Received(1).ConfirmCommandExecuted(msg);
	}

	[TestMethod]
	public async Task CatchUpReplayResults_PostsTheResult_OfAMissedLink()
	{
		// Arrange.
		IBotState botState = Substitute.For<IBotState>();
		botState.LastMissedReplayResultsCheck.Returns(CatchUpStarted.AddHours(-2));
		ArrangeMissedReplays(botState);
		IDiscordMessage missed = CreateReplayMessage(1, CatchUpStarted.AddHours(-1));
		missed.Attachments.Returns([]);
		missed.Content.Returns(ReplayLinkText);
		IDiscordMessage chat = CreateReplayMessage(2, CatchUpStarted.AddHours(-1));
		chat.Attachments.Returns([]);
		chat.Content.Returns("Mooie replay!");
		_replayChannelMock.GetMessagesAsync(100).Returns([chat, missed]);

		// Act.
		await _handler.CatchUpReplayResults(_guildMock, CatchUpStarted);

		// Assert.
		await _messageServiceMock.ReceivedWithAnyArgs(1).CreateEmbed(default!, default!, default);
		await _messageServiceMock.Received(1).CreateEmbed(_replayChannelMock, Arg.Any<EmbedOptions>(), missed);
	}

	#endregion
}
