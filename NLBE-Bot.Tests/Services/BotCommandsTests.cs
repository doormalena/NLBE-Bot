namespace NLBE_Bot.Tests.Services;

using DSharpPlus;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NLBE_Bot.Configuration;
using NLBE_Bot.Helpers;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Models;
using NLBE_Bot.Services;
using NSubstitute;
using WorldOfTanksBlitzApi.Interfaces;
using WorldOfTanksBlitzApi.Models;

[TestClass]
public class BotCommandsTests
{
	private const ulong AdministratorRoleId = 101;
	private const ulong DeputyRoleId = 102;
	private const ulong DiscordAdminRoleId = 103;
	private const ulong NlbeRoleId = 104;
	private const ulong Nlbe2RoleId = 105;
	private const ulong TournamentDirectorsRoleId = 106;

	private DiscordClient? _realDiscordClient;
	private IDiscordClient? _discordClientMock;
	private ILogger<BotCommands>? _loggerMock;
	private IOptions<BotOptions>? _options;
	private IClanService? _clanServiceMock;
	private IBlitzstarsService? _blitzstarsServiceMock;
	private IDiscordMessageUtils? _discordMessageUtilsMock;
	private IBotState? _botStateMock;
	private IAccountsRepository? _accountsRepositoryMock;
	private IClansRepository? _clansRepositoryMock;
	private IUserService? _userServiceMock;
	private IMessageService? _messageServiceMock;
	private IMapService? _mapServiceMock;
	private ITournamentService? _tournamentServiceMock;
	private IHallOfFameService? _hallOfFameServiceMock;
	private IWeeklyEventService? _weeklyEventServiceMock;
	private BotCommands? _commands;
	private IDiscordCommandContext? _ctxMock;
	private IDiscordMessage? _messageMock;
	private IDiscordChannel? _channelMock;
	private IDiscordMember? _memberMock;
	private IDiscordGuild? _guildMock;

	[TestInitialize]
	public void Setup()
	{
		_discordClientMock = Substitute.For<IDiscordClient>();
		_loggerMock = Substitute.For<ILogger<BotCommands>>();
		_options = Options.Create(new BotOptions
		{
			ServerId = 12345,
			ChannelIds = new() { HallOfFame = 777 },
			RoleIds = new()
			{
				Administrator = AdministratorRoleId,
				Deputy = DeputyRoleId,
				DiscordAdmin = DiscordAdminRoleId,
				Nlbe = NlbeRoleId,
				Nlbe2 = Nlbe2RoleId,
				TournamentDirectors = TournamentDirectorsRoleId
			}
		});
		_clanServiceMock = Substitute.For<IClanService>();
		_blitzstarsServiceMock = Substitute.For<IBlitzstarsService>();
		_discordMessageUtilsMock = Substitute.For<IDiscordMessageUtils>();
		_botStateMock = Substitute.For<IBotState>();
		_accountsRepositoryMock = Substitute.For<IAccountsRepository>();
		_clansRepositoryMock = Substitute.For<IClansRepository>();
		_userServiceMock = Substitute.For<IUserService>();
		_messageServiceMock = Substitute.For<IMessageService>();
		_mapServiceMock = Substitute.For<IMapService>();
		_tournamentServiceMock = Substitute.For<ITournamentService>();
		_hallOfFameServiceMock = Substitute.For<IHallOfFameService>();
		_weeklyEventServiceMock = Substitute.For<IWeeklyEventService>();

		_commands = new BotCommands(
			_discordClientMock,
			_loggerMock,
			_options,
			_clanServiceMock,
			_blitzstarsServiceMock,
			_discordMessageUtilsMock,
			_botStateMock,
			_accountsRepositoryMock,
			_clansRepositoryMock,
			_userServiceMock,
			_messageServiceMock,
			_mapServiceMock,
			_tournamentServiceMock,
			_hallOfFameServiceMock,
			_weeklyEventServiceMock
		);

		// Mock Discord context
		_ctxMock = Substitute.For<IDiscordCommandContext>();
		_messageMock = Substitute.For<IDiscordMessage>();
		_channelMock = Substitute.For<IDiscordChannel>();
		_memberMock = Substitute.For<IDiscordMember>();
		_guildMock = Substitute.For<IDiscordGuild>();
		_guildMock.Id.Returns(_options!.Value.ServerId);
		_guildMock.Name.Returns("TestGuild");

		_ctxMock.Message.Returns(_messageMock);
		_ctxMock.Channel.Returns(_channelMock);
		_ctxMock.Member.Returns(_memberMock);
		_ctxMock.Guild.Returns(_guildMock);

		// Tier emoji lookups need a real (never connected) client; the name map is static.
		_realDiscordClient = new(new DiscordConfiguration { Token = "dummy", TokenType = TokenType.Bot });
		IDiscordClient emojiClient = Substitute.For<IDiscordClient>();
		emojiClient.Inner.Returns(_realDiscordClient);
		DiscordMessageUtils realMessageUtils = new(emojiClient);
		_discordMessageUtilsMock.GetDiscordEmoji(Arg.Any<string>()).Returns(ci => realMessageUtils.GetDiscordEmoji(ci.Arg<string>()!));
	}

	[TestCleanup]
	public void Cleanup()
	{
		_realDiscordClient?.Dispose();
	}

	[TestMethod]
	public async Task HandleBonusCode_ShouldSendBonusCodeMessage()
	{
		// Arrange.
		IDiscordCommand commandMock = Substitute.For<IDiscordCommand>();
		commandMock.Name.Returns("Bonuscode");
		_ctxMock!.Command.Returns(commandMock);

		// Act.
		await _commands!.HandleBonusCode(_ctxMock!);

		// Assert.
		await _messageServiceMock!.Received(1).ConfirmCommandExecuting(_messageMock!);
		await _messageServiceMock!.Received(1).SendMessage(
			_channelMock!,
			_memberMock!,
			"TestGuild",
			Arg.Is<string>(s => s!.Contains("https://eu.wargaming.net/shop/redeem/"))
		);
		await _messageServiceMock!.Received(1).ConfirmCommandExecuted(_messageMock!);
	}

	[TestMethod]
	public async Task HandleClan_ShowsClanInfo_WhenClanIsFound()
	{
		// Arrange.
		SetCommand("Clan");
		WotbClanListItem clan = new()
		{
			ClanId = 42,
			Tag = "NLBE"
		};
		WotbClanInfo clanInfo = new()
		{
			ClanId = 42,
			Tag = "NLBE"
		};
		_clanServiceMock!.SearchForClan(_channelMock!, _memberMock!, "TestGuild", "NLBE", false, Arg.Any<IDiscordUser>()).Returns(clan);
		_clansRepositoryMock!.GetByIdAsync(42).Returns(clanInfo);

		// Act.
		await _commands!.HandleClan(_ctxMock!, "NLBE");

		// Assert.
		await _clanServiceMock.Received(1).ShowClanInfo(_channelMock!, clanInfo);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().SayNoResults(default!, default!);
	}

	[TestMethod]
	public async Task HandleClan_SaysNoResults_WhenClanInfoCannotBeLoaded()
	{
		// Arrange.
		SetCommand("Clan");
		_clanServiceMock!.SearchForClan(_channelMock!, _memberMock!, "TestGuild", "NLBE", false, Arg.Any<IDiscordUser>()).Returns(new WotbClanListItem() { ClanId = 42 });
		_clansRepositoryMock!.GetByIdAsync(42).Returns((WotbClanInfo?) null);

		// Act.
		await _commands!.HandleClan(_ctxMock!, "NLBE");

		// Assert.
		await _clanServiceMock.DidNotReceiveWithAnyArgs().ShowClanInfo(default!, default!);
		await _messageServiceMock!.Received(1).SayNoResults(_channelMock!, "Geen clan gevonden met deze naam");
	}

	[TestMethod]
	public async Task HandlePlayerInfo_SaysIdNotFound_WhenNoPlayerHasTheId()
	{
		// Arrange.
		SetCommand("PlayerInfo");
		_accountsRepositoryMock!.GetByIdAsync(123).Returns((WotbAccountInfo?) null);

		// Act.
		await _commands!.HandlePlayerInfo(_ctxMock!, "-i", "123");

		// Assert.
		await _userServiceMock!.DidNotReceiveWithAnyArgs().ShowMemberInfo(default!, default!);
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", "**GebruikersID (`123`) kon niet gevonden worden!**");
		VerifyLogged(LogLevel.Information, "Player info not shown: no player with ID 123.");
	}

	[TestMethod]
	public async Task HandleMapLoader_ShouldListMaps_WhenInputIsList()
	{
		// Arrange.
		IDiscordCommand commandMock = Substitute.For<IDiscordCommand>();
		commandMock.Name.Returns("Map");
		_ctxMock!.Command.Returns(commandMock);

		Dictionary<string, MapInfo> maps = new()
		{
			{ "Yamato", new MapInfo { Name = "Yamato" } },
			{ "Canyon", new MapInfo { Name = "Canyon" } }
		};
		_mapServiceMock!.GetAllMaps(_ctxMock!.Guild).Returns(maps);

		// Act.
		await _commands!.HandleMapLoader(_ctxMock, "list");

		// Assert.
		await _messageServiceMock!.Received().CreateEmbed(_channelMock!, Arg.Is<EmbedOptions>(e =>
			e!.Title == "Mappen" &&
			e.Description!.Contains("Yamato") &&
			e.Description!.Contains("Canyon")));
	}

	[TestMethod]
	public async Task HandleMapLoader_ShouldListMaps_WhenInputIsEmpty()
	{
		// Arrange.
		IDiscordCommand commandMock = Substitute.For<IDiscordCommand>();
		commandMock.Name.Returns("Map");
		_ctxMock!.Command.Returns(commandMock);

		Dictionary<string, MapInfo> maps = new()
		{
			{ "Canyon", new MapInfo { Name = "Canyon" } }
		};
		_mapServiceMock!.GetAllMaps(_ctxMock!.Guild).Returns(maps);

		// Act.
		await _commands!.HandleMapLoader(_ctxMock);

		// Assert.
		await _messageServiceMock!.Received().CreateEmbed(_channelMock!, Arg.Is<EmbedOptions>(e =>
			e!.Title == "Mappen" &&
			e.Description!.Contains("Canyon")));
	}

	[TestMethod]
	public async Task HandleMapLoader_ShouldReturnMapEmbed_WhenMapExists()
	{
		// Arrange.
		IDiscordCommand commandMock = Substitute.For<IDiscordCommand>();
		commandMock.Name.Returns("Map");
		_ctxMock!.Command.Returns(commandMock);

		Dictionary<string, MapInfo> maps = new()
		{
			{ "Canyon", new MapInfo { Name = "Canyon", ImageUrl = "https://example.com/canyon.png" } }
		};
		_mapServiceMock!.GetAllMaps(_ctxMock!.Guild).Returns(maps);

		// Act.
		await _commands!.HandleMapLoader(_ctxMock, "Canyon");

		// Assert.
		await _messageServiceMock!.Received().CreateEmbed(_channelMock!, Arg.Is<EmbedOptions>(e =>
			e!.Title == "Canyon" &&
			e.ImageUrl == "https://example.com/canyon.png"));
	}

	[TestMethod]
	public async Task HandleMapLoader_ShouldReturnNotFoundEmbed_WhenMapDoesNotExist()
	{
		// Arrange.
		IDiscordCommand commandMock = Substitute.For<IDiscordCommand>();
		commandMock.Name.Returns("Map");
		_ctxMock!.Command.Returns(commandMock);

		Dictionary<string, MapInfo> maps = new()
		{
			{ "Yamato", new MapInfo { Name = "Yamato" } }
		};
		_mapServiceMock!.GetAllMaps(_ctxMock!.Guild).Returns(maps);

		// Act.
		await _commands!.HandleMapLoader(_ctxMock!, "UnknownMap");

		// Assert.
		await _messageServiceMock!.Received().CreateEmbed(_channelMock!, Arg.Is<EmbedOptions>(e =>
			e!.Title!.Contains("kon niet gevonden worden")));
	}

	[TestMethod]
	public async Task HandleMapLoader_ShouldConfirmExecutionLifecycle()
	{
		// Arrange.
		IDiscordCommand commandMock = Substitute.For<IDiscordCommand>();
		commandMock.Name.Returns("Map");
		_ctxMock!.Command.Returns(commandMock);

		_mapServiceMock!.GetAllMaps(_ctxMock!.Guild).Returns([]);

		// Act.
		await _commands!.HandleMapLoader(_ctxMock!, "list");

		// Assert.
		await _messageServiceMock!.Received().ConfirmCommandExecuting(_messageMock!);
		await _messageServiceMock!.Received().ConfirmCommandExecuted(_messageMock!);
	}

	[TestMethod]
	public async Task HandleHof_ShouldListPlayersByNumberOfPlacesDescending()
	{
		// Arrange.
		SetCommand("hof", NlbeRoleId);
		_hallOfFameServiceMock!.GetTankHofsPerPlayer(_guildMock!).Returns(
		[
			new("one_place", [Hof("one_place", "Tiger", 1000, 7)]),
			new("two" + Constants.UNDERSCORE_REPLACEMENT_CHAR + "places", [Hof("x", "Tiger", 2000, 7), Hof("x", "IS-7", 3000, 10)]),
		]);

		// Act.
		await _commands!.HandleHof(_ctxMock!);

		// Assert.
		await _messageServiceMock!.Received(1).CreateEmbed(_channelMock!, Arg.Is<EmbedOptions>(e =>
			e!.Title == "Hall Of Fame plekken per speler" &&
			e.Description!.StartsWith("```two_places") &&
			e.Description.IndexOf("two_places") < e.Description.IndexOf("one_place") &&
			e.Description.EndsWith("1```")));
		await _messageServiceMock!.Received(1).ConfirmCommandExecuted(_messageMock!);
	}

	[TestMethod]
	public async Task ExecuteIfAllowedAsync_LogsStartAndFinish_WhenCommandRuns()
	{
		// Arrange.
		IDiscordCommand commandMock = Substitute.For<IDiscordCommand>();
		commandMock.Name.Returns("Bonuscode");
		_ctxMock!.Command.Returns(commandMock);
		_memberMock!.Username.Returns("user");
		_messageMock!.Content.Returns("nlbe bonuscode");

		// Act.
		await _commands!.HandleBonusCode(_ctxMock!);

		// Assert.
		_loggerMock!.Received(1).BeginScope(Arg.Is<Dictionary<string, object>>(s => (string) s!["Event"] == "Command" && (string) s["Command"] == "Bonuscode"));
		VerifyLogged(LogLevel.Information, "Command Bonuscode started by user");
		VerifyLogged(LogLevel.Information, "Command Bonuscode finished in");
	}

	[TestMethod]
	public async Task ExecuteIfAllowedAsync_LogsIgnored_WhenCommandsAreIgnored()
	{
		// Arrange.
		IDiscordCommand commandMock = Substitute.For<IDiscordCommand>();
		commandMock.Name.Returns("Bonuscode");
		_ctxMock!.Command.Returns(commandMock);
		_botStateMock!.IgnoreCommands.Returns(true);

		// Act.
		await _commands!.HandleBonusCode(_ctxMock!);

		// Assert.
		VerifyLogged(LogLevel.Information, "Command Bonuscode ignored: commands are disabled");
		await _messageServiceMock!.DidNotReceive().ConfirmCommandExecuting(Arg.Any<IDiscordMessage>());
	}

	[TestMethod]
	public async Task ExecuteIfAllowedAsync_LogsDenied_WhenMemberHasNoRequiredRole()
	{
		// Arrange.
		SetCommand("hof", DeputyRoleId);
		_memberMock!.Username.Returns("user");

		// Act.
		await _commands!.HandleHof(_ctxMock!);

		// Assert.
		VerifyLogged(LogLevel.Information, "Command hof denied: user does not have a required role.");
	}

	[TestMethod]
	public async Task HandleTournaments_SaysHowManyAreAvailable_WhenNumberIsTooHigh()
	{
		// Arrange.
		SetCommand("Tournaments", TournamentDirectorsRoleId);
		_tournamentServiceMock!.InitialiseTournaments(true).Returns(Task.FromResult<List<WotbTournamentInfo>>([]));

		// Act.
		await _commands!.HandleTournaments(_ctxMock!, "3");

		// Assert.
		await _tournamentServiceMock.DidNotReceive().ShowTournamentInfo(Arg.Any<IDiscordChannel>(), Arg.Any<WotbTournamentInfo>(), Arg.Any<string>());
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", Arg.Is<string>(s => s!.Contains("Er zijn maar 0 toernooien beschikbaar.")));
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

	[TestMethod]
	[DataRow("hof")]
	[DataRow("hofplayer")]
	public async Task HofCommands_ShouldSayNotAllowed_WhenMemberIsNotInAClan(string command)
	{
		// Arrange.
		SetCommand(command, DeputyRoleId);

		// Act.
		if (command == "hof")
		{
			await _commands!.HandleHof(_ctxMock!);
		}
		else
		{
			await _commands!.HandleHofPlayer(_ctxMock!, "player");
		}

		// Assert.
		await _messageServiceMock!.Received(1).SayTheUserIsNotAllowed(_channelMock!);
		await _hallOfFameServiceMock!.DidNotReceive().GetTankHofsPerPlayer(Arg.Any<IDiscordGuild>());
	}

	[TestMethod]
	public async Task HandleHofPlayer_ShouldListPlacesPerTier_WhenPlayerIsFound()
	{
		// Arrange.
		SetCommand("hofplayer", Nlbe2RoleId);
		string storedName = "Some" + Constants.UNDERSCORE_REPLACEMENT_CHAR + "Player";
		TankHof tier10 = Hof(storedName, "IS-7", 3000, 10);
		tier10.Place = 2;
		_hallOfFameServiceMock!.GetTankHofsPerPlayer(_guildMock!).Returns(
		[
			new(storedName, [Hof(storedName, "Tiger", 2000, 7), tier10]),
			new("Other", [Hof("Other", "Tiger", 1000, 7)]),
		]);

		// Act.
		await _commands!.HandleHofPlayer(_ctxMock!, "some_player"); // Case-insensitive, with a regular underscore.

		// Assert.
		await _messageServiceMock!.Received(1).CreateEmbed(_channelMock!, Arg.Is<EmbedOptions>(e =>
			e!.Title == "Hall Of Fame plekken van some_player" &&
			e.Description == string.Empty &&
			e.Fields.Count == 2 &&
			e.Fields[0].Name == "Tier 7" && e.Fields[0].Value.Contains("Tiger") && e.Fields[0].Value.Contains("nr.1") && e.Fields[0].Value.Contains("2000 dmg") &&
			e.Fields[1].Name == "Tier 10" && e.Fields[1].Value.Contains("IS-7") && e.Fields[1].Value.Contains("nr.2") && e.Fields[1].Value.Contains("3000 dmg")));
	}

	[TestMethod]
	public async Task HandleHofPlayer_ShouldSayPlayerHasNoPlaces_WhenPlayerIsNotFound()
	{
		// Arrange.
		SetCommand("hofplayer", NlbeRoleId);
		_hallOfFameServiceMock!.GetTankHofsPerPlayer(_guildMock!).Returns([new("Other", [Hof("Other", "Tiger", 1000, 7)])]);

		// Act.
		await _commands!.HandleHofPlayer(_ctxMock!, "Unknown");

		// Assert.
		await _messageServiceMock!.Received(1).CreateEmbed(_channelMock!, Arg.Is<EmbedOptions>(e =>
			e!.Description == "Deze speler heeft nog geen plekken in de Hall Of Fame gehaald." &&
			e.Fields.Count == 0));
	}

	[TestMethod]
	public async Task HandleResetHof_ShouldCleanTierMessagesAndConfirm()
	{
		// Arrange.
		SetCommand("ResetHOF", AdministratorRoleId);
		IDiscordChannel hofChannel = SetupHallOfFameChannel();
		IDiscordMessage tier8Message = CreateEmbedMessage("Tier " + EmojiOf(8));
		IDiscordMessage pinnedMessage = CreateEmbedMessage("Tier " + EmojiOf(1));
		pinnedMessage.Pinned.Returns(true);
		IDiscordMessage otherMessage = CreateEmbedMessage("Something else");
		hofChannel.GetMessagesAsync(100).Returns([tier8Message, pinnedMessage, otherMessage]);
		_hallOfFameServiceMock!.CreateOrCleanHOFMessages(hofChannel, Arg.Any<List<Tuple<int, IDiscordMessage>>>()).Returns(true);

		// Act.
		await _commands!.HandleResetHof(_ctxMock!);

		// Assert.
		await _hallOfFameServiceMock!.Received(1).CreateOrCleanHOFMessages(hofChannel, Arg.Is<List<Tuple<int, IDiscordMessage>>>(tiers =>
			tiers!.Count == 1 && tiers[0].Item1 == 8 && tiers[0].Item2 == tier8Message));
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", "**De Hall Of Fame is gereset!**");
		await _messageServiceMock!.Received(1).ConfirmCommandExecuted(_messageMock!);
	}

	[TestMethod]
	public async Task HandleResetHof_ShouldSaySomethingWentWrong_WhenCleaningFails()
	{
		// Arrange.
		SetCommand("ResetHOF", DiscordAdminRoleId);
		IDiscordChannel hofChannel = SetupHallOfFameChannel();
		hofChannel.GetMessagesAsync(100).Returns([]);
		_hallOfFameServiceMock!.CreateOrCleanHOFMessages(hofChannel, Arg.Any<List<Tuple<int, IDiscordMessage>>>()).Returns(false);

		// Act.
		await _commands!.HandleResetHof(_ctxMock!);

		// Assert.
		await _messageServiceMock!.Received(1).SaySomethingWentWrong(_channelMock!, _memberMock!, "TestGuild", "**De Hall Of Fame kon de berichten niet resetten!**");
	}

	[TestMethod]
	public async Task HandleResetHof_ShouldSaySomethingWentWrong_WhenReadingMessagesFails()
	{
		// Arrange.
		SetCommand("ResetHOF", AdministratorRoleId);
		IDiscordChannel hofChannel = SetupHallOfFameChannel();
		hofChannel.GetMessagesAsync(100).Returns<IReadOnlyList<IDiscordMessage>>(_ => throw new InvalidOperationException("boom"));

		// Act.
		await _commands!.HandleResetHof(_ctxMock!);

		// Assert.
		await _hallOfFameServiceMock!.DidNotReceiveWithAnyArgs().CreateOrCleanHOFMessages(default!, default!);
		await _messageServiceMock!.Received(1).SaySomethingWentWrong(_channelMock!, _memberMock!, "TestGuild", "**De Hall Of Fame kon niet gereset worden door een interne reden!**");
		_loggerMock!.Received(1).Log(LogLevel.Error, Arg.Any<EventId>(), Arg.Any<object>(), Arg.Any<InvalidOperationException>(), Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task HandleResetHof_ShouldSaySomethingWentWrong_WhenChannelIsMissing()
	{
		// Arrange.
		SetCommand("ResetHOF", AdministratorRoleId);
		_guildMock!.GetChannel(_options!.Value.ChannelIds.HallOfFame).Returns((IDiscordChannel?) null);

		// Act.
		await _commands!.HandleResetHof(_ctxMock!);

		// Assert.
		await _messageServiceMock!.Received(1).SaySomethingWentWrong(_channelMock!, _memberMock!, "TestGuild", "**Hall Of Fame kanaal kon niet gevonden worden!**");
		await _messageServiceMock!.DidNotReceive().ConfirmCommandExecuting(Arg.Any<IDiscordMessage>());
	}

	[TestMethod]
	public async Task HandleResetHof_ShouldSayNotAllowed_WhenMemberIsOnlyDeputy()
	{
		// Arrange.
		SetCommand("ResetHOF", DeputyRoleId);

		// Act.
		await _commands!.HandleResetHof(_ctxMock!);

		// Assert.
		await _messageServiceMock!.Received(1).SayTheUserIsNotAllowed(_channelMock!);
		_guildMock!.DidNotReceiveWithAnyArgs().GetChannel(default);
	}

	[TestMethod]
	public async Task HandleRemovePlayerFromHOF_ShouldRemovePlayerFromEveryTierMessage()
	{
		// Arrange.
		SetCommand("RemovePlayerHOF", DeputyRoleId);
		IDiscordChannel hofChannel = SetupHallOfFameChannel();
		IDiscordMessage tier7Message = Substitute.For<IDiscordMessage>();
		hofChannel.GetMessagesAsync(100).Returns([tier7Message]);
		_hallOfFameServiceMock!.GetTierMessages(Arg.Any<int>(), Arg.Any<IReadOnlyList<IDiscordMessage>>()).Returns([]);
		_hallOfFameServiceMock!.GetTierMessages(7, Arg.Any<IReadOnlyList<IDiscordMessage>>()).Returns([tier7Message]);
		string storedName = "bad" + Constants.UNDERSCORE_REPLACEMENT_CHAR + "player";
		_hallOfFameServiceMock!.ConvertHOFMessageToTupleListAsync(tier7Message, 7).Returns(
		[
			new("Tiger", [Hof("good", "Tiger", 2000, 7), Hof(storedName, "Tiger", 1000, 7)]),
			new("Panther", [Hof(storedName, "Panther", 1500, 7)]),
		]);

		// Act.
		await _commands!.HandleRemovePlayerFromHOF(_ctxMock!, "bad_player");

		// Assert.
		await _hallOfFameServiceMock!.Received(1).EditHOFMessage(tier7Message, Arg.Is<List<Tuple<string, List<TankHof>>>>(tanks =>
			tanks!.Count == 1 && tanks[0].Item1 == "Tiger" && tanks[0].Item2.Count == 1 && tanks[0].Item2[0].Speler == "good"));
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", Arg.Is<string>(s => s!.StartsWith("**" + storedName + " werd verwijdert uit tier ")));
		await _messageServiceMock!.Received(1).ConfirmCommandExecuted(_messageMock!);
	}

	[TestMethod]
	public async Task HandleRemovePlayerFromHOF_ShouldSayPlayerNotFound_WhenNameDoesNotOccur()
	{
		// Arrange.
		SetCommand("RemovePlayerHOF", DiscordAdminRoleId);
		IDiscordChannel hofChannel = SetupHallOfFameChannel();
		IDiscordMessage tier7Message = Substitute.For<IDiscordMessage>();
		hofChannel.GetMessagesAsync(100).Returns([tier7Message]);
		_hallOfFameServiceMock!.GetTierMessages(Arg.Any<int>(), Arg.Any<IReadOnlyList<IDiscordMessage>>()).Returns([]);
		_hallOfFameServiceMock!.GetTierMessages(7, Arg.Any<IReadOnlyList<IDiscordMessage>>()).Returns([tier7Message]);
		_hallOfFameServiceMock!.ConvertHOFMessageToTupleListAsync(tier7Message, 7).Returns([new("Tiger", [Hof("good", "Tiger", 2000, 7)])]);

		// Act.
		await _commands!.HandleRemovePlayerFromHOF(_ctxMock!, "Good"); // Names are case-sensitive.

		// Assert.
		await _hallOfFameServiceMock!.DidNotReceiveWithAnyArgs().EditHOFMessage(default!, default!);
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", "**Persoon met `Good` als naam komt niet voor in de HOF.**");
	}

	[TestMethod]
	public async Task HandleRenamePlayerHOF_ShouldRenamePlayerInEveryTierMessage()
	{
		// Arrange.
		SetCommand("RenamePlayerHOF", DeputyRoleId);
		IDiscordChannel hofChannel = SetupHallOfFameChannel();
		IDiscordMessage tier8Message = Substitute.For<IDiscordMessage>();
		IDiscordMessage tier10Message = Substitute.For<IDiscordMessage>();
		hofChannel.GetMessagesAsync(100).Returns([tier8Message, tier10Message]);
		_hallOfFameServiceMock!.GetTierMessages(Arg.Any<int>(), Arg.Any<IReadOnlyList<IDiscordMessage>>()).Returns([]);
		_hallOfFameServiceMock!.GetTierMessages(8, Arg.Any<IReadOnlyList<IDiscordMessage>>()).Returns([tier8Message]);
		_hallOfFameServiceMock!.GetTierMessages(10, Arg.Any<IReadOnlyList<IDiscordMessage>>()).Returns([tier10Message]);
		_hallOfFameServiceMock!.ConvertHOFMessageToTupleListAsync(tier8Message, 8).Returns([new("Tiger II", [Hof("old", "Tiger II", 2000, 8)])]);
		_hallOfFameServiceMock!.ConvertHOFMessageToTupleListAsync(tier10Message, 10).Returns([new("IS-7", [Hof("someone", "IS-7", 4000, 10), Hof("old", "IS-7", 3000, 10)])]);

		// Act.
		await _commands!.HandleRenamePlayerHOF(_ctxMock!, "old", "new_name");

		// Assert.
		string newName = "new" + Constants.UNDERSCORE_REPLACEMENT_CHAR + "name";
		await _hallOfFameServiceMock!.Received(1).EditHOFMessage(tier8Message, Arg.Is<List<Tuple<string, List<TankHof>>>>(tanks =>
			tanks![0].Item2[0].Speler == newName));
		await _hallOfFameServiceMock!.Received(1).EditHOFMessage(tier10Message, Arg.Is<List<Tuple<string, List<TankHof>>>>(tanks =>
			tanks![0].Item2[0].Speler == "someone" && tanks[0].Item2[1].Speler == newName));
		await _messageServiceMock!.Received(2).SendMessage(_channelMock!, _memberMock!, "TestGuild", Arg.Is<string>(s => s!.StartsWith("**old werd verandert naar " + newName + " in tier ")));
	}

	[TestMethod]
	public async Task HandleRenamePlayerHOF_ShouldSayPlayerNotFound_WhenNameDoesNotOccur()
	{
		// Arrange.
		SetCommand("RenamePlayerHOF", DeputyRoleId);
		IDiscordChannel hofChannel = SetupHallOfFameChannel();
		hofChannel.GetMessagesAsync(100).Returns([]);
		_hallOfFameServiceMock!.GetTierMessages(Arg.Any<int>(), Arg.Any<IReadOnlyList<IDiscordMessage>>()).Returns([]);

		// Act.
		await _commands!.HandleRenamePlayerHOF(_ctxMock!, "missing", "new");

		// Assert.
		await _hallOfFameServiceMock!.DidNotReceiveWithAnyArgs().EditHOFMessage(default!, default!);
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", "**Persoon met `missing` als naam komt niet voor in de HOF.**");
	}

	/// <summary>
	/// Only DiscordAdmin and Deputy may edit players in the Hall Of Fame.
	/// </summary>
	[TestMethod]
	[DataRow("RemovePlayerHOF", DeputyRoleId, true)]
	[DataRow("RemovePlayerHOF", DiscordAdminRoleId, true)]
	[DataRow("RemovePlayerHOF", AdministratorRoleId, false)]
	[DataRow("RemovePlayerHOF", TournamentDirectorsRoleId, false)]
	[DataRow("RemovePlayerHOF", NlbeRoleId, false)]
	[DataRow("RenamePlayerHOF", DeputyRoleId, true)]
	[DataRow("RenamePlayerHOF", DiscordAdminRoleId, true)]
	[DataRow("RenamePlayerHOF", AdministratorRoleId, false)]
	[DataRow("RenamePlayerHOF", TournamentDirectorsRoleId, false)]
	[DataRow("RenamePlayerHOF", NlbeRoleId, false)]
	public async Task HofEditCommands_AreOnlyAllowedForDiscordAdminAndDeputy(string command, ulong roleId, bool allowed)
	{
		// Arrange.
		SetCommand(command, roleId);
		IDiscordChannel hofChannel = SetupHallOfFameChannel();
		hofChannel.GetMessagesAsync(100).Returns([]);
		_hallOfFameServiceMock!.GetTierMessages(Arg.Any<int>(), Arg.Any<IReadOnlyList<IDiscordMessage>>()).Returns([]);

		// Act.
		if (command == "RemovePlayerHOF")
		{
			await _commands!.HandleRemovePlayerFromHOF(_ctxMock!, "player");
		}
		else
		{
			await _commands!.HandleRenamePlayerHOF(_ctxMock!, "player", "other");
		}

		// Assert.
		await _messageServiceMock!.Received(allowed ? 0 : 1).SayTheUserIsNotAllowed(_channelMock!);
		await _messageServiceMock!.Received(allowed ? 1 : 0).ConfirmCommandExecuting(_messageMock!);
	}

	private void SetCommand(string name, params ulong[] roleIds)
	{
		IDiscordCommand commandMock = Substitute.For<IDiscordCommand>();
		commandMock.Name.Returns(name);
		_ctxMock!.Command.Returns(commandMock);

		List<IDiscordRole> roles = [];
		foreach (ulong roleId in roleIds)
		{
			IDiscordRole role = Substitute.For<IDiscordRole>();
			role.Id.Returns(roleId);
			roles.Add(role);
		}
		_memberMock!.Roles.Returns(roles);
	}

	private IDiscordChannel SetupHallOfFameChannel()
	{
		IDiscordChannel hofChannel = Substitute.For<IDiscordChannel>();
		_guildMock!.GetChannel(_options!.Value.ChannelIds.HallOfFame).Returns(hofChannel);
		return hofChannel;
	}

	private static IDiscordMessage CreateEmbedMessage(string title)
	{
		IDiscordEmbed embed = Substitute.For<IDiscordEmbed>();
		embed.Title.Returns(title);
		IDiscordMessage message = Substitute.For<IDiscordMessage>();
		message.Pinned.Returns(false);
		message.Embeds.Returns([embed]);
		return message;
	}

	private string EmojiOf(int tier)
	{
		return _discordMessageUtilsMock!.GetDiscordEmoji(Emoj.GetName(tier))!.ToString()!;
	}

	private static TankHof Hof(string player, string tank, int damage, int tier)
	{
		return new($"https://replays/{player}/{tank}", player, tank, damage, tier);
	}
}
