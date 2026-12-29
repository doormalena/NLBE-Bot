namespace NLBE_Bot.Tests.Services;

using DSharpPlus;
using DSharpPlus.Exceptions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NLBE_Bot.Commands;
using NLBE_Bot.Configuration;
using NLBE_Bot.Helpers;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Models;
using NLBE_Bot.Services;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using NSubstitute.Extensions;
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
	private IVehiclesRepository? _vehiclesRepositoryMock;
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
	private ICatchUpService? _catchUpServiceMock;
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
		_vehiclesRepositoryMock = Substitute.For<IVehiclesRepository>();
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
		_catchUpServiceMock = Substitute.For<ICatchUpService>();

		_commands = new BotCommands(
			_discordClientMock,
			_loggerMock,
			_options,
			_discordMessageUtilsMock,
			new BotRuntime(_botStateMock, _catchUpServiceMock, new FixedTimeProvider(DateTimeOffset.UnixEpoch)),
			new BotServices(_messageServiceMock, _userServiceMock, _clanServiceMock, _mapServiceMock, _tournamentServiceMock, _hallOfFameServiceMock, _weeklyEventServiceMock),
			new WotbLookups(_accountsRepositoryMock, _clansRepositoryMock, _blitzstarsServiceMock, _vehiclesRepositoryMock)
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
			Arg.Is<string>(s => s!.Contains("https://eu.wargaming.net/shop/redeem/")), MessageSeverity.Information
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
		await _messageServiceMock!.Received(1).ConfirmCommandExecuted(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandFailed(default!);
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
		VerifyLogged(LogLevel.Information, "Clan not shown: the details of clan  (42) could not be loaded.");
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandExecuted(default!);
	}

	[TestMethod]
	public async Task HandleClan_SaysNoResults_WhenNoClanIsFound()
	{
		// Arrange.
		SetCommand("Clan");
		_clanServiceMock!.SearchForClan(_channelMock!, _memberMock!, "TestGuild", "XYZ", false, Arg.Any<IDiscordUser>()).Returns((WotbClanListItem?) null);

		// Act.
		await _commands!.HandleClan(_ctxMock!, "XYZ");

		// Assert.
		await _messageServiceMock!.Received(1).SayNoResults(_channelMock!, "Geen clan gevonden met deze naam");
		VerifyLogged(LogLevel.Information, "Clan not shown: no clan found for XYZ.");
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandExecuted(default!);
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
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", "**GebruikersID (`123`) kon niet gevonden worden!**", MessageSeverity.Warning);
		VerifyLogged(LogLevel.Information, "Player info not shown: no player with ID 123.");
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandExecuted(default!);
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
		_mapServiceMock!.GetAllMaps().Returns(maps);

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
		_mapServiceMock!.GetAllMaps().Returns(maps);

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
			{ "Canyon", new MapInfo { Name = "Canyon", ImageUrl = "https://example.com/canyon.png", PageUrl = "https://maps.example/canyon/" } }
		};
		_mapServiceMock!.GetAllMaps().Returns(maps);

		// Act.
		await _commands!.HandleMapLoader(_ctxMock, "Canyon");

		// Assert.
		await _messageServiceMock!.Received().CreateEmbed(_channelMock!, Arg.Is<EmbedOptions>(e =>
			e!.Title == "Canyon" &&
			e.Url == "https://maps.example/canyon/" &&
			e.Description == "[Bekijk de map in 3D op BlitzInfo](https://maps.example/canyon/)" &&
			e.Thumbnail == "https://example.com/canyon.png"));
		await _messageServiceMock!.Received(1).ConfirmCommandExecuted(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandFailed(default!);
	}

	[TestMethod]
	public async Task HandleMapLoader_ShowsThePictureWithoutALink_WhenTheMapHasNoPage()
	{
		// Arrange.
		IDiscordCommand commandMock = Substitute.For<IDiscordCommand>();
		commandMock.Name.Returns("Map");
		_ctxMock!.Command.Returns(commandMock);
		_mapServiceMock!.GetAllMaps().Returns(new Dictionary<string, MapInfo>
		{
			["Canyon"] = new MapInfo { Name = "Canyon", ImageUrl = "https://example.com/canyon.png" }
		});

		// Act.
		await _commands!.HandleMapLoader(_ctxMock, "Canyon");

		// Assert.
		await _messageServiceMock!.Received(1).CreateEmbed(_channelMock!, Arg.Is<EmbedOptions>(e =>
			e!.Url.Length == 0 && e.Description.Length == 0 && e.Thumbnail == "https://example.com/canyon.png"));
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
		_mapServiceMock!.GetAllMaps().Returns(maps);

		// Act.
		await _commands!.HandleMapLoader(_ctxMock!, "UnknownMap");

		// Assert.
		await _messageServiceMock!.Received().CreateEmbed(_channelMock!, Arg.Is<EmbedOptions>(e =>
			e!.Title!.Contains("kon niet gevonden worden") && e.Severity == MessageSeverity.Warning));
		VerifyLogged(LogLevel.Information, "Map UnknownMap not found.");
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandExecuted(default!);
	}

	[TestMethod]
	public async Task HandleMapLoader_ShouldConfirmExecutionLifecycle()
	{
		// Arrange.
		IDiscordCommand commandMock = Substitute.For<IDiscordCommand>();
		commandMock.Name.Returns("Map");
		_ctxMock!.Command.Returns(commandMock);

		_mapServiceMock!.GetAllMaps().Returns([]);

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
	public async Task HandleHof_ShouldListPlayersWithEqualCountsByName()
	{
		// Arrange.
		SetCommand("hof", NlbeRoleId);
		_hallOfFameServiceMock!.GetTankHofsPerPlayer(_guildMock!).Returns(
		[
			new("Zed", [Hof("Zed", "Tiger", 1000, 7)]),
			new("Bob", [Hof("Bob", "Tiger", 1000, 7)]),
			new("Anna", [Hof("Anna", "Tiger", 1000, 7)]),
			new("Top", [Hof("Top", "Tiger", 1000, 7), Hof("Top", "IS-7", 3000, 10)]),
		]);

		// Act.
		await _commands!.HandleHof(_ctxMock!);

		// Assert.
		await _messageServiceMock!.Received(1).CreateEmbed(_channelMock!, Arg.Is<EmbedOptions>(e =>
			e!.Description!.IndexOf("Top") < e.Description.IndexOf("Anna") &&
			e.Description.IndexOf("Anna") < e.Description.IndexOf("Bob") &&
			e.Description.IndexOf("Bob") < e.Description.IndexOf("Zed")));
	}

	[TestMethod]
	public async Task RunCommandAsync_DoesNotRun_WhenTheCommandHasNoMember()
	{
		// Arrange.
		IDiscordCommand commandMock = Substitute.For<IDiscordCommand>();
		commandMock.Name.Returns("Bonuscode");
		_ctxMock!.Command.Returns(commandMock);
		_ctxMock.Member.Returns((IDiscordMember?) null);

		// Act.
		await _commands!.HandleBonusCode(_ctxMock);

		// Assert.
		VerifyLogged(LogLevel.Warning, "Command Bonuscode not run: it was not sent by a member of the server.");
		await _messageServiceMock!.DidNotReceive().ConfirmCommandExecuting(Arg.Any<IDiscordMessage>());
	}

	[TestMethod]
	public async Task RunCommandAsync_LogsStartAndFinish_WhenCommandRuns()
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
		_loggerMock!.Received(1).BeginScope(Arg.Is<Dictionary<string, object>>(s => (string) s![LoggingScopes.EventKey] == "Command" && (string) s[LoggingScopes.CommandKey] == "Bonuscode"));
		VerifyLogged(LogLevel.Information, "Command Bonuscode started by user");
		VerifyLogged(LogLevel.Information, "Command Bonuscode finished in");
	}

	[TestMethod]
	public async Task HandleTournaments_SaysHowManyAreAvailable_WhenNumberIsTooHigh()
	{
		// Arrange.
		SetCommand("Tournaments", TournamentDirectorsRoleId);
		_tournamentServiceMock!.InitialiseTournaments(false).Returns(Task.FromResult<List<WotbTournamentInfo>>([]));

		// Act.
		await _commands!.HandleTournaments(_ctxMock!, "3");

		// Assert.
		await _tournamentServiceMock.DidNotReceive().ShowTournamentInfo(Arg.Any<IDiscordChannel>(), Arg.Any<WotbTournamentInfo>(), Arg.Any<string>());
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", Arg.Is<string>(s => s!.Contains("Er zijn maar 0 toernooien beschikbaar.")), MessageSeverity.Warning);
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandExecuted(default!);
	}

	[TestMethod]
	public async Task HandleTournament_FailsWithoutStarting_WhenTheSignUpChannelIsMissing()
	{
		// Arrange.
		SetCommand("Tournament", TournamentDirectorsRoleId);
		_guildMock!.GetChannel(_options!.Value.ChannelIds.TournamentSignUp).Returns((IDiscordChannel?) null);

		// Act.
		await _commands!.HandleTournament(_ctxMock!, "", "Morgen 20u", "6");

		// Assert.
		await _messageServiceMock!.DidNotReceive().ConfirmCommandExecuting(Arg.Any<IDiscordMessage>());
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandExecuted(default!);
	}

	[TestMethod]
	public async Task HandleRemovePlayerFromHOF_FailsWithoutStarting_WhenTheHallOfFameChannelIsMissing()
	{
		// Arrange.
		SetCommand("RemovePlayerHOF", DiscordAdminRoleId);
		_guildMock!.GetChannel(_options!.Value.ChannelIds.HallOfFame).Returns((IDiscordChannel?) null);

		// Act.
		await _commands!.HandleRemovePlayerFromHOF(_ctxMock!, "Tiger");

		// Assert.
		await _messageServiceMock!.DidNotReceive().ConfirmCommandExecuting(Arg.Any<IDiscordMessage>());
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandExecuted(default!);
	}

	[TestMethod]
	public async Task HandleRenamePlayerHOF_FailsWithoutStarting_WhenTheHallOfFameChannelIsMissing()
	{
		// Arrange.
		SetCommand("RenamePlayerHOF", DiscordAdminRoleId);
		_guildMock!.GetChannel(_options!.Value.ChannelIds.HallOfFame).Returns((IDiscordChannel?) null);

		// Act.
		await _commands!.HandleRenamePlayerHOF(_ctxMock!, "Tiger", "Panther");

		// Assert.
		await _messageServiceMock!.DidNotReceive().ConfirmCommandExecuting(Arg.Any<IDiscordMessage>());
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandExecuted(default!);
	}

	[TestMethod]
	public async Task HandleWeekly_FailsWithoutStarting_WhenTheWeeklyEventChannelIsMissing()
	{
		// Arrange.
		SetCommand("Weekly", AdministratorRoleId);
		_guildMock!.GetChannel(_options!.Value.ChannelIds.WeeklyEvent).Returns((IDiscordChannel?) null);

		// Act.
		await _commands!.HandleWeekly(_ctxMock!, "Tiger");

		// Assert.
		await _messageServiceMock!.DidNotReceive().ConfirmCommandExecuting(Arg.Any<IDiscordMessage>());
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandExecuted(default!);
	}

	[TestMethod]
	public async Task HandleTournament_PostsSignUpWithTierEmojis_WhenTiersAreValid()
	{
		// Arrange.
		SetCommand("Tournament", TournamentDirectorsRoleId);
		IDiscordChannel signUpChannel = SetupChannel(501, (o, id) => o.TournamentSignUp = id);
		_memberMock!.DisplayName.Returns("[TAG] Organizer_1");
		_tournamentServiceMock!.CheckIfAllWithinRange(Arg.Any<string[]>(), 1, 10).Returns(true);

		// Act.
		await _commands!.HandleTournament(_ctxMock!, "", "Morgen 20u", "6", "8");

		// Assert.
		await _messageServiceMock!.Received(1).CreateEmbed(signUpChannel, Arg.Is<EmbedOptions>(o =>
			o.Title == "Toernooi" &&
			o.Emojis.Count == 2 &&
			o.Fields[0].Value == "Quick Tournament" &&
			o.Fields[1].Value == "Morgen 20u" &&
			o.Fields[2].Value == @"\[TAG\] Organizer\_1"));
		await _messageServiceMock!.Received(1).ConfirmCommandExecuted(_messageMock!);
		await _messageServiceMock!.Received(1).ConfirmCommandExecuted(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandFailed(default!);
	}

	[TestMethod]
	[DataRow("11", false, "**De tiers moeten groter dan 0 en maximum 10 zijn!**", DisplayName = "Tier out of range")]
	[DataRow("x", true, "**Je moet als tiers getallen opgeven!**", DisplayName = "Tier is not a number")]
	[DataRow("", true, "**Je moet minstens één tier geven!**", DisplayName = "No tiers")]
	public async Task HandleTournament_ExplainsProblemWithoutPosting_WhenTiersAreInvalid(string tiers, bool inRange, string expectedMessage)
	{
		// Arrange.
		SetCommand("Tournament", TournamentDirectorsRoleId);
		IDiscordChannel signUpChannel = SetupChannel(501, (o, id) => o.TournamentSignUp = id);
		_tournamentServiceMock!.CheckIfAllWithinRange(Arg.Any<string[]>(), 1, 10).Returns(inRange);
		string[] tierArguments = tiers.Length > 0 ? tiers.Split(' ') : [];

		// Act.
		await _commands!.HandleTournament(_ctxMock!, "", "Morgen 20u", tierArguments);

		// Assert.
		await _messageServiceMock!.DidNotReceive().CreateEmbed(signUpChannel, Arg.Any<EmbedOptions>());
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", expectedMessage, MessageSeverity.Warning);
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandExecuted(default!);
	}

	[TestMethod]
	public async Task HandleTagTeams_MentionsParticipantsWithText_WhenTeamsAreLoaded()
	{
		// Arrange.
		SetCommand("TagTeams", TournamentDirectorsRoleId);
		List<Tier> tiers = [new Tier()];
		_tournamentServiceMock!.ReadTeams(_channelMock!, _memberMock!, "TestGuild", Arg.Any<string[]>()).Returns(tiers);
		_tournamentServiceMock!.GetIndividualParticipants(tiers, _guildMock!).Returns([]);
		_tournamentServiceMock!.GetMentions(Arg.Any<List<Tuple<ulong, string>>>(), _guildMock!.Id).Returns(["@a", "@b"]);

		// Act.
		await _commands!.HandleTagTeams(_ctxMock!, "Klaar", "voor", "de", "start");

		// Assert.
		await _channelMock!.Received(1).DeleteMessageAsync(_messageMock!);
		await _channelMock!.Received(1).SendMessageAsync("**@a @b**", EmbedArg.Is(MessageSeverity.Information, "Klaar voor de start"));
	}

	[TestMethod]
	[DataRow(true, false, "**De teams konden niet geladen worden.**", DisplayName = "Teams not loaded")]
	[DataRow(false, true, "**De mentions konden niet geladen worden.**", DisplayName = "Mentions not loaded")]
	[DataRow(false, false, "**Er konden geen mentions geladen worden.**", DisplayName = "No participants")]
	public async Task HandleTagTeams_ExplainsWhy_WhenNobodyCanBeTagged(bool teamsMissing, bool mentionsMissing, string expectedMessage)
	{
		// Arrange.
		SetCommand("TagTeams", TournamentDirectorsRoleId);
		List<Tier> tiers = [new Tier()];
		_tournamentServiceMock!.ReadTeams(_channelMock!, _memberMock!, "TestGuild", Arg.Any<string[]>()).Returns(teamsMissing ? null : tiers);
		_tournamentServiceMock!.GetIndividualParticipants(tiers, _guildMock!).Returns([]);
		_tournamentServiceMock!.GetMentions(Arg.Any<List<Tuple<ulong, string>>>(), _guildMock!.Id).Returns(mentionsMissing ? null : []);

		// Act.
		await _commands!.HandleTagTeams(_ctxMock!);

		// Assert.
		await _channelMock!.DidNotReceiveWithAnyArgs().SendMessageAsync(default!, default!);
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", expectedMessage, mentionsMissing ? MessageSeverity.Error : MessageSeverity.Warning);
	}

	[TestMethod]
	public async Task HandleTeams_ShowsTeamsPerTierAndAllParticipants_WhenTeamsAreLoaded()
	{
		// Arrange.
		SetCommand("Teams", NlbeRoleId);
		Tier tier8 = new()
		{
			TierNummer = ":eight:",
			Index = 8,
			Organisator = "Organizer"
		};
		tier8.AddDeelnemer("Stored name", 1);
		Tier tier10 = new()
		{
			TierNummer = ":unknown:"
		};
		tier10.AddDeelnemer("Other", 2);
		List<Tier> tiers = [tier8, tier10];
		IDiscordMember participant = Substitute.For<IDiscordMember>();
		participant.DisplayName.Returns("[TAG] Player_One");
		_guildMock!.GetMemberAsync(1).Returns(participant);
		_guildMock!.GetMemberAsync(2).Returns((IDiscordMember?) null);
		_tournamentServiceMock!.ReadTeams(_channelMock!, _memberMock!, "TestGuild", Arg.Any<string[]>()).Returns(tiers);
		_tournamentServiceMock!.GetIndividualParticipants(tiers, _guildMock).Returns([new(1, "[TAG] Player_One"), new(2, "Other")]);

		// Act.
		await _commands!.HandleTeams(_ctxMock!);

		// Assert.
		await _messageServiceMock!.Received(1).CreateEmbed(_channelMock!, Arg.Is<EmbedOptions>(o =>
			o.Title == "Teams" &&
			o.Description == "Organisator: Organizer" &&
			o.Fields.Count == 3 &&
			o.Fields[0].Name == "Tier VIII" && o.Fields[0].Value.Contains(@"1. \[TAG\] Player\_One") &&
			o.Fields[1].Name == "Tier :unknown:" && o.Fields[1].Value.Contains("1. Other") &&
			o.Fields[2].Name == "Alle deelnemers (2):" && o.Fields[2].Value.Contains(@"\[TAG\] Player\_One")));
		await _messageServiceMock!.Received(1).ConfirmCommandExecuted(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandFailed(default!);
	}

	[TestMethod]
	public async Task HandleTeams_SaysTeamsCouldNotBeLoaded_WhenReadingFails()
	{
		// Arrange.
		SetCommand("Teams", NlbeRoleId);
		_tournamentServiceMock!.ReadTeams(_channelMock!, _memberMock!, "TestGuild", Arg.Any<string[]>()).Returns((List<Tier>?) null);

		// Act.
		await _commands!.HandleTeams(_ctxMock!);

		// Assert.
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().CreateEmbed(default!, default!);
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", "**De teams konden niet geladen worden.**", MessageSeverity.Warning);
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandExecuted(default!);
	}

	[TestMethod]
	public async Task HandleRespond_AddsReactionToRequestedMessage_WhenEmojiExists()
	{
		// Arrange.
		SetCommand("React", DeputyRoleId);
		IDiscordMessage first = Substitute.For<IDiscordMessage>();
		IDiscordMessage second = Substitute.For<IDiscordMessage>();
		SetupNamedChannel("polls", 900, first, second);

		// Act.
		await _commands!.HandleRespond(_ctxMock!, "polls", 2, ":tada:");

		// Assert.
		await first.DidNotReceiveWithAnyArgs().CreateReactionAsync(default!);
		await second.Received(1).CreateReactionAsync(Arg.Any<IDiscordEmoji>());
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", "**Reactie(:tada:) van bericht(2) in kanaal(polls) is toegevoegd!**", MessageSeverity.Information);
	}

	[TestMethod]
	public async Task HandleRespond_SaysNotAnEmoji_WhenEmojiDoesNotExist()
	{
		// Arrange.
		SetCommand("React", DeputyRoleId);
		IDiscordMessage message = Substitute.For<IDiscordMessage>();
		SetupNamedChannel("polls", 900, message);

		// Act.
		await _commands!.HandleRespond(_ctxMock!, "polls", 1, "notanemoji");

		// Assert.
		await message.DidNotReceiveWithAnyArgs().CreateReactionAsync(default!);
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", "**De emoji(notanemoji) geen bestaande emoji!**", MessageSeverity.Warning);
		VerifyLogged(LogLevel.Information, "Reaction not added: notanemoji is not an emoji.");
	}

	[TestMethod]
	public async Task HandleRespond_ReportsFailure_WhenReactionCannotBeAdded()
	{
		// Arrange.
		SetCommand("React", DeputyRoleId);
		IDiscordMessage message = Substitute.For<IDiscordMessage>();
		message.CreateReactionAsync(Arg.Any<IDiscordEmoji>()).Returns(Task.FromException(new InvalidOperationException("Missing permissions")));
		SetupNamedChannel("polls", 900, message);

		// Act.
		await _commands!.HandleRespond(_ctxMock!, "polls", 1, ":tada:");

		// Assert.
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", "**Kon geen reactie(:tada:) toevoegen bij bericht(1) in kanaal(polls)!**", MessageSeverity.Error);
	}

	[TestMethod]
	public async Task HandleRemoveResponse_RemovesReactionFromRequestedMessage_WhenEmojiExists()
	{
		// Arrange.
		SetCommand("RemoveReaction", DeputyRoleId);
		SetupChannel(502, (o, id) => o.TournamentLog = id);
		IDiscordMessage message = Substitute.For<IDiscordMessage>();
		message.GetReactionsAsync(Arg.Any<IDiscordEmoji>()).Returns([]);
		SetupNamedChannel("polls", 900, message);

		// Act.
		await _commands!.HandleRemoveResponse(_ctxMock!, "polls", "1", ":tada:");

		// Assert.
		await message.Received(1).DeleteReactionsEmojiAsync(Arg.Any<IDiscordEmoji>());
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", "**Reactie(:tada:) van bericht(1) in kanaal(polls) is verwijderd!**", MessageSeverity.Information);
	}

	[TestMethod]
	[DataRow("polls", "1", "notanemoji", "**Het gegeven emoji is geen bestaande emoji!**", DisplayName = "Unknown emoji")]
	[DataRow("unknown", "1", ":tada:", "**Kanaal kon niet gevonden worden.**", DisplayName = "Unknown channel")]
	[DataRow("polls", "0", ":tada:", "**Dat getal is te klein, het moet groter dan 0 zijn!**", DisplayName = "Number too small")]
	[DataRow("polls", "one", ":tada:", "**Dat getal is geen bruikbaar getal!**", DisplayName = "Not a number")]
	public async Task HandleRemoveResponse_ExplainsProblem_WhenInputIsInvalid(string channelName, string messageNumber, string emoji, string expectedMessage)
	{
		// Arrange.
		SetCommand("RemoveReaction", DeputyRoleId);
		SetupChannel(502, (o, id) => o.TournamentLog = id);
		IDiscordMessage message = Substitute.For<IDiscordMessage>();
		SetupNamedChannel("polls", 900, message);

		// Act.
		await _commands!.HandleRemoveResponse(_ctxMock!, channelName, messageNumber, emoji);

		// Assert.
		await message.DidNotReceiveWithAnyArgs().DeleteReactionsEmojiAsync(default!);
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", expectedMessage, MessageSeverity.Warning);
	}

	[TestMethod]
	[DataRow("0")]
	[DataRow("one")]
	public async Task HandleRemoveResponse_LogsInvalidNumber_WhenMessageNumberIsNotPositive(string messageNumber)
	{
		// Arrange.
		SetCommand("RemoveReaction", DeputyRoleId);
		SetupChannel(502, (o, id) => o.TournamentLog = id);

		// Act.
		await _commands!.HandleRemoveResponse(_ctxMock!, "polls", messageNumber, ":tada:");

		// Assert.
		VerifyLogged(LogLevel.Information, $"Reaction not removed: {messageNumber} is not a valid message number.");
	}

	[TestMethod]
	public async Task HandleRemoveResponse_LogsWarning_WhenTournamentSignUpMessagesCannotBeReloaded()
	{
		// Arrange.
		SetCommand("RemoveReaction", DeputyRoleId);
		SetupChannel(502, (o, id) => o.TournamentLog = id);
		_options!.Value.ChannelIds.TournamentSignUp = 900;
		IDiscordMessage message = Substitute.For<IDiscordMessage>();
		message.GetReactionsAsync(Arg.Any<IDiscordEmoji>()).Returns([]);
		IDiscordChannel signUpChannel = Substitute.For<IDiscordChannel>();
		signUpChannel.Name.Returns("toernooi-aanmelden");
		signUpChannel.Id.Returns(900UL);
		InvalidOperationException ex = new("Discord is down");
		signUpChannel.GetMessagesAsync(Arg.Any<int>()).Returns(_ => [message], _ => throw ex);
		_guildMock!.Channels.Returns(new Dictionary<ulong, IDiscordChannel> { { 900, signUpChannel } });

		// Act.
		await _commands!.HandleRemoveResponse(_ctxMock!, "toernooi-aanmelden", "1", ":tada:");

		// Assert.
		await message.Received(1).DeleteReactionsEmojiAsync(Arg.Any<IDiscordEmoji>());
		_loggerMock!.Received(1).Log(LogLevel.Warning, Arg.Any<EventId>(), Arg.Is<object>(o => o!.ToString()! == "Could not load the messages of toernooi-aanmelden to update the tournament log."), ex, Arg.Any<Func<object, Exception?, string>>());
		VerifyLogged(LogLevel.Information, "Tournament log not updated: message 1 not found in toernooi-aanmelden.");
	}

	[TestMethod]
	public async Task HandleRespond_SaysChannelNotFoundAndFails_WhenNoChannelHasTheName()
	{
		// Arrange.
		SetCommand("React", DeputyRoleId);
		SetupNamedChannel("polls", 900, Substitute.For<IDiscordMessage>());

		// Act.
		await _commands!.HandleRespond(_ctxMock!, "unknown", 1, ":tada:");

		// Assert.
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", "**Kanaal(unknown) kon niet gevonden worden.**", MessageSeverity.Warning);
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandExecuted(default!);
		VerifyLogged(LogLevel.Information, "Reaction not added: channel unknown not found.");
	}

	[TestMethod]
	[DataRow(0)]
	[DataRow(-2)]
	public async Task HandleRespond_SaysNumberTooSmallAndFails_WhenTheMessageNumberIsNotPositive(int messageNumber)
	{
		// Arrange.
		SetCommand("React", DeputyRoleId);
		IDiscordMessage message = Substitute.For<IDiscordMessage>();
		SetupNamedChannel("polls", 900, message);

		// Act.
		await _commands!.HandleRespond(_ctxMock!, "polls", messageNumber, ":tada:");

		// Assert.
		await message.DidNotReceiveWithAnyArgs().CreateReactionAsync(default!);
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", "**Dat getal is te klein, het moet groter dan 0 zijn!**", MessageSeverity.Warning);
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandExecuted(default!);
		VerifyLogged(LogLevel.Information, $"Reaction not added: {messageNumber} is not a valid message number.");
	}

	[TestMethod]
	public async Task HandleRespond_SaysMessageDoesNotExistAndFails_WhenTheChannelHasFewerMessages()
	{
		// Arrange.
		SetCommand("React", DeputyRoleId);
		IDiscordMessage message = Substitute.For<IDiscordMessage>();
		SetupNamedChannel("polls", 900, message);

		// Act.
		await _commands!.HandleRespond(_ctxMock!, "polls", 3, ":tada:");

		// Assert.
		await message.DidNotReceiveWithAnyArgs().CreateReactionAsync(default!);
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", "**Bericht(3) bestaat niet in kanaal(polls).**", MessageSeverity.Warning);
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandExecuted(default!);
		VerifyLogged(LogLevel.Information, "Reaction not added: polls has only 1 message(s), message 3 requested.");
	}

	[TestMethod]
	public async Task HandleRespond_ConfirmsExecuted_WhenTheReactionIsAdded()
	{
		// Arrange.
		SetCommand("React", DeputyRoleId);
		SetupNamedChannel("polls", 900, Substitute.For<IDiscordMessage>());

		// Act.
		await _commands!.HandleRespond(_ctxMock!, "polls", 1, ":tada:");

		// Assert.
		await _messageServiceMock!.Received(1).ConfirmCommandExecuted(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandFailed(default!);
	}

	[TestMethod]
	public async Task HandleRemoveResponse_SaysTournamentLogChannelIsMissing_WhenTheTournamentLogChannelIsNotFound()
	{
		// Arrange.
		SetCommand("RemoveReaction", DeputyRoleId);
		_options!.Value.ChannelIds.TournamentLog = 502;
		_guildMock!.GetChannel(502).Returns((IDiscordChannel?) null);
		IDiscordMessage message = Substitute.For<IDiscordMessage>();
		SetupNamedChannel("polls", 900, message);

		// Act.
		await _commands!.HandleRemoveResponse(_ctxMock!, "polls", "1", ":tada:");

		// Assert.
		await message.DidNotReceiveWithAnyArgs().DeleteReactionsEmojiAsync(default!);
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", "**Het toernooi-logkanaal kon niet gevonden worden, dus de reactie is niet verwijderd.**", MessageSeverity.Warning);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandExecuting(default!);
		VerifyLogged(LogLevel.Warning, "Reaction not removed: the tournament log channel (502) was not found.");
	}

	[TestMethod]
	public async Task HandleTournaments_LogsAndExplains_WhenMoreThanOneValueIsGiven()
	{
		// Arrange.
		SetCommand("Tournaments", TournamentDirectorsRoleId);

		// Act.
		await _commands!.HandleTournaments(_ctxMock!, "1", "2");

		// Assert.
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", "**Je mag maar 1 extra waarde meegeven.**", MessageSeverity.Warning);
		VerifyLogged(LogLevel.Information, "Tournaments not shown: 2 values given, at most 1 allowed.");
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandExecuted(default!);
	}

	[TestMethod]
	public async Task HandleHelp_LogsAndExplains_WhenTheCommandDoesNotExist()
	{
		// Arrange.
		SetCommand("Help");
		ICommandsNextExtension commandsNext = Substitute.For<ICommandsNextExtension>();
		commandsNext.RegisteredCommands.Returns(new Dictionary<string, IDiscordCommand>());
		_ctxMock!.CommandsNext.Returns(commandsNext);

		// Act.
		await _commands!.HandleHelp(_ctxMock!, "unknown");

		// Assert.
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", "**Kan info voor unknown niet vinden omdat deze commando niet bestaat!**", MessageSeverity.Warning);
		VerifyLogged(LogLevel.Information, "Help not shown: command unknown does not exist.");
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandExecuted(default!);
	}

	[TestMethod]
	public async Task HandleHelp_LogsAndExplains_WhenMoreThanOneValueIsGiven()
	{
		// Arrange.
		SetCommand("Help");

		// Act.
		await _commands!.HandleHelp(_ctxMock!, "map", "list");

		// Assert.
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", "**Te veel parameters! Max 1 parameter!**", MessageSeverity.Warning);
		VerifyLogged(LogLevel.Information, "Help not shown: 2 values given, at most 1 allowed.");
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandExecuted(default!);
	}

	private void SetupVehicles(Dictionary<string, WotbVehicle>? vehicles)
	{
		_vehiclesRepositoryMock!.GetAllAsync().Returns(vehicles);
	}

	private static Dictionary<string, WotbVehicle> TigerVehicles()
	{
		return new() { { "1", new WotbVehicle { TankId = 1, Name = "Tiger II" } } };
	}

	[TestMethod]
	public async Task HandleWeekly_CreatesEventWithCanonicalTankNameAndClearsPendingWinner_WhenTankIsGiven()
	{
		// Arrange.
		SetCommand("Weekly", AdministratorRoleId);
		IDiscordChannel weeklyEventChannel = SetupChannel(503, (o, id) => o.WeeklyEvent = id);
		SetupVehicles(TigerVehicles());
		_weeklyEventServiceMock!.CreateNewWeeklyEvent("Tiger II", weeklyEventChannel).Returns(true);
		_botStateMock!.WeeklyEventWinner.Returns(new WeeklyEventWinner { UserId = 7 });

		// Act.
		await _commands!.HandleWeekly(_ctxMock!, "tiger", "ii");

		// Assert.
		await _weeklyEventServiceMock!.Received(1).CreateNewWeeklyEvent("Tiger II", weeklyEventChannel);
		_botStateMock!.Received(1).WeeklyEventWinner = null;
		await _memberMock!.DidNotReceiveWithAnyArgs().SendMessageAsync(default!);
		VerifyLogged(LogLevel.Information, "Cleared the pending weekly event winner 7: the event was started by");
		await _weeklyEventServiceMock!.Received(1).AnnounceNewWeeklyEventAsync(_guildMock!, "Tiger II", WeeklyEventChoice.Moderator);
		await _messageServiceMock!.Received(1).ConfirmCommandExecuted(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandFailed(default!);
	}

	[TestMethod]
	public async Task HandleWeekly_DoesNotTouchWinnerState_WhenNoWinnerIsPending()
	{
		// Arrange.
		SetCommand("Weekly", AdministratorRoleId);
		IDiscordChannel weeklyEventChannel = SetupChannel(503, (o, id) => o.WeeklyEvent = id);
		SetupVehicles(TigerVehicles());
		_weeklyEventServiceMock!.CreateNewWeeklyEvent("Tiger II", weeklyEventChannel).Returns(true);
		_botStateMock!.WeeklyEventWinner.Returns((WeeklyEventWinner?) null);

		// Act.
		await _commands!.HandleWeekly(_ctxMock!, "Tiger II");

		// Assert.
		_botStateMock!.DidNotReceive().WeeklyEventWinner = Arg.Any<WeeklyEventWinner?>();
	}

	[TestMethod]
	public async Task HandleWeekly_CreatesEventWithTheNameOfTheTank_WhenAnAliasIsGiven()
	{
		// Arrange.
		SetCommand("Weekly", AdministratorRoleId);
		IDiscordChannel weeklyEventChannel = SetupChannel(503, (o, id) => o.WeeklyEvent = id);
		SetupVehicles(new() { { "16897", new WotbVehicle { TankId = 16897, Name = "Object 140", Aliases = ["Obj. 140"] } } });

		// Act.
		await _commands!.HandleWeekly(_ctxMock!, "obj.", "140");

		// Assert.
		await _weeklyEventServiceMock!.Received(1).CreateNewWeeklyEvent("Object 140", weeklyEventChannel);
	}

	[TestMethod]
	public async Task HandleWeekly_NamesTheTanks_WhenTheNameIsAmbiguous()
	{
		// Arrange.
		SetCommand("Weekly", AdministratorRoleId);
		SetupChannel(503, (o, id) => o.WeeklyEvent = id);
		SetupVehicles(new()
		{
			{ "2145", new WotbVehicle { TankId = 2145, Name = "Type 97 Chi-Ha", Aliases = ["Chi-Ha"] } },
			{ "4401", new WotbVehicle { TankId = 4401, Name = "Type 2597 Chi-Ha", Aliases = ["Chi-Ha"] } }
		});

		// Act.
		await _commands!.HandleWeekly(_ctxMock!, "Chi-Ha");

		// Assert.
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", Arg.Is<string>(s => s.Contains("`Type 97 Chi-Ha`, `Type 2597 Chi-Ha`")), MessageSeverity.Warning);
		await _weeklyEventServiceMock!.DidNotReceiveWithAnyArgs().CreateNewWeeklyEvent(default!, default!);
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
	}

	[TestMethod]
	public async Task HandleWeekly_AnswersUnknownTank_WhenTankDoesNotExist()
	{
		// Arrange.
		SetCommand("Weekly", AdministratorRoleId);
		SetupChannel(503, (o, id) => o.WeeklyEvent = id);
		SetupVehicles(TigerVehicles());

		// Act.
		await _commands!.HandleWeekly(_ctxMock!, "Nonexistent");

		// Assert.
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", Arg.Is<string>(s => s.Contains("Ik ken geen tank met de naam `Nonexistent`")), MessageSeverity.Warning);
		await _weeklyEventServiceMock!.DidNotReceiveWithAnyArgs().CreateNewWeeklyEvent(default!, default!);
		await _messageServiceMock!.DidNotReceive().ConfirmCommandExecuted(_messageMock!);
		VerifyLogged(LogLevel.Information, "Weekly event not started: no tank named Nonexistent.");
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandExecuted(default!);
	}

	[TestMethod]
	public async Task HandleWeekly_AnswersError_WhenVehicleListCannotBeLoaded()
	{
		// Arrange.
		SetCommand("Weekly", AdministratorRoleId);
		SetupChannel(503, (o, id) => o.WeeklyEvent = id);
		SetupVehicles(null);

		// Act.
		await _commands!.HandleWeekly(_ctxMock!, "Tiger II");

		// Assert.
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", Arg.Is<string>(s => s.Contains("lijst met tanks")), MessageSeverity.Error);
		await _weeklyEventServiceMock!.DidNotReceiveWithAnyArgs().CreateNewWeeklyEvent(default!, default!);
		VerifyLogged(LogLevel.Warning, "Weekly event not started: the WoTB vehicle list could not be loaded.");
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandExecuted(default!);
	}

	[TestMethod]
	public async Task HandleWeekly_AnswersAndLogsError_WhenEventCannotBePosted()
	{
		// Arrange.
		SetCommand("Weekly", AdministratorRoleId);
		IDiscordChannel weeklyEventChannel = SetupChannel(503, (o, id) => o.WeeklyEvent = id);
		SetupVehicles(TigerVehicles());
		_weeklyEventServiceMock!.CreateNewWeeklyEvent("Tiger II", weeklyEventChannel).Returns(false);
		_botStateMock!.WeeklyEventWinner.Returns(new WeeklyEventWinner { UserId = 7 });

		// Act.
		await _commands!.HandleWeekly(_ctxMock!, "Tiger II");

		// Assert.
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", Arg.Is<string>(s => s.Contains("kon niet geplaatst worden")), MessageSeverity.Error);
		_botStateMock!.DidNotReceive().WeeklyEventWinner = Arg.Any<WeeklyEventWinner?>();
		await _messageServiceMock!.DidNotReceive().ConfirmCommandExecuted(_messageMock!);
		VerifyLogged(LogLevel.Error, "Weekly event with tank Tiger II could not be posted in the weekly event channel.");
		await _weeklyEventServiceMock!.DidNotReceiveWithAnyArgs().AnnounceNewWeeklyEventAsync(default!, default!, default);
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandExecuted(default!);
	}

	[TestMethod]
	public async Task HandleWeekly_AsksCallerForTankAndMarksThemAsWinner_WhenNoTankIsGiven()
	{
		// Arrange.
		SetCommand("Weekly", AdministratorRoleId);
		SetupChannel(503, (o, id) => o.WeeklyEvent = id);
		_memberMock!.Id.Returns(42UL);
		_memberMock!.DisplayName.Returns("[TAG] Moderator");
		DateTime before = DateTime.UtcNow;

		// Act.
		await _commands!.HandleWeekly(_ctxMock!);

		// Assert.
		await _memberMock!.Received(1).SendMessageAsync(Arg.Is<string>(s => s.StartsWith(@"Hoi \[TAG\] Moderator! Welke tank")));
		_botStateMock!.Received(1).WeeklyEventWinner = Arg.Is<WeeklyEventWinner>(w => w.UserId == 42 && w.AskedByModerator && w.LastEventDate >= before && w.LastEventDate.Kind == DateTimeKind.Utc);
		await _weeklyEventServiceMock!.DidNotReceiveWithAnyArgs().CreateNewWeeklyEvent(default!, default!);
		await _messageServiceMock!.Received(1).ConfirmCommandExecuted(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandFailed(default!);
	}

	[TestMethod]
	public async Task HandleWeekly_AsksCallerAgain_WhenCallerIsThePendingWinner()
	{
		// Arrange.
		SetCommand("Weekly", AdministratorRoleId);
		SetupChannel(503, (o, id) => o.WeeklyEvent = id);
		_memberMock!.Id.Returns(42UL);
		_memberMock!.DisplayName.Returns("[TAG] Moderator");
		_botStateMock!.WeeklyEventWinner.Returns(new WeeklyEventWinner { UserId = 42, LastEventDate = DateTime.UtcNow.AddHours(-1) });

		// Act.
		await _commands!.HandleWeekly(_ctxMock!);

		// Assert.
		await _memberMock!.Received(1).SendMessageAsync(Arg.Is<string>(s => s.StartsWith(@"Hoi \[TAG\] Moderator! Welke tank")));
		_botStateMock!.Received(1).WeeklyEventWinner = Arg.Is<WeeklyEventWinner>(w => w.UserId == 42);
	}

	[TestMethod]
	public async Task HandleWeekly_RefusesAndNamesPendingWinner_WhenAnotherMemberIsChoosing()
	{
		// Arrange.
		SetCommand("Weekly", AdministratorRoleId);
		SetupChannel(503, (o, id) => o.WeeklyEvent = id);
		_memberMock!.Id.Returns(42UL);
		DateTime asked = DateTime.UtcNow.AddHours(-1);
		_botStateMock!.WeeklyEventWinner.Returns(new WeeklyEventWinner { UserId = 7, LastEventDate = asked });
		IDiscordMember chooser = Substitute.For<IDiscordMember>();
		chooser.DisplayName.Returns("[TAG] Winnaar");
		_guildMock!.GetMemberAsync(7).Returns(chooser);
		string deadline = WeeklyEventService.GetChoiceDeadline(asked).ToString("dddd HH:mm", System.Globalization.CultureInfo.GetCultureInfo("nl-NL"));

		// Act.
		await _commands!.HandleWeekly(_ctxMock!);

		// Assert.
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", Arg.Is<string>(s => s.Contains(@"**\[TAG\] Winnaar** is nog bezig") && s.Contains(deadline)), MessageSeverity.Warning);
		await _memberMock!.DidNotReceiveWithAnyArgs().SendMessageAsync(default!);
		_botStateMock!.DidNotReceive().WeeklyEventWinner = Arg.Any<WeeklyEventWinner?>();
		await _messageServiceMock!.DidNotReceive().ConfirmCommandExecuted(_messageMock!);
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandExecuted(default!);
	}

	[TestMethod]
	public async Task HandleWeekly_RefusesWithGenericName_WhenPendingWinnerIsNoLongerOnTheServer()
	{
		// Arrange.
		SetCommand("Weekly", AdministratorRoleId);
		SetupChannel(503, (o, id) => o.WeeklyEvent = id);
		_memberMock!.Id.Returns(42UL);
		_botStateMock!.WeeklyEventWinner.Returns(new WeeklyEventWinner { UserId = 7, LastEventDate = DateTime.UtcNow });
		_guildMock!.GetMemberAsync(7).Returns((IDiscordMember?) null);

		// Act.
		await _commands!.HandleWeekly(_ctxMock!);

		// Assert.
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", Arg.Is<string>(s => s.Contains("**Een ander lid** is nog bezig")), MessageSeverity.Warning);
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandExecuted(default!);
	}

	[TestMethod]
	public async Task HandleClanMembers_ShowsMembersOfFoundClan()
	{
		// Arrange.
		SetCommand("Clanmembers");
		WotbClanListItem clan = new()
		{
			ClanId = 42,
			Tag = "NLBE",
			MembersCount = 2
		};
		WotbClanInfo clanInfo = new()
		{
			ClanId = 42,
			Members = [new WotbClanMember() { AccountName = "b" }, new WotbClanMember() { AccountName = "a" }]
		};
		_clanServiceMock!.SearchForClan(_channelMock!, _memberMock!, "TestGuild", "NLBE", true, Arg.Any<IDiscordUser>()).Returns(clan);
		_clansRepositoryMock!.GetByIdAsync(42, true).Returns(clanInfo);
		_userServiceMock!.ListInPlayerEmbed(3, Arg.Any<List<WotbClanMember>>(), Arg.Any<string>(), _guildMock!).Returns([]);

		// Act.
		await _commands!.HandleClanMembers(_ctxMock!, "NLBE");

		// Assert.
		await _userServiceMock!.Received(1).ListInPlayerEmbed(3, Arg.Is<List<WotbClanMember>>(l => l[0].AccountName == "a"), string.Empty, _guildMock!);
		await _messageServiceMock!.Received(1).CreateEmbed(_channelMock!, Arg.Is<EmbedOptions>(o => o.Title == "Clanmembers van [NLBE] (Gevonden: 2) (Gesorteerd: alfabetisch)"));
		await _messageServiceMock!.Received(1).ConfirmCommandExecuted(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandFailed(default!);
	}

	[TestMethod]
	public async Task HandleClanMembers_SaysNoResults_WhenClanIsNotFound()
	{
		// Arrange.
		SetCommand("Clanmembers");
		_clanServiceMock!.SearchForClan(_channelMock!, _memberMock!, "TestGuild", "XYZ", true, Arg.Any<IDiscordUser>()).Returns((WotbClanListItem?) null);

		// Act.
		await _commands!.HandleClanMembers(_ctxMock!, "XYZ");

		// Assert.
		await _messageServiceMock!.Received(1).SayNoResults(_channelMock!, "Geen clan gevonden met deze naam");
		VerifyLogged(LogLevel.Information, "Clan members not shown: no clan found for XYZ.");
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandExecuted(default!);
	}

	[TestMethod]
	public async Task HandlePlayerInfo_SearchesPlayerByName_WhenNoOptionIsGiven()
	{
		// Arrange.
		SetCommand("PlayerInfo");

		// Act.
		await _commands!.HandlePlayerInfo(_ctxMock!, "SomePlayer");

		// Assert.
		await _userServiceMock!.Received(1).SearchPlayer(_channelMock!, _memberMock!, Arg.Any<IDiscordUser>(), "TestGuild", "SomePlayer");
	}

	[TestMethod]
	public async Task HandlePlayerInfo_ShowsPlayer_WhenIdIsFound()
	{
		// Arrange.
		SetCommand("PlayerInfo");
		WotbAccountInfo account = new()
		{
			AccountId = 123,
			Nickname = "SomePlayer"
		};
		_accountsRepositoryMock!.GetByIdAsync(123).Returns(account);

		// Act.
		await _commands!.HandlePlayerInfo(_ctxMock!, "-i", "123");

		// Assert.
		await _userServiceMock!.Received(1).ShowMemberInfo(_channelMock!, account);
		await _messageServiceMock!.Received(1).ConfirmCommandExecuted(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandFailed(default!);
	}

	[TestMethod]
	public async Task HandlePlayerInfo_AsksForId_WhenIdIsNotANumber()
	{
		// Arrange.
		SetCommand("PlayerInfo");

		// Act.
		await _commands!.HandlePlayerInfo(_ctxMock!, "-i", "abc");

		// Assert.
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", "**Geef een ID!**", MessageSeverity.Warning);
		VerifyLogged(LogLevel.Information, "Player info not shown: abc is not an ID.");
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandExecuted(default!);
	}

	private IDiscordChannel SetupChannel(ulong id, Action<ChannelIdsOptions, ulong> configure)
	{
		configure(_options!.Value.ChannelIds, id);
		IDiscordChannel channel = Substitute.For<IDiscordChannel>();
		channel.Id.Returns(id);
		_guildMock!.GetChannel(id).Returns(channel);
		return channel;
	}

	private void SetupNamedChannel(string name, ulong id, params IDiscordMessage[] messages)
	{
		IDiscordChannel channel = Substitute.For<IDiscordChannel>();
		channel.Name.Returns(name);
		channel.Id.Returns(id);
		channel.GetMessagesAsync(Arg.Any<int>()).Returns(messages);
		_guildMock!.Channels.Returns(new Dictionary<ulong, IDiscordChannel> { { id, channel } });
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
			e.Fields[0].Name == "Tier VII" && e.Fields[0].Value.Contains("Tiger") && e.Fields[0].Value.Contains("nr.1") && e.Fields[0].Value.Contains("2000 dmg") &&
			e.Fields[1].Name == "Tier X" && e.Fields[1].Value.Contains("IS-7") && e.Fields[1].Value.Contains("nr.2") && e.Fields[1].Value.Contains("3000 dmg")));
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
		VerifyLogged(LogLevel.Information, "Hall of Fame places not shown: Unknown has no places.");
	}

	[TestMethod]
	public async Task HandleDeputyPoll_LogsWarningAndSaysPlayerNotFound_WhenTheAccountHasNoNickname()
	{
		// Arrange.
		SetCommand("Deputypoll", DeputyRoleId);
		SetupChannel(601, (o, id) => o.Deputies = id);
		SetupChannel(602, (o, id) => o.BotNotifications = id);
		IDiscordChannel pollsChannel = SetupChannel(603, (o, id) => o.DeputiesPolls = id);
		_channelMock!.Id.Returns(601UL);
		_userServiceMock!.SearchPlayer(_channelMock, _memberMock!, Arg.Any<IDiscordUser>(), "TestGuild", "Ghost").Returns(new WotbAccountInfo { AccountId = 1, Nickname = string.Empty });
		SetupReply("ja");

		// Act.
		await _commands!.HandleDeputyPoll(_ctxMock!, "nlbe", "inactief", "Ghost");

		// Assert.
		await _messageServiceMock!.Received(1).SendMessage(_channelMock, _memberMock!, "TestGuild", "**Kon de speler niet vinden.**", MessageSeverity.Warning);
		await _messageServiceMock!.DidNotReceive().CreateEmbed(pollsChannel, Arg.Any<EmbedOptions>());
		VerifyLoggedWarning("Deputy poll not posted: the WoTB account found for Ghost has no nickname.");
	}

	[TestMethod]
	[DataRow(3, "**3 Hall Of Fame bericht(en) opnieuw geplaatst!**")]
	[DataRow(0, "**Alle Hall Of Fame berichten zijn al van deze bot.**")]
	public async Task HandleMigrateHof_ReportsTheResult_WhenConfirmed(int reposted, string expectedMessage)
	{
		// Arrange.
		SetCommand("MigrateHOF", DiscordAdminRoleId);
		ArrangeHofMigrationPreview(foreignMessages: 4, restored: 1, uploads: 0);
		ArrangeConfirmation("ja");
		_hallOfFameServiceMock!.MigrateHOFMessages(_guildMock!).Returns(reposted);
		_hallOfFameServiceMock!.RestoreMissingEntries(_guildMock!, false).Returns(new HofRestoreResult());

		// Act.
		await _commands!.HandleMigrateHof(_ctxMock!);

		// Assert.
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", expectedMessage, MessageSeverity.Information);
		await _messageServiceMock!.Received(1).ConfirmCommandExecuted(_messageMock!);
		await _messageServiceMock!.Received(1).ConfirmCommandExecuted(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandFailed(default!);
	}

	[TestMethod]
	public async Task HandleMigrateHof_SaysSomethingWentWrong_WhenTheChannelIsMissing()
	{
		// Arrange.
		SetCommand("MigrateHOF", AdministratorRoleId);
		_hallOfFameServiceMock!.PreviewMigration(_guildMock!).Returns((HofMigrationPreview?) null);

		// Act.
		await _commands!.HandleMigrateHof(_ctxMock!);

		// Assert.
		await _messageServiceMock!.Received(1).SaySomethingWentWrong(_channelMock!, _memberMock!, "TestGuild", "**Hall Of Fame kanaal kon niet gevonden worden!**", MessageSeverity.Warning);
		await _hallOfFameServiceMock!.DidNotReceiveWithAnyArgs().MigrateHOFMessages(default!);
		await _hallOfFameServiceMock!.DidNotReceiveWithAnyArgs().RestoreMissingEntries(default!, default);
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandExecuted(default!);
	}

	[TestMethod]
	public async Task HandleMigrateHof_PostsAPreview_AndRestoresAfterTheMigration_WhenConfirmed()
	{
		// Arrange.
		SetCommand("MigrateHOF", DiscordAdminRoleId);
		ArrangeHofMigrationPreview(foreignMessages: 4, restored: 2, uploads: 5);
		ArrangeConfirmation(" JA ");
		_hallOfFameServiceMock!.MigrateHOFMessages(_guildMock!).Returns(3);
		_hallOfFameServiceMock!.RestoreMissingEntries(_guildMock!, false).Returns(new HofRestoreResult
		{
			Restored = 2,
			AlreadyPresent = 4,
			NotGoodEnough = 1,
			Failed = 0,
			UploadsProcessed = 5,
			UploadsSkipped = 6
		});

		// Act.
		await _commands!.HandleMigrateHof(_ctxMock!);

		// Assert.
		Received.InOrder(() =>
		{
			_hallOfFameServiceMock!.PreviewMigration(_guildMock!);
			_hallOfFameServiceMock!.RestoreMissingEntries(_guildMock!, true);
			_channelMock!.GetNextMessageAsync(_ctxMock!.User, TimeSpan.FromMinutes(5));
			_hallOfFameServiceMock!.MigrateHOFMessages(_guildMock!);
			_hallOfFameServiceMock!.RestoreMissingEntries(_guildMock!, false);
		});
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", Arg.Is<string>(s =>
			s!.Contains("Voorbeeld") && s.Contains("Typ **ja** binnen 5 minuten")), MessageSeverity.Information);
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", Arg.Is<string>(s =>
			s!.Contains("2 toegevoegd, 4 stonden er al in, 1 niet meer goed genoeg") &&
			s.Contains("5 gecontroleerd, 6 overgeslagen") &&
			s.Contains("Mislukt: 0")), MessageSeverity.Information);
	}

	[TestMethod]
	[DataRow("nee", false)]
	[DataRow(null, false)]
	[DataRow("ja", true)]
	public async Task HandleMigrateHof_ChangesNothing_WhenNotConfirmedInTime(string? reply, bool timedOut)
	{
		// Arrange.
		SetCommand("MigrateHOF", DiscordAdminRoleId);
		ArrangeHofMigrationPreview(foreignMessages: 4, restored: 1, uploads: 1);
		ArrangeConfirmation(reply, timedOut);

		// Act.
		await _commands!.HandleMigrateHof(_ctxMock!);

		// Assert.
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", "**Geannuleerd: er is niets aangepast.**", MessageSeverity.Information);
		await _hallOfFameServiceMock!.DidNotReceiveWithAnyArgs().MigrateHOFMessages(default!);
		await _hallOfFameServiceMock!.DidNotReceive().RestoreMissingEntries(_guildMock!, false);
		await _messageServiceMock!.Received(1).ConfirmCommandExecuted(_messageMock!);
		await _messageServiceMock!.Received(1).ConfirmCommandExecuted(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandFailed(default!);
	}

	[TestMethod]
	public async Task HandleMigrateHof_DoesNotAskForConfirmation_WhenThereIsNothingToDo()
	{
		// Arrange.
		SetCommand("MigrateHOF", DiscordAdminRoleId);
		ArrangeHofMigrationPreview(foreignMessages: 0, restored: 0, uploads: 0);

		// Act.
		await _commands!.HandleMigrateHof(_ctxMock!);

		// Assert.
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", Arg.Is<string>(s => s!.Contains("niets te migreren of te herstellen")), MessageSeverity.Information);
		await _channelMock!.DidNotReceiveWithAnyArgs().GetNextMessageAsync(default!, default);
		await _hallOfFameServiceMock!.DidNotReceiveWithAnyArgs().MigrateHOFMessages(default!);
		await _messageServiceMock!.Received(1).ConfirmCommandExecuted(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandFailed(default!);
	}

	[TestMethod]
	[DataRow(true)]
	[DataRow(false)]
	public async Task HandleMigrateHof_SaysSomethingWentWrong_WhenTheRestoreCannotStart(bool inThePreview)
	{
		// Arrange.
		SetCommand("MigrateHOF", DiscordAdminRoleId);
		ArrangeHofMigrationPreview(foreignMessages: 4, restored: 0, uploads: 0);
		ArrangeConfirmation("ja");
		_hallOfFameServiceMock!.MigrateHOFMessages(_guildMock!).Returns(4);
		_hallOfFameServiceMock!.RestoreMissingEntries(_guildMock!, inThePreview).Returns((HofRestoreResult?) null);

		// Act.
		await _commands!.HandleMigrateHof(_ctxMock!);

		// Assert.
		await _messageServiceMock!.Received(1).SaySomethingWentWrong(_channelMock!, _memberMock!, "TestGuild", Arg.Is<string>(s => s!.Contains("niet hersteld worden")), MessageSeverity.Warning);
		await _hallOfFameServiceMock!.Received(inThePreview ? 0 : 1).MigrateHOFMessages(_guildMock!);
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandExecuted(default!);
	}

	[TestMethod]
	public async Task HandleMigrateHof_SaysSomethingWentWrong_WhenTheChannelDisappearsBeforeTheMigration()
	{
		// Arrange.
		SetCommand("MigrateHOF", DiscordAdminRoleId);
		ArrangeHofMigrationPreview(foreignMessages: 4, restored: 0, uploads: 0);
		ArrangeConfirmation("ja");
		_hallOfFameServiceMock!.MigrateHOFMessages(_guildMock!).Returns((int?) null);

		// Act.
		await _commands!.HandleMigrateHof(_ctxMock!);

		// Assert.
		await _messageServiceMock!.Received(1).SaySomethingWentWrong(_channelMock!, _memberMock!, "TestGuild", "**Hall Of Fame kanaal kon niet gevonden worden!**", MessageSeverity.Warning);
		await _hallOfFameServiceMock!.DidNotReceive().RestoreMissingEntries(_guildMock!, false);
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandExecuted(default!);
	}

	[TestMethod]
	public async Task HandleMigrateHof_DoesNotRestore_WhenTheMigrationFails()
	{
		// Arrange.
		SetCommand("MigrateHOF", DiscordAdminRoleId);
		ArrangeHofMigrationPreview(foreignMessages: 4, restored: 0, uploads: 0);
		ArrangeConfirmation("ja");
		_hallOfFameServiceMock!.MigrateHOFMessages(_guildMock!).ThrowsAsync(new InvalidOperationException("boom"));

		// Act.
		Task Act()
		{
			return _commands!.HandleMigrateHof(_ctxMock!);
		}

		// Assert.
		await Assert.ThrowsExactlyAsync<InvalidOperationException>(Act);
		await _hallOfFameServiceMock!.DidNotReceive().RestoreMissingEntries(_guildMock!, false);
	}

	[TestMethod]
	[DataRow(0)]
	[DataRow(1)]
	public async Task HandleUpdateHof_ShowsThePreview_AndUpdatesAfterTheConfirmation(int failed)
	{
		// Arrange.
		MessageSeverity severity = failed == 0 ? MessageSeverity.Information : MessageSeverity.Warning;
		SetCommand("UpdateHOF", DiscordAdminRoleId);
		_hallOfFameServiceMock!.UpdateTanksAndTitles(_guildMock!, true).Returns(new HofUpdateResult { Messages = 2 });
		_hallOfFameServiceMock!.UpdateTanksAndTitles(_guildMock!, false).Returns(new HofUpdateResult { Messages = 2, Failed = failed });
		ArrangeConfirmation("ja");

		// Act.
		await _commands!.HandleUpdateHof(_ctxMock!);

		// Assert.
		Received.InOrder(() =>
		{
			_hallOfFameServiceMock!.UpdateTanksAndTitles(_guildMock!, true);
			_messageServiceMock!.SendMessage(_channelMock!, _memberMock!, "TestGuild", Arg.Is<string>(s => s!.Contains("Voorbeeld van `nlbe updatehof`")), MessageSeverity.Information);
			_channelMock!.GetNextMessageAsync(_ctxMock!.User, TimeSpan.FromMinutes(5));
			_hallOfFameServiceMock!.UpdateTanksAndTitles(_guildMock!, false);
			_messageServiceMock!.SendMessage(_channelMock!, _memberMock!, "TestGuild", Arg.Is<string>(s => s!.Contains("Hall Of Fame bijgewerkt!")), severity);
		});
		await _messageServiceMock!.Received(failed == 0 ? 1 : 0).ConfirmCommandExecuted(_messageMock!);
		await _messageServiceMock!.Received(failed == 0 ? 0 : 1).ConfirmCommandFailed(_messageMock!);
	}

	[TestMethod]
	[DataRow("nee", 2)]
	[DataRow("ja", 0)]
	public async Task HandleUpdateHof_ChangesNothing_WhenNotConfirmedOrNothingToDo(string reply, int messages)
	{
		// Arrange.
		SetCommand("UpdateHOF", DiscordAdminRoleId);
		_hallOfFameServiceMock!.UpdateTanksAndTitles(_guildMock!, true).Returns(new HofUpdateResult { Messages = messages });
		ArrangeConfirmation(reply);

		// Act.
		await _commands!.HandleUpdateHof(_ctxMock!);

		// Assert.
		await _hallOfFameServiceMock!.DidNotReceive().UpdateTanksAndTitles(_guildMock!, false);
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", Arg.Is<string>(s => s!.Contains(messages == 0 ? "niets aan te passen" : "Geannuleerd")), MessageSeverity.Information);
		await _messageServiceMock!.Received(1).ConfirmCommandExecuted(_messageMock!);
	}

	[TestMethod]
	[DataRow(true)]
	[DataRow(false)]
	public async Task HandleUpdateHof_SaysWhatIsWrong_WhenItCannotUpdate(bool inThePreview)
	{
		// Arrange.
		SetCommand("UpdateHOF", DiscordAdminRoleId);
		_hallOfFameServiceMock!.UpdateTanksAndTitles(_guildMock!, true).Returns(new HofUpdateResult { Messages = 1, Problem = inThePreview ? HofUpdateProblem.TanksUnknown : HofUpdateProblem.None });
		_hallOfFameServiceMock!.UpdateTanksAndTitles(_guildMock!, false).Returns(new HofUpdateResult { Problem = HofUpdateProblem.TanksUnknown });
		ArrangeConfirmation("ja");

		// Act.
		await _commands!.HandleUpdateHof(_ctxMock!);

		// Assert.
		await _messageServiceMock!.Received(1).SaySomethingWentWrong(_channelMock!, _memberMock!, "TestGuild", HofUpdateText.Problem(HofUpdateProblem.TanksUnknown), MessageSeverity.Warning);
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
	}

	[TestMethod]
	[DataRow("ja", 2, true)]
	[DataRow("nee", 2, false)]
	[DataRow("ja", 0, false)]
	public async Task HandleRestoreHof_PutsBackThePreviewedBackup_OnlyWhenConfirmed(string reply, int messages, bool restored)
	{
		// Arrange.
		SetCommand("RestoreHOF", DiscordAdminRoleId);
		HofBackup backup = new(DateTimeOffset.UtcNow, "nlbe updatehof", []);
		_hallOfFameServiceMock!.PreviewBackup(_guildMock!, 2).Returns(new HofBackupResult { Backup = backup, Messages = messages });
		_hallOfFameServiceMock!.RestoreBackup(_guildMock!, backup).Returns(new HofBackupResult { Backup = backup, Messages = messages });
		ArrangeConfirmation(reply);

		// Act.
		await _commands!.HandleRestoreHof(_ctxMock!, 2);

		// Assert.
		await _hallOfFameServiceMock!.Received(restored ? 1 : 0).RestoreBackup(_guildMock!, backup);
		await _messageServiceMock!.Received(restored ? 1 : 0).SendMessage(_channelMock!, _memberMock!, "TestGuild", Arg.Is<string>(s => s!.Contains("teruggezet!")), MessageSeverity.Information);
		await _messageServiceMock!.Received(1).ConfirmCommandExecuted(_messageMock!);
	}

	[TestMethod]
	[DataRow(true)]
	[DataRow(false)]
	public async Task HandleRestoreHof_SaysWhatIsWrong_WhenItCannotRestore(bool inThePreview)
	{
		// Arrange.
		SetCommand("RestoreHOF", DiscordAdminRoleId);
		HofBackup backup = new(DateTimeOffset.UtcNow, "nlbe updatehof", []);
		_hallOfFameServiceMock!.PreviewBackup(_guildMock!, 0).Returns(new HofBackupResult { Backup = backup, Messages = 1, Problem = inThePreview ? HofUpdateProblem.NoBackup : HofUpdateProblem.None });
		_hallOfFameServiceMock!.RestoreBackup(_guildMock!, backup).Returns(new HofBackupResult { Problem = HofUpdateProblem.NoBackup });
		ArrangeConfirmation("ja");

		// Act.
		await _commands!.HandleRestoreHof(_ctxMock!);

		// Assert.
		await _messageServiceMock!.Received(1).SaySomethingWentWrong(_channelMock!, _memberMock!, "TestGuild", HofUpdateText.Problem(HofUpdateProblem.NoBackup), MessageSeverity.Warning);
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
	}

	[TestMethod]
	[DataRow("ResetHOF")]
	[DataRow("MigrateHOF")]
	[DataRow("RemovePlayerHOF")]
	[DataRow("RenamePlayerHOF")]
	[DataRow("UpdateHOF")]
	[DataRow("RestoreHOF")]
	public async Task HofCommands_SayNothingWasChanged_WhenTheBackupFails(string command)
	{
		// Arrange.
		SetCommand(command, DiscordAdminRoleId);
		IDiscordChannel hofChannel = SetupHallOfFameChannel();
		HofBackup backup = new(DateTimeOffset.UtcNow, "test", []);
		HofBackupFailedException failure = new();
		ArrangeHofMigrationPreview(foreignMessages: 1, restored: 0, uploads: 0);
		ArrangeConfirmation("ja");
		_hallOfFameServiceMock!.FindTierMessages(hofChannel).Returns([]);
		_hallOfFameServiceMock!.CreateOrCleanHOFMessages(hofChannel).ThrowsAsync(failure);
		_hallOfFameServiceMock!.MigrateHOFMessages(_guildMock!).ThrowsAsync(failure);
		_hallOfFameServiceMock!.RemovePlayer(hofChannel, "Alice").ThrowsAsync(failure);
		_hallOfFameServiceMock!.RenamePlayer(hofChannel, "Alice", "Eve").ThrowsAsync(failure);
		_hallOfFameServiceMock!.UpdateTanksAndTitles(_guildMock!, true).Returns(new HofUpdateResult { Messages = 1 });
		_hallOfFameServiceMock!.UpdateTanksAndTitles(_guildMock!, false).ThrowsAsync(failure);
		_hallOfFameServiceMock!.PreviewBackup(_guildMock!, 0).Returns(new HofBackupResult { Backup = backup, Messages = 1 });
		_hallOfFameServiceMock!.RestoreBackup(_guildMock!, backup).ThrowsAsync(failure);

		// Act.
		await (command switch
		{
			"ResetHOF" => _commands!.HandleResetHof(_ctxMock!),
			"MigrateHOF" => _commands!.HandleMigrateHof(_ctxMock!),
			"RemovePlayerHOF" => _commands!.HandleRemovePlayerFromHOF(_ctxMock!, "Alice"),
			"RenamePlayerHOF" => _commands!.HandleRenamePlayerHOF(_ctxMock!, "Alice", "Eve"),
			"UpdateHOF" => _commands!.HandleUpdateHof(_ctxMock!),
			_ => _commands!.HandleRestoreHof(_ctxMock!)
		});

		// Assert.
		await _messageServiceMock!.Received(1).SaySomethingWentWrong(_channelMock!, _memberMock!, "TestGuild", "**De back-up kon niet gemaakt worden, dus er is niets aangepast.** Zie het log.", MessageSeverity.Error);
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandExecuted(default!);
	}

	private void ArrangeHofMigrationPreview(int foreignMessages, int restored, int uploads)
	{
		_hallOfFameServiceMock!.PreviewMigration(_guildMock!).Returns(new HofMigrationPreview(4, foreignMessages));
		_hallOfFameServiceMock!.RestoreMissingEntries(_guildMock!, true).Returns(new HofRestoreResult { Restored = restored, UploadsProcessed = uploads });
	}

	private void ArrangeConfirmation(string? reply, bool timedOut = false)
	{
		IDiscordMessage? replyMessage = null;

		if (reply != null)
		{
			replyMessage = Substitute.For<IDiscordMessage>();
			replyMessage.Content.Returns(reply);
		}

		IDiscordInteractivityResult<IDiscordMessage> result = Substitute.For<IDiscordInteractivityResult<IDiscordMessage>>();
		result.TimedOut.Returns(timedOut);
		result.Result.Returns(replyMessage);
		_channelMock!.GetNextMessageAsync(Arg.Any<IDiscordUser>(), Arg.Any<TimeSpan>()).Returns(result);
	}

	[TestMethod]
	public async Task HandleResetHof_ShouldCleanTierMessagesAndConfirm()
	{
		// Arrange.
		SetCommand("ResetHOF", AdministratorRoleId);
		IDiscordChannel hofChannel = SetupHallOfFameChannel();
		_hallOfFameServiceMock!.FindTierMessages(hofChannel).Returns([new(8, Substitute.For<IDiscordMessage>())]);
		_hallOfFameServiceMock!.CreateOrCleanHOFMessages(hofChannel).Returns(true);

		ArrangeConfirmation("ja");

		// Act.
		await _commands!.HandleResetHof(_ctxMock!);

		// Assert.
		await _hallOfFameServiceMock!.Received(1).CreateOrCleanHOFMessages(hofChannel);
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", "**De Hall Of Fame is gereset!**", MessageSeverity.Information);
		await _messageServiceMock!.Received(1).ConfirmCommandExecuted(_messageMock!);
		await _messageServiceMock!.Received(1).ConfirmCommandExecuted(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandFailed(default!);
	}

	[TestMethod]
	public async Task HandleResetHof_ShowsPreviewAndDoesNotReset_WhenNotConfirmed()
	{
		// Arrange.
		SetCommand("ResetHOF", AdministratorRoleId);
		IDiscordChannel hofChannel = SetupHallOfFameChannel();
		_hallOfFameServiceMock!.FindTierMessages(hofChannel).Returns([new(8, Substitute.For<IDiscordMessage>())]);
		ArrangeConfirmation("nee");

		// Act.
		await _commands!.HandleResetHof(_ctxMock!);

		// Assert.
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", Arg.Is<string>(s => s!.Contains("nlbe resethof") && s.Contains("1 bestaand(e)") && s.Contains("Typ **ja** binnen 5 minuten")), MessageSeverity.Information);
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", "**Geannuleerd: er is niets aangepast.**", MessageSeverity.Information);
		await _hallOfFameServiceMock!.DidNotReceiveWithAnyArgs().CreateOrCleanHOFMessages(default!);
		await _messageServiceMock!.Received(1).ConfirmCommandExecuted(_messageMock!);
	}

	[TestMethod]
	public async Task HandleResetHof_DoesNotReset_WhenConfirmationTimesOut()
	{
		// Arrange.
		SetCommand("ResetHOF", AdministratorRoleId);
		IDiscordChannel hofChannel = SetupHallOfFameChannel();
		_hallOfFameServiceMock!.FindTierMessages(hofChannel).Returns([]);
		ArrangeConfirmation(null, timedOut: true);

		// Act.
		await _commands!.HandleResetHof(_ctxMock!);

		// Assert.
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", "**Geannuleerd: er is niets aangepast.**", MessageSeverity.Information);
		await _hallOfFameServiceMock!.DidNotReceiveWithAnyArgs().CreateOrCleanHOFMessages(default!);
	}

	[TestMethod]
	public async Task HandleResetHof_ShouldSaySomethingWentWrong_WhenCleaningFails()
	{
		// Arrange.
		SetCommand("ResetHOF", DiscordAdminRoleId);
		IDiscordChannel hofChannel = SetupHallOfFameChannel();
		_hallOfFameServiceMock!.FindTierMessages(hofChannel).Returns([]);
		_hallOfFameServiceMock!.CreateOrCleanHOFMessages(hofChannel).Returns(false);

		ArrangeConfirmation("ja");

		// Act.
		await _commands!.HandleResetHof(_ctxMock!);

		// Assert.
		await _messageServiceMock!.Received(1).SaySomethingWentWrong(_channelMock!, _memberMock!, "TestGuild", "**De Hall Of Fame kon de berichten niet resetten!**", MessageSeverity.Error);
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandExecuted(default!);
	}

	[TestMethod]
	public async Task HandleResetHof_ShouldSaySomethingWentWrong_WhenReadingMessagesFails()
	{
		// Arrange.
		SetCommand("ResetHOF", AdministratorRoleId);
		IDiscordChannel hofChannel = SetupHallOfFameChannel();
		_hallOfFameServiceMock!.FindTierMessages(hofChannel).ThrowsAsync(new InvalidOperationException("boom"));

		ArrangeConfirmation("ja");

		// Act.
		await _commands!.HandleResetHof(_ctxMock!);

		// Assert.
		await _hallOfFameServiceMock!.DidNotReceiveWithAnyArgs().CreateOrCleanHOFMessages(default!);
		await _messageServiceMock!.Received(1).SaySomethingWentWrong(_channelMock!, _memberMock!, "TestGuild", "**De Hall Of Fame kon niet gereset worden door een interne reden!**", MessageSeverity.Error);
		_loggerMock!.Received(1).Log(LogLevel.Error, Arg.Any<EventId>(), Arg.Any<object>(), Arg.Any<InvalidOperationException>(), Arg.Any<Func<object, Exception?, string>>());
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandExecuted(default!);
	}

	[TestMethod]
	public async Task HandleResetHof_ShouldSaySomethingWentWrong_WhenChannelIsMissing()
	{
		// Arrange.
		SetCommand("ResetHOF", AdministratorRoleId);
		_guildMock!.GetChannel(_options!.Value.ChannelIds.HallOfFame).Returns((IDiscordChannel?) null);

		ArrangeConfirmation("ja");

		// Act.
		await _commands!.HandleResetHof(_ctxMock!);

		// Assert.
		await _messageServiceMock!.Received(1).SaySomethingWentWrong(_channelMock!, _memberMock!, "TestGuild", "**Hall Of Fame kanaal kon niet gevonden worden!**", MessageSeverity.Warning);
		await _messageServiceMock!.DidNotReceive().ConfirmCommandExecuting(Arg.Any<IDiscordMessage>());
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandExecuted(default!);
	}

	[TestMethod]
	public async Task HandleRemovePlayerFromHOF_ShouldRemovePlayerFromEveryTierMessage()
	{
		// Arrange.
		SetCommand("RemovePlayerHOF", DeputyRoleId);
		IDiscordChannel hofChannel = SetupHallOfFameChannel();
		string storedName = "bad" + Constants.UNDERSCORE_REPLACEMENT_CHAR + "player";
		_hallOfFameServiceMock!.RemovePlayer(hofChannel, storedName).Returns(new HofPlayerChange([7], []));

		// Act.
		await _commands!.HandleRemovePlayerFromHOF(_ctxMock!, "bad_player");

		// Assert.
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", "**" + storedName + " werd verwijderd uit tier VII**", MessageSeverity.Information);
		await _messageServiceMock!.Received(1).ConfirmCommandExecuted(_messageMock!);
		await _messageServiceMock!.Received(1).ConfirmCommandExecuted(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandFailed(default!);
	}

	[TestMethod]
	public async Task HandleRemovePlayerFromHOF_ShouldSayPlayerNotFound_WhenNameDoesNotOccur()
	{
		// Arrange.
		SetCommand("RemovePlayerHOF", DiscordAdminRoleId);
		IDiscordChannel hofChannel = SetupHallOfFameChannel();
		_hallOfFameServiceMock!.RemovePlayer(hofChannel, "Good").Returns(new HofPlayerChange([], []));

		// Act.
		await _commands!.HandleRemovePlayerFromHOF(_ctxMock!, "Good");

		// Assert.
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", "**Persoon met `Good` als naam komt niet voor in de HOF.**", MessageSeverity.Warning);
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandExecuted(default!);
	}

	[TestMethod]
	public async Task HandleRenamePlayerHOF_ShouldRenamePlayerInEveryTierMessage()
	{
		// Arrange.
		SetCommand("RenamePlayerHOF", DeputyRoleId);
		IDiscordChannel hofChannel = SetupHallOfFameChannel();
		string newName = "new" + Constants.UNDERSCORE_REPLACEMENT_CHAR + "name";
		_hallOfFameServiceMock!.RenamePlayer(hofChannel, "old", newName).Returns(new HofPlayerChange([8, 10], []));

		// Act.
		await _commands!.HandleRenamePlayerHOF(_ctxMock!, "old", "new_name");

		// Assert.
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", "**old werd veranderd naar " + newName + " in tier VIII**", MessageSeverity.Information);
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", "**old werd veranderd naar " + newName + " in tier X**", MessageSeverity.Information);
		await _messageServiceMock!.Received(1).ConfirmCommandExecuted(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandFailed(default!);
	}

	[TestMethod]
	public async Task HandleRenamePlayerHOF_ShouldSayPlayerNotFound_WhenNameDoesNotOccur()
	{
		// Arrange.
		SetCommand("RenamePlayerHOF", DeputyRoleId);
		IDiscordChannel hofChannel = SetupHallOfFameChannel();
		_hallOfFameServiceMock!.RenamePlayer(hofChannel, "missing", "new").Returns(new HofPlayerChange([], []));

		// Act.
		await _commands!.HandleRenamePlayerHOF(_ctxMock!, "missing", "new");

		// Assert.
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", "**Persoon met `missing` als naam komt niet voor in de HOF.**", MessageSeverity.Warning);
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandExecuted(default!);
	}

	[TestMethod]
	public async Task HandleRemovePlayerFromHOF_ShouldReportTheTiersThatFailed()
	{
		// Arrange.
		SetCommand("RemovePlayerHOF", DeputyRoleId);
		IDiscordChannel hofChannel = SetupHallOfFameChannel();
		_hallOfFameServiceMock!.RemovePlayer(hofChannel, "Alice").Returns(new HofPlayerChange([7], [9]));

		// Act.
		await _commands!.HandleRemovePlayerFromHOF(_ctxMock!, "Alice");

		// Assert.
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", "**Alice werd verwijderd uit tier VII**", MessageSeverity.Information);
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", "**Tier IX kon niet (helemaal) aangepast worden, dus Alice kan daar nog in staan.** Zie het log en voer het commando later nog eens uit.", MessageSeverity.Error);
		await AssertOnlyFailureConfirmed();
	}

	[TestMethod]
	public async Task HandleRenamePlayerHOF_ShouldReportTheFailure_WhenNoTierCouldBeChanged()
	{
		// Arrange.
		SetCommand("RenamePlayerHOF", DeputyRoleId);
		IDiscordChannel hofChannel = SetupHallOfFameChannel();
		_hallOfFameServiceMock!.RenamePlayer(hofChannel, "Alice", "Eve").Returns(new HofPlayerChange([], [9]));

		// Act.
		await _commands!.HandleRenamePlayerHOF(_ctxMock!, "Alice", "Eve");

		// Assert.
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", "**Tier IX kon niet (helemaal) aangepast worden, dus Alice kan daar nog in staan.** Zie het log en voer het commando later nog eens uit.", MessageSeverity.Error);
		await _messageServiceMock!.DidNotReceive().SendMessage(_channelMock!, _memberMock!, "TestGuild", Arg.Is<string>(text => text!.Contains("komt niet voor")), Arg.Any<MessageSeverity>());
		await AssertOnlyFailureConfirmed();
	}

	private async Task AssertOnlyFailureConfirmed()
	{
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandExecuted(default!);
	}

	/// <summary>
	/// Only DiscordAdmin and Deputy may edit players in the Hall Of Fame.
	/// </summary>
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

	#region Ignore

	[TestMethod]
	public async Task HandleIgnore_StartsIgnoringCommands_WhenNoOptionIsGiven()
	{
		// Arrange.
		SetCommand("ignore", DeputyRoleId);

		// Act.
		await _commands!.HandleIgnore(_ctxMock!);

		// Assert.
		Assert.IsTrue(_botStateMock!.IgnoreCommands);
		Assert.IsFalse(_botStateMock.IgnoreEvents);
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock, "TestGuild", Arg.Is<string>(s => s.Contains("negeert nu de commando's!")), MessageSeverity.Information);
		await _messageServiceMock!.Received(1).ConfirmCommandExecuted(_messageMock!);
	}

	[TestMethod]
	[DataRow("events")]
	[DataRow("Event")]
	public async Task HandleIgnore_TogglesEvents_WhenEventOptionIsGiven(string option)
	{
		// Arrange.
		SetCommand("ignore", DeputyRoleId);

		// Act.
		await _commands!.HandleIgnore(_ctxMock!, option);
		await _commands.HandleIgnore(_ctxMock!, option);

		// Assert.
		Assert.IsFalse(_botStateMock!.IgnoreEvents);
		Assert.IsFalse(_botStateMock.IgnoreCommands);
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock, "TestGuild", Arg.Is<string>(s => s.Contains("negeert nu de events!")), MessageSeverity.Information);
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock, "TestGuild", Arg.Is<string>(s => s.Contains("negeert nu de events niet meer!")), MessageSeverity.Information);
	}


	[TestMethod]
	public async Task HandleIgnore_CatchesUpOnMissedEvents_WhenEventsAreTurnedBackOn()
	{
		// Arrange.
		SetCommand("ignore", DeputyRoleId);
		_botStateMock!.IgnoreEvents = true;

		// Act.
		await _commands!.HandleIgnore(_ctxMock!, "events");

		// Assert.
		Assert.IsFalse(_botStateMock.IgnoreEvents);
		await _catchUpServiceMock!.Received(1).CatchUpAsync(_discordClientMock!, _guildMock!, Arg.Any<DateTimeOffset>());
	}

	[TestMethod]
	public async Task HandleIgnore_DoesNotCatchUp_WhenEventsAreTurnedOff()
	{
		// Arrange.
		SetCommand("ignore", DeputyRoleId);

		// Act.
		await _commands!.HandleIgnore(_ctxMock!, "events");

		// Assert.
		Assert.IsTrue(_botStateMock!.IgnoreEvents);
		await _catchUpServiceMock!.DidNotReceiveWithAnyArgs().CatchUpAsync(default!, default!, default);
	}

	[TestMethod]
	public async Task HandleIgnore_DoesNotCatchUp_WhenCommandsAreTurnedBackOn()
	{
		// Arrange.
		SetCommand("ignore", DeputyRoleId);
		_botStateMock!.IgnoreCommands = true;

		// Act.
		await _commands!.HandleIgnore(_ctxMock!);

		// Assert.
		await _catchUpServiceMock!.DidNotReceiveWithAnyArgs().CatchUpAsync(default!, default!, default);
	}
	[TestMethod]
	public async Task HandleIgnore_StopsIgnoringCommands_WhenCommandsAreIgnored()
	{
		// Arrange.
		SetCommand("Ignore", DeputyRoleId);
		_botStateMock!.IgnoreCommands = true;

		// Act.
		await _commands!.HandleIgnore(_ctxMock!);

		// Assert.
		Assert.IsFalse(_botStateMock.IgnoreCommands);
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock, "TestGuild", Arg.Is<string>(s => s.Contains("negeert nu de commando's niet meer!")), MessageSeverity.Information);
	}

	#endregion

	#region User

	[TestMethod]
	public async Task HandlePlayer_ShowsUser_WhenIdIsFound()
	{
		// Arrange.
		SetCommand("user");
		IDiscordUser user = Substitute.For<IDiscordUser>();
		_discordClientMock!.GetUserAsync(123UL).Returns(user);

		// Act.
		await _commands!.HandlePlayer(_ctxMock!, "-i", "123");

		// Assert.
		await _userServiceMock!.Received(1).ShowMemberInfo(_channelMock!, user);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().SayNoResults(default!, default!);
		await _messageServiceMock!.Received(1).ConfirmCommandExecuted(_messageMock!);
		await _messageServiceMock!.Received(1).ConfirmCommandExecuted(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandFailed(default!);
	}

	[TestMethod]
	public async Task HandlePlayer_SaysNotFound_WhenNoUserHasTheId()
	{
		// Arrange.
		SetCommand("user");
		_discordClientMock!.GetUserAsync(999UL).Returns((IDiscordUser) null!);

		// Act.
		await _commands!.HandlePlayer(_ctxMock!, "-i", "999");

		// Assert.
		await _messageServiceMock!.Received(1).SayNoResults(_channelMock!, "**Gebruiker met ID `999` kon niet gevonden worden!**");
		await _userServiceMock!.DidNotReceiveWithAnyArgs().ShowMemberInfo(default!, default!);
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandExecuted(default!);
	}

	[TestMethod]
	public async Task HandlePlayer_SaysNotFound_WhenDiscordHasNoUserWithTheId()
	{
		// Arrange.
		SetCommand("user");
		// DSharpPlus throws NotFoundException for an unknown user; it has no public constructor.
		NotFoundException notFound = (NotFoundException) System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(NotFoundException));
		_discordClientMock!.GetUserAsync(404UL).Returns<IDiscordUser>(_ => throw notFound);

		// Act.
		await _commands!.HandlePlayer(_ctxMock!, "-i", "404");

		// Assert.
		await _messageServiceMock!.Received(1).SayNoResults(_channelMock!, "**Gebruiker met ID `404` kon niet gevonden worden!**");
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().SaySomethingWentWrong(default!, default!, default!);
		_loggerMock!.Received(1).Log(LogLevel.Debug, Arg.Any<EventId>(), Arg.Is<object>(o => o!.ToString()! == "Discord reported no user with ID 404."), Arg.Any<NotFoundException>(), Arg.Any<Func<object, Exception?, string>>());
		VerifyLogged(LogLevel.Information, "User not shown: no Discord user with ID 404.");
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandExecuted(default!);
	}

	[TestMethod]
	public async Task HandlePlayer_SaysSomethingWentWrong_WhenLoadingTheUserFails()
	{
		// Arrange.
		SetCommand("user");
		InvalidOperationException ex = new("Discord is down");
		_discordClientMock!.GetUserAsync(5UL).Returns<IDiscordUser>(_ => throw ex);

		// Act.
		await _commands!.HandlePlayer(_ctxMock!, "-i", "5");

		// Assert.
		await _messageServiceMock!.Received(1).SaySomethingWentWrong(_channelMock!, _memberMock!, "TestGuild");
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().SayNoResults(default!, default!);
		_loggerMock!.Received(1).Log(LogLevel.Error, Arg.Any<EventId>(), Arg.Any<object>(), ex, Arg.Any<Func<object, Exception?, string>>());
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandExecuted(default!);
	}

	[TestMethod]
	public async Task HandlePlayer_SaysMustBeNumber_WhenIdIsNotANumber()
	{
		// Arrange.
		SetCommand("user");

		// Act.
		await _commands!.HandlePlayer(_ctxMock!, "-i", "abc");

		// Assert.
		await _messageServiceMock!.Received(1).SayMustBeNumber(_channelMock!);
		await _discordClientMock!.DidNotReceiveWithAnyArgs().GetUserAsync(default);
		VerifyLogged(LogLevel.Information, "User not shown: ID abc is not a number.");
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandExecuted(default!);
	}

	[TestMethod]
	public async Task HandlePlayer_ShowsMember_WhenOneUsernameMatches()
	{
		// Arrange.
		SetCommand("user");
		IDiscordMember bob = CreateServerMember("Bob", "0042", "[NLBE] Bob");
		SetServerMembers(CreateServerMember("Alice", "0001", "Alice"), bob);

		// Act.
		await _commands!.HandlePlayer(_ctxMock!, "bob");

		// Assert.
		await _userServiceMock!.Received(1).ShowMemberInfo(_channelMock!, bob);
		await _messageServiceMock!.Received(1).ConfirmCommandExecuted(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandFailed(default!);
	}

	[TestMethod]
	public async Task HandlePlayer_MatchesOnDiscriminator_WhenSearchingWithHash()
	{
		// Arrange.
		SetCommand("user");
		IDiscordMember second = CreateServerMember("Bob", "0002", "Bob");
		SetServerMembers(CreateServerMember("Bob", "0001", "Bob"), second);

		// Act.
		await _commands!.HandlePlayer(_ctxMock!, "bob#0002");

		// Assert.
		await _userServiceMock!.Received(1).ShowMemberInfo(_channelMock!, second);
	}

	[TestMethod]
	public async Task HandlePlayer_SaysNotFound_WhenNoUsernameMatches()
	{
		// Arrange.
		SetCommand("user");
		SetServerMembers(CreateServerMember("Alice", "0001", "Alice"), CreateServerMember("Bob", "0002", "Bob"));

		// Act.
		await _commands!.HandlePlayer(_ctxMock!, "carl");

		// Assert.
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock, "TestGuild", "**Gebruiker(**`carl`**) kon niet gevonden worden! (In een lijst van 2 gebruikers)**", MessageSeverity.Warning);
		await _userServiceMock!.DidNotReceiveWithAnyArgs().ShowMemberInfo(default!, default!);
		VerifyLogged(LogLevel.Information, "User not shown: no match for carl among 2 members.");
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandExecuted(default!);
	}

	[TestMethod]
	public async Task HandlePlayer_ShowsChosenMember_WhenSeveralMatchAndANumberIsReplied()
	{
		// Arrange.
		SetCommand("user");
		IDiscordMember second = CreateServerMember("Bobby", "0002", "Bobby");
		SetServerMembers(CreateServerMember("Bob", "0001", "Bob"), second);
		SetupReply("2");

		// Act.
		await _commands!.HandlePlayer(_ctxMock!, "bob");

		// Assert.
		await _messageServiceMock!.Received(1).SayMultipleResults(_channelMock!, Arg.Is<string>(s => s.Contains("1. `Bob#0001`") && s.Contains("2. `Bobby#0002`")));
		await _userServiceMock!.Received(1).ShowMemberInfo(_channelMock!, second);
	}

	[TestMethod]
	[DataRow("3", "SayNumberTooBig", "User not shown: choice 3 is not in the list of 2 users.")]
	[DataRow("0", "SayNumberTooSmall", "User not shown: choice 0 is not in the list of 2 users.")]
	[DataRow("twee", "SayMustBeNumber", "User not shown: choice twee is not a number.")]
	public async Task HandlePlayer_ExplainsInvalidChoice_WhenReplyIsNotAListedNumber(string reply, string expectedMessage, string expectedLog)
	{
		// Arrange.
		SetCommand("user");
		SetServerMembers(CreateServerMember("Bob", "0001", "Bob"), CreateServerMember("Bobby", "0002", "Bobby"));
		SetupReply(reply);

		// Act.
		await _commands!.HandlePlayer(_ctxMock!, "bob");

		// Assert.
		Assert.AreEqual(1, _messageServiceMock!.ReceivedCalls().Count(call => call.GetMethodInfo().Name == expectedMessage));
		await _userServiceMock!.DidNotReceiveWithAnyArgs().ShowMemberInfo(default!, default!);
		VerifyLogged(LogLevel.Information, expectedLog);
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandExecuted(default!);
	}

	[TestMethod]
	public async Task HandlePlayer_ShowsMemberOfTheReaction_WhenNoReplyIsGivenButAnEmojiIsClicked()
	{
		// Arrange.
		SetCommand("user");
		IDiscordMember second = CreateServerMember("Bobby", "0002", "Bobby");
		SetServerMembers(CreateServerMember("Bob", "0001", "Bob"), second);
		IDiscordMessage listMessage = SetupReactionsOnList(reactedNumbers: [2]);

		// Act.
		await _commands!.HandlePlayer(_ctxMock!, "bob");

		// Assert.
		await listMessage.Received().GetReactionsAsync(Arg.Any<IDiscordEmoji>());
		await _userServiceMock!.Received(1).ShowMemberInfo(_channelMock!, second);
	}

	[TestMethod]
	public async Task HandlePlayer_SaysOnlyOneReactionAllowed_WhenSeveralEmojisAreClicked()
	{
		// Arrange.
		SetCommand("user");
		SetServerMembers(CreateServerMember("Bob", "0001", "Bob"), CreateServerMember("Bobby", "0002", "Bobby"));
		SetupReactionsOnList(reactedNumbers: [1, 2]);

		// Act.
		await _commands!.HandlePlayer(_ctxMock!, "bob");

		// Assert.
		await _channelMock!.Received(1).SendMessageAsync(EmbedArg.Is(MessageSeverity.Warning, "**Je mocht maar 1 reactie geven!**"));
		await _userServiceMock!.DidNotReceiveWithAnyArgs().ShowMemberInfo(default!, default!);
		VerifyLogged(LogLevel.Information, "User not shown: 2 emojis clicked instead of 1.");
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandExecuted(default!);
	}

	[TestMethod]
	public async Task HandlePlayer_SaysNotAnOption_WhenClickedEmojiIsBeyondTheList()
	{
		// Arrange.
		SetCommand("user");
		SetServerMembers(CreateServerMember("Bob", "0001", "Bob"), CreateServerMember("Bobby", "0002", "Bobby"));
		SetupReactionsOnList(reactedNumbers: [5]);

		// Act.
		await _commands!.HandlePlayer(_ctxMock!, "bob");

		// Assert.
		await _channelMock!.Received(1).SendMessageAsync(EmbedArg.Is(MessageSeverity.Warning, "**Dat was geen van de optionele emoji's!**"));
		VerifyLogged(LogLevel.Information, "User not shown: the clicked emoji is not one of the 2 options.");
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandExecuted(default!);
	}

	[TestMethod]
	public async Task HandlePlayer_SaysNoResponse_WhenNeitherReplyNorReactionIsGiven()
	{
		// Arrange.
		SetCommand("user");
		SetServerMembers(CreateServerMember("Bob", "0001", "Bob"), CreateServerMember("Bobby", "0002", "Bobby"));
		SetupReactionsOnList(reactedNumbers: []);

		// Act.
		await _commands!.HandlePlayer(_ctxMock!, "bob");

		// Assert.
		await _messageServiceMock!.Received(1).SayNoResponse(_channelMock!);
		await _userServiceMock!.DidNotReceiveWithAnyArgs().ShowMemberInfo(default!, default!);
		VerifyLogged(LogLevel.Information, "User not shown: no choice made from 2 matches for bob.");
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandExecuted(default!);
	}

	[TestMethod]
	public async Task HandlePlayer_SaysNoResponse_WhenTheReplyTimesOutAndTheListWasNotPosted()
	{
		// Arrange.
		SetCommand("user");
		SetServerMembers(CreateServerMember("Bob", "0001", "Bob"), CreateServerMember("Bobby", "0002", "Bobby"));
		SetupInteractivity(timedOut: true, reply: null);
		_messageServiceMock!.SayMultipleResults(_channelMock!, Arg.Any<string>()).Returns((IDiscordMessage?) null);

		// Act.
		await _commands!.HandlePlayer(_ctxMock!, "bob");

		// Assert.
		await _messageServiceMock!.Received(1).SayNoResponse(_channelMock!);
		VerifyLogged(LogLevel.Information, "User not shown: no choice made from 2 matches for bob.");
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandExecuted(default!);
	}

	[TestMethod]
	public async Task HandlePlayer_AsksToBeMoreSpecific_WhenTheListOfMatchesIsTooLong()
	{
		// Arrange.
		SetCommand("user");
		SetServerMembers([.. Enumerable.Range(1, 60).Select(i => CreateServerMember($"Player_with_a_long_name_{i}", $"{i:0000}", "Player"))]);

		// Act.
		await _commands!.HandlePlayer(_ctxMock!, "player");

		// Assert.
		await _messageServiceMock!.Received(1).SayBeMoreSpecific(_channelMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().SayMultipleResults(default!, default!);
		VerifyLogged(LogLevel.Information, "User not shown: too many matches (60) for player.");
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandExecuted(default!);
	}

	#endregion

	#region UserList

	[TestMethod]
	public async Task HandlePlayerList_ListsAllMembers_SortedByUsername_WhenNoOptionIsGiven()
	{
		// Arrange.
		SetCommand("userlist");
		IDiscordMember bobby = CreateServerMember("Bobby", "0002", "[TAG] Bobby");
		IDiscordMember alice = CreateServerMember("Alice", "0003", "Alice");
		IDiscordMember bob = CreateServerMember("Bob", "0001", "[TAG] Bob");
		SetServerMembers(bobby, alice, bob);

		// Act.
		await _commands!.HandlePlayerList(_ctxMock!);

		// Assert.
		_userServiceMock!.Received(1).ListInMemberEmbed(3, Arg.Is<List<IDiscordMember>>(l => l.SequenceEqual(new[] { alice, bob, bobby })), "ud");
		await VerifyUserListEmbed("Gebruikerslijst [TestGuild: 3] (Gevonden: 3) (Gesorteerd: alfabetisch)");
	}

	[TestMethod]
	[DataRow("bo", new[] { "Bob", "Bobby" })]
	[DataRow("0003", new[] { "Alice" })]
	[DataRow("bob#0001", new[] { "Bob" })]
	public async Task HandlePlayerList_SearchesUsernameAndDiscriminator_WhenNoOptionIsGiven(string term, string[] expectedUsernames)
	{
		// Arrange.
		SetCommand("userlist");
		SetServerMembers(CreateServerMember("Bobby", "0002", "Bobby"), CreateServerMember("Alice", "0003", "Alice"), CreateServerMember("Bob", "0001", "Bob"));

		// Act.
		await _commands!.HandlePlayerList(_ctxMock!, term);

		// Assert.
		_userServiceMock!.Received(1).ListInMemberEmbed(3, Arg.Is<List<IDiscordMember>>(l => l.Select(m => m.Username).SequenceEqual(expectedUsernames)), "ud");
	}

	[TestMethod]
	[DataRow("-n!u", new[] { "Zed" })]
	[DataRow("-!n", new[] { "NLBE_fan", "Plain", "x[NLBE]Solo" })]
	[DataRow("-!nu", new[] { "NLBE_fan", "Plain" })]
	public async Task HandlePlayerList_ExcludesMatches_ForTheFieldsAfterAnExclamationMark(string option, string[] expectedUsernames)
	{
		// Arrange.
		SetCommand("userlist");
		SetServerMembers(
			CreateServerMember("Zed", "0001", "[NLBE] Zed"),
			CreateServerMember("[NLBE]Fan", "0002", "[NLBE] Fan"),
			CreateServerMember("NLBE_fan", "0003", "[TAG] Fan"),
			CreateServerMember("Plain", "0004", "Plain"),
			CreateServerMember("x[NLBE]Solo", "0005", "Solo"));

		// Act.
		await _commands!.HandlePlayerList(_ctxMock!, option, "[NLBE]");

		// Assert.
		_userServiceMock!.Received(1).ListInMemberEmbed(3, Arg.Is<List<IDiscordMember>>(l => l.Select(m => m.Username).SequenceEqual(expectedUsernames)), option);
	}

	[TestMethod]
	[DataRow("-x")]
	[DataRow("-uz")]
	[DataRow("-")]
	public async Task HandlePlayerList_SaysOptionDoesNotExist_WhenOptionIsUnknown(string option)
	{
		// Arrange.
		SetCommand("userlist");
		SetServerMembers(CreateServerMember("Alice", "0001", "Alice"));

		// Act.
		await _commands!.HandlePlayerList(_ctxMock!, option, "Alice");

		// Assert.
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock, "TestGuild", "**Oei! De parameter waarop gezocht moet worden (`" + option + "`) bestaat niet!**", MessageSeverity.Warning);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().CreateEmbed(default!, default!);
		VerifyLogged(LogLevel.Information, "User list not shown: option " + option + " does not exist.");
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandExecuted(default!);
	}

	[TestMethod]
	public async Task HandlePlayerList_ListsMembersWithoutAccountDateLast_Alphabetically_WhenSortedByDate()
	{
		// Arrange.
		SetCommand("userlist");
		IDiscordMember zoe = CreateServerMember("Zoe", "0001", "[NLBE] Zoe");
		IDiscordMember dated = CreateServerMember("Dated", "0002", "[NLBE] Dated");
		IDiscordMember amy = CreateServerMember("Amy", "0003", "[NLBE] Amy");
		SetServerMembers(zoe, dated, amy);
		SetupAccount("Dated", 1, createdAt: new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
		_accountsRepositoryMock!.SearchByNameAsync(WorldOfTanksBlitzApi.SearchType.Exact, "Zoe").Returns([]);
		SetupAccount("Amy", 3, createdAt: null);

		// Act.
		await _commands!.HandlePlayerList(_ctxMock!, "-on", "[NLBE]");

		// Assert.
		_userServiceMock!.Received(1).ListInMemberEmbed(3, Arg.Is<List<IDiscordMember>>(l => l.SequenceEqual(new[] { dated, amy, zoe })), "-on");
		await VerifyUserListEmbed("Gebruikerslijst [TestGuild: 3] (Gevonden: 3) (Gesorteerd: Creatie WG account)");
	}

	[TestMethod]
	public async Task HandlePlayerList_ListsEveryMember_WhenAccountsShareTheSameDate()
	{
		// Arrange.
		SetCommand("userlist");
		DateTime sameDay = new(2021, 4, 1, 0, 0, 0, DateTimeKind.Utc);
		IDiscordMember first = CreateServerMember("First", "0001", "[NLBE] First");
		IDiscordMember second = CreateServerMember("Second", "0002", "[NLBE] Second");
		SetServerMembers(first, second);
		SetupAccount("First", 1, clanJoinedAt: sameDay);
		SetupAccount("Second", 2, clanJoinedAt: sameDay);

		// Act.
		await _commands!.HandlePlayerList(_ctxMock!, "-cn", "[NLBE]");

		// Assert.
		_userServiceMock!.Received(1).ListInMemberEmbed(3, Arg.Is<List<IDiscordMember>>(l => l.Count == 2 && l.Contains(first) && l.Contains(second)), "-cn");
		await _messageServiceMock!.DidNotReceive().SendMessage(_channelMock!, _memberMock, "TestGuild", Arg.Is<string>(s => s.Contains("Kon gegevens niet nakijken")), Arg.Any<MessageSeverity>());
	}

	[TestMethod]
	public async Task HandlePlayerList_ListsMembersWhoseUsernameMatches_WhenOptionUIsGiven()
	{
		// Arrange.
		SetCommand("userlist");
		IDiscordMember bobby = CreateServerMember("Bobby", "0002", "[TAG] Bobby");
		IDiscordMember bob = CreateServerMember("Bob", "0001", "[TAG] Bob");
		SetServerMembers(bobby, CreateServerMember("Alice", "0003", "Alice"), bob);

		// Act.
		await _commands!.HandlePlayerList(_ctxMock!, "-u", "bo");

		// Assert.
		_userServiceMock!.Received(1).ListInMemberEmbed(3, Arg.Is<List<IDiscordMember>>(l => l.SequenceEqual(new[] { bob, bobby })), "-u");
		await VerifyUserListEmbed("Gebruikerslijst [TestGuild: 3] (Gevonden: 2) (Gesorteerd: alfabetisch)");
	}

	[TestMethod]
	public async Task HandlePlayerList_ListsMembersWhoseDiscriminatorMatches_WhenOptionDIsGiven()
	{
		// Arrange.
		SetCommand("userlist");
		IDiscordMember match = CreateServerMember("Bob", "0098", "Bob");
		SetServerMembers(match, CreateServerMember("Alice", "0001", "Alice"));

		// Act.
		await _commands!.HandlePlayerList(_ctxMock!, "-d", "98");

		// Assert.
		_userServiceMock!.Received(1).ListInMemberEmbed(3, Arg.Is<List<IDiscordMember>>(l => l.SequenceEqual(new[] { match })), "-d");
	}

	[TestMethod]
	public async Task HandlePlayerList_ListsMembersWhoseNicknameMatches_WhenOptionNIsGiven()
	{
		// Arrange.
		SetCommand("userlist");
		IDiscordMember nlbe = CreateServerMember("Zed", "0001", "[NLBE] Zed");
		SetServerMembers(nlbe, CreateServerMember("NLBE_fan", "0002", "[TAG] Fan"));

		// Act.
		await _commands!.HandlePlayerList(_ctxMock!, "-n", "[NLBE]");

		// Assert.
		_userServiceMock!.Received(1).ListInMemberEmbed(3, Arg.Is<List<IDiscordMember>>(l => l.SequenceEqual(new[] { nlbe })), "-n");
	}

	[TestMethod]
	public async Task HandlePlayerList_SortsByNickname_WhenOptionBIsGiven()
	{
		// Arrange.
		SetCommand("userlist");
		IDiscordMember a = CreateServerMember("Zed", "0001", "[NLBE] Anna");
		IDiscordMember b = CreateServerMember("Amy", "0002", "[NLBE] Bea");
		SetServerMembers(b, a);

		// Act.
		await _commands!.HandlePlayerList(_ctxMock!, "-nb", "[NLBE]");

		// Assert.
		_userServiceMock!.Received(1).ListInMemberEmbed(3, Arg.Is<List<IDiscordMember>>(l => l.SequenceEqual(new[] { a, b })), "-nb");
	}

	[TestMethod]
	public async Task HandlePlayerList_SaysNoUsersFound_WhenNothingMatches()
	{
		// Arrange.
		SetCommand("userlist");
		SetServerMembers(CreateServerMember("Alice", "0001", "Alice"));

		// Act.
		await _commands!.HandlePlayerList(_ctxMock!, "xyz");

		// Assert.
		_userServiceMock!.DidNotReceiveWithAnyArgs().ListInMemberEmbed(default, default!, default!);
		await _messageServiceMock!.Received(1).CreateEmbed(_channelMock!, Arg.Is<EmbedOptions>(o =>
			o.Title == "Gebruikerslijst [TestGuild: 1] (Gevonden: 0) (Gesorteerd: alfabetisch)" &&
			o.Description == "Geen gebruikers gevonden die voldoen aan de zoekterm!" &&
			o.Severity == MessageSeverity.Warning &&
			o.Fields!.Count == 0));
		VerifyLogged(LogLevel.Information, "User list shown: 0 of 1 members match xyz (option ud).");
	}

	[TestMethod]
	public async Task HandlePlayerList_SortsByAccountCreation_NewestFirst_WhenOptionOIsGiven()
	{
		// Arrange.
		SetCommand("userlist");
		IDiscordMember old = CreateServerMember("Old", "0001", "[NLBE] OldPlayer");
		IDiscordMember recent = CreateServerMember("New", "0002", "[NLBE] NewPlayer");
		SetServerMembers(old, recent);
		SetupAccount("OldPlayer", 1, createdAt: new DateTime(2015, 1, 1, 0, 0, 0, DateTimeKind.Utc));
		SetupAccount("NewPlayer", 2, createdAt: new DateTime(2023, 6, 1, 0, 0, 0, DateTimeKind.Utc));

		// Act.
		await _commands!.HandlePlayerList(_ctxMock!, "-on", "[NLBE]");

		// Assert.
		_userServiceMock!.Received(1).ListInMemberEmbed(3, Arg.Is<List<IDiscordMember>>(l => l.SequenceEqual(new[] { recent, old })), "-on");
		await VerifyUserListEmbed("Gebruikerslijst [TestGuild: 2] (Gevonden: 2) (Gesorteerd: Creatie WG account)");
	}

	[TestMethod]
	public async Task HandlePlayerList_SortsByClanJoinDate_NewestFirst_WhenOptionCIsGiven()
	{
		// Arrange.
		SetCommand("userlist");
		IDiscordMember veteran = CreateServerMember("Vet", "0001", "[NLBE] Veteran");
		IDiscordMember rookie = CreateServerMember("Rook", "0002", "[NLBE] Rookie");
		SetServerMembers(veteran, rookie);
		SetupAccount("Veteran", 1, clanJoinedAt: new DateTime(2018, 3, 1, 0, 0, 0, DateTimeKind.Utc));
		SetupAccount("Rookie", 2, clanJoinedAt: new DateTime(2024, 9, 1, 0, 0, 0, DateTimeKind.Utc));

		// Act.
		await _commands!.HandlePlayerList(_ctxMock!, "-cn", "[NLBE]");

		// Assert.
		_userServiceMock!.Received(1).ListInMemberEmbed(3, Arg.Is<List<IDiscordMember>>(l => l.SequenceEqual(new[] { rookie, veteran })), "-cn");
		await VerifyUserListEmbed("Gebruikerslijst [TestGuild: 2] (Gevonden: 2) (Gesorteerd: Clanjoindatum)");
	}

	[TestMethod]
	public async Task HandlePlayerList_ReportsAccount_WhenItsDetailsCannotBeLoaded()
	{
		// Arrange.
		SetCommand("userlist");
		SetServerMembers(CreateServerMember("Broken", "0001", "[NLBE] Broken"));
		_accountsRepositoryMock!.SearchByNameAsync(WorldOfTanksBlitzApi.SearchType.Exact, "Broken").Returns([new WotbAccountListItem { AccountId = 7, Nickname = "Broken" }]);
		_accountsRepositoryMock.GetByIdAsync(7).Returns<WotbAccountInfo?>(_ => throw new InvalidOperationException("API down"));

		// Act.
		await _commands!.HandlePlayerList(_ctxMock!, "-on", "[NLBE]");

		// Assert.
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock, "TestGuild", "**Kon gegevens niet nakijken bij **`Broken`** met als ID **`7`", MessageSeverity.Error);
		VerifyLoggedWarning("Could not load the account details of Broken (7) for the user list.");
	}

	#endregion

	private static IDiscordMember CreateServerMember(string username, string discriminator, string displayName)
	{
		IDiscordMember member = Substitute.For<IDiscordMember>();
		member.Username.Returns(username);
		member.Discriminator.Returns(discriminator);
		member.DisplayName.Returns(displayName);
		return member;
	}

	private void SetServerMembers(params IDiscordMember[] members)
	{
		_guildMock!.GetAllMembersAsync().Returns(members);
	}

	private void SetupReply(string content)
	{
		IDiscordMessage reply = Substitute.For<IDiscordMessage>();
		reply.Content.Returns(content);
		SetupInteractivity(timedOut: false, reply);
	}

	private void SetupInteractivity(bool timedOut, IDiscordMessage? reply)
	{
		IDiscordInteractivityResult<IDiscordMessage> result = Substitute.For<IDiscordInteractivityResult<IDiscordMessage>>();
		result.TimedOut.Returns(timedOut);
		result.Result.Returns(reply!);
		IDiscordInteractivityExtension interactivity = Substitute.For<IDiscordInteractivityExtension>();
		interactivity.WaitForMessageAsync(Arg.Any<Func<IDiscordMessage, bool>>()).Returns(result);
		IDiscordClient client = Substitute.For<IDiscordClient>();
		client.GetInteractivity().Returns(interactivity);
		_ctxMock!.Client.Returns(client);
	}

	/// <summary>
	/// Lets the reply time out and makes the caller react to the list of matches with the given number emojis.
	/// </summary>
	private IDiscordMessage SetupReactionsOnList(int[] reactedNumbers)
	{
		SetupInteractivity(timedOut: true, reply: null);
		IDiscordUser caller = Substitute.For<IDiscordUser>();
		caller.Id.Returns(42UL);
		_ctxMock!.User.Returns(caller);

		IDiscordMessage listMessage = Substitute.For<IDiscordMessage>();
		_messageServiceMock!.SayMultipleResults(_channelMock!, Arg.Any<string>()).Returns(listMessage);

		for (int number = 1; number <= 10; number++)
		{
			string name = Emoj.GetName(number);
			IDiscordEmoji emoji = Substitute.For<IDiscordEmoji>();
			emoji.Name.Returns(name);
			_discordMessageUtilsMock!.Configure().GetDiscordEmoji(name).Returns(emoji);
			_discordMessageUtilsMock!.GetEmojiAsString(name).Returns(name);
			listMessage.GetReactionsAsync(emoji).Returns(reactedNumbers.Contains(number) ? [caller] : []);
		}

		return listMessage;
	}

	private void SetupAccount(string nickname, long accountId, DateTime? createdAt = null, DateTime? clanJoinedAt = null)
	{
		_accountsRepositoryMock!.SearchByNameAsync(WorldOfTanksBlitzApi.SearchType.Exact, nickname).Returns([new WotbAccountListItem { AccountId = accountId, Nickname = nickname }]);
		_accountsRepositoryMock.GetByIdAsync(accountId).Returns(new WotbAccountInfo { AccountId = accountId, Nickname = nickname, CreatedAt = createdAt });
		_clansRepositoryMock!.GetAccountClanInfoAsync(accountId).Returns(new WotbAccountClanInfo { AccountId = accountId, JoinedAt = clanJoinedAt });
	}

	private async Task VerifyUserListEmbed(string title)
	{
		await _messageServiceMock!.Received(1).CreateEmbed(_channelMock!, Arg.Is<EmbedOptions>(o => o.Title == title && o.Description == string.Empty));
		await _messageServiceMock!.Received(1).ConfirmCommandExecuted(_messageMock!);
	}

	private void VerifyLoggedWarning(string text)
	{
		_loggerMock!.Received(1).Log(
			LogLevel.Warning,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains(text)),
			Arg.Any<Exception?>(),
			Arg.Any<Func<object, Exception?, string>>());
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

	private static TankHof Hof(string player, string tank, int damage, int tier)
	{
		return new($"https://replays/{player}/{tank}", player, tank, damage, tier);
	}

	#region Refactored commands

	[TestMethod]
	[DataRow("1", "1ste toernooi")]
	[DataRow("2", "2de toernooi")]
	public async Task HandleTournaments_ShowsRequestedTournament_WhenNumberIsValid(string number, string expectedTitle)
	{
		// Arrange.
		SetCommand("Tournaments", TournamentDirectorsRoleId);
		WotbTournamentInfo first = new()
		{
			Title = "First"
		};
		WotbTournamentInfo second = new()
		{
			Title = "Second"
		};
		_tournamentServiceMock!.InitialiseTournaments(false).Returns(Task.FromResult<List<WotbTournamentInfo>>([first, second]));

		// Act.
		await _commands!.HandleTournaments(_ctxMock!, number);

		// Assert.
		await _tournamentServiceMock.Received(1).ShowTournamentInfo(_channelMock!, number == "1" ? first : second, expectedTitle);
	}

	[TestMethod]
	[DataRow("abc")]
	[DataRow("0")]
	public async Task HandleTournaments_ListsTournaments_WhenNoValidNumberIsGiven(string argument)
	{
		// Arrange.
		SetCommand("Tournaments", TournamentDirectorsRoleId);
		WotbTournamentInfo single = new()
		{
			Title = "Single",
			RegistrationStartAt = new DateTime(2026, 1, 2, 12, 0, 0, DateTimeKind.Utc)
		};
		single.Stages.Add(new WotbTournamentStage { MinTier = 8, MaxTier = 8 });
		WotbTournamentInfo range = new()
		{
			Title = "Range"
		};
		range.Stages.Add(new WotbTournamentStage { MinTier = 6, MaxTier = 7 });
		range.Stages.Add(new WotbTournamentStage { MinTier = 9, MaxTier = 10 });
		_tournamentServiceMock!.InitialiseTournaments(false).Returns(Task.FromResult<List<WotbTournamentInfo>>([single, range, new WotbTournamentInfo { Title = "Plain" }]));

		// Act.
		await _commands!.HandleTournaments(_ctxMock!, argument);

		// Assert.
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", Arg.Is<string>(s =>
			s.Contains("1: Single -> Tier: VIII -> Registraties: ") &&
			s.Contains("2: Range -> Tiers: VI - X -> Registraties: ? - ?") &&
			s.Contains("3: Plain -> Registraties: ? - ?")), MessageSeverity.Information);
		await _messageServiceMock!.Received(1).ConfirmCommandExecuted(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandFailed(default!);
	}

	[TestMethod]
	public async Task HandleTournaments_SaysNoneCouldBeLoaded_WhenThereAreNoTournaments()
	{
		// Arrange.
		SetCommand("Tournaments", TournamentDirectorsRoleId);
		_tournamentServiceMock!.InitialiseTournaments(false).Returns(Task.FromResult<List<WotbTournamentInfo>>([]));

		// Act.
		await _commands!.HandleTournaments(_ctxMock!);

		// Assert.
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", "**Geen enkel toernooi kon ingeladen worden.**", MessageSeverity.Error);
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandExecuted(default!);
	}

	[TestMethod]
	public async Task HandleTeams_UsesTheStoredName_WhenTheMemberCannotBeLoaded()
	{
		// Arrange.
		SetCommand("Teams", NlbeRoleId);
		Tier tier = new()
		{
			TierNummer = "8",
			Organisator = "Organizer"
		};
		tier.AddDeelnemer("Stored name", 1);
		List<Tier> tiers = [tier];
		_guildMock!.GetMemberAsync(1).Returns<IDiscordMember?>(_ => throw new InvalidOperationException("Gone"));
		_tournamentServiceMock!.ReadTeams(_channelMock!, _memberMock!, "TestGuild", Arg.Any<string[]>()).Returns(tiers);
		_tournamentServiceMock!.GetIndividualParticipants(tiers, _guildMock).Returns([new(1, "Stored name")]);

		// Act.
		await _commands!.HandleTeams(_ctxMock!);

		// Assert.
		await _messageServiceMock!.Received(1).CreateEmbed(_channelMock!, Arg.Is<EmbedOptions>(o => o.Fields.Count == 1 && o.Fields[0].Value.Contains("1. Stored name")));
	}

	[TestMethod]
	public async Task HandleTeams_ContinuesInANextField_WhenTheNamesDoNotFitInOneField()
	{
		// Arrange.
		SetCommand("Teams", NlbeRoleId);
		Tier tier8 = new()
		{
			TierNummer = ":eight:",
			Index = 8,
			Organisator = "Organizer"
		};
		Tier tier9 = new()
		{
			TierNummer = ":nine:",
			Index = 9,
			Organisator = "Organizer"
		};
		List<Tuple<ulong, string>> participants = [];

		for (ulong id = 1; id <= 60; id++)
		{
			string name = "[NLBE2] " + "Player".PadRight(22, 'x') + id.ToString("D2");
			tier8.AddDeelnemer(InGameName.Format(name), id);
			participants.Add(new(id, name));
		}

		tier9.AddDeelnemer("Other", 61);
		List<Tier> tiers = [tier8, tier9];
		_guildMock!.GetMemberAsync(Arg.Any<ulong>()).Returns((IDiscordMember?) null);
		_tournamentServiceMock!.ReadTeams(_channelMock!, _memberMock!, "TestGuild", Arg.Any<string[]>()).Returns(tiers);
		_tournamentServiceMock!.GetIndividualParticipants(tiers, _guildMock).Returns(participants);

		// Act.
		await _commands!.HandleTeams(_ctxMock!);

		// Assert.
		EmbedOptions options = (EmbedOptions) _messageServiceMock!.ReceivedCalls().Single(call => call.GetMethodInfo().Name == nameof(IMessageService.CreateEmbed)).GetArguments()[1]!;
		Assert.IsTrue(options.Fields.All(field => field.Value.Length <= 1024));
		Assert.AreEqual("Tier VIII", options.Fields[0].Name);
		Assert.AreEqual("Tier VIII (vervolg)", options.Fields[1].Name);
		string all = string.Concat(options.Fields.Select(field => field.Value));
		Assert.IsTrue(participants.All(participant => all.Split(InGameName.Format(participant.Item2)).Length == 3), "Everyone is listed in the tier and in the list of all participants.");
	}

	[TestMethod]
	public async Task HandleTeams_LogsThatThereAreNoParticipants_WhenNoTierHasTeams()
	{
		// Arrange.
		SetCommand("Teams", NlbeRoleId);
		_tournamentServiceMock!.ReadTeams(_channelMock!, _memberMock!, "TestGuild", Arg.Any<string[]>()).Returns([]);

		// Act.
		await _commands!.HandleTeams(_ctxMock!);

		// Assert.
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().CreateEmbed(default!, default!);
		VerifyLogged(LogLevel.Information, "Teams: the tournament has no participants yet.");
	}

	[TestMethod]
	public async Task HandleClanMembers_JoinsTheWordsAfterTheOption_WhenSeveralWordsAreGiven()
	{
		// Arrange.
		SetCommand("Clanmembers");
		_clanServiceMock!.SearchForClan(_channelMock!, _memberMock!, "TestGuild", "Some Clan", true, Arg.Any<IDiscordUser>()).Returns((WotbClanListItem?) null);

		// Act.
		await _commands!.HandleClanMembers(_ctxMock!, "-d", "Some", "Clan");

		// Assert.
		await _clanServiceMock.Received(1).SearchForClan(_channelMock!, _memberMock!, "TestGuild", "Some Clan", true, Arg.Any<IDiscordUser>());
	}

	[TestMethod]
	public async Task HandleClanMembers_JoinsAllWords_WhenNoOptionIsGiven()
	{
		// Arrange.
		SetCommand("Clanmembers");
		_clanServiceMock!.SearchForClan(_channelMock!, _memberMock!, "TestGuild", "Some Clan", true, Arg.Any<IDiscordUser>()).Returns((WotbClanListItem?) null);

		// Act.
		await _commands!.HandleClanMembers(_ctxMock!, "Some", "Clan");

		// Assert.
		await _clanServiceMock.Received(1).SearchForClan(_channelMock!, _memberMock!, "TestGuild", "Some Clan", true, Arg.Any<IDiscordUser>());
	}

	[TestMethod]
	public async Task HandleHelp_ListsEachAllowedCommandOnce_WhenNoCommandIsGiven()
	{
		// Arrange.
		SetCommand("Help");
		IDiscordCommand map = Substitute.For<IDiscordCommand>();
		map.Name.Returns("Map");
		map.ExecutionChecks.Returns([new RequireConfiguredServerAttribute()]);
		IDiscordCommand teams = Substitute.For<IDiscordCommand>();
		teams.Name.Returns("Teams");
		teams.ExecutionChecks.Returns([new RequireConfiguredServerAttribute(), new RequireBotRolesAttribute(BotRole.Nlbe, BotRole.Nlbe2)]);
		ICommandsNextExtension commandsNext = Substitute.For<ICommandsNextExtension>();
		commandsNext.RegisteredCommands.Returns(new Dictionary<string, IDiscordCommand> { { "map", map }, { "m", map }, { "teams", teams } });
		_ctxMock!.CommandsNext.Returns(commandsNext);

		// Act.
		await _commands!.HandleHelp(_ctxMock!);

		// Assert.
		await _messageServiceMock!.Received(1).CreateEmbed(_channelMock!, Arg.Is<EmbedOptions>(o =>
			o.Title == "Help" &&
			o.Fields.Count == 1 &&
			o.Fields[0].Name == "Commando's" &&
			o.Fields[0].Value == "Map" + Environment.NewLine));
		await _messageServiceMock!.Received(1).ConfirmCommandExecuted(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandFailed(default!);
	}

	[TestMethod]
	public async Task HandleHelp_ShowsArgumentsAliasesDescriptionAndExample_WhenTheCommandExists()
	{
		// Arrange.
		SetCommand("Help");
		IDiscordCommand command = Substitute.For<IDiscordCommand>();
		command.Name.Returns("Tournament");
		command.Overloads.Returns([CreateOverload("type", "optioneel_hoeveelste__start_vanaf_1")]);
		command.Aliases.Returns(["to", "t"]);
		command.Description.Returns("Maakt een toernooi.Bijvoorbeeld:`nlbe toernooi`");
		ICommandsNextExtension commandsNext = Substitute.For<ICommandsNextExtension>();
		commandsNext.RegisteredCommands.Returns(new Dictionary<string, IDiscordCommand> { { "tournament", command } });
		_ctxMock!.CommandsNext.Returns(commandsNext);

		// Act.
		await _commands!.HandleHelp(_ctxMock!, "TOURNAMENT");

		// Assert.
		await _messageServiceMock!.Received(1).CreateEmbed(_channelMock!, Arg.Is<EmbedOptions>(o =>
			o.Title == "Help voor `tournament`" &&
			o.Fields.Count == 5 &&
			o.Fields[0].Name == "Commando" && o.Fields[0].Value == "Tournament" &&
			o.Fields[1].Name == "Argumenten" && o.Fields[1].Value == "(type) [OPTIONEEL hoeveelste] (start vanaf 1)" &&
			o.Fields[2].Name == "Aliassen" && o.Fields[2].Value == "to, t" &&
			o.Fields[3].Name == "Bijvoorbeeld" && o.Fields[3].Value == "`nlbe toernooi`" &&
			o.Fields[4].Name == "Omschrijving" && o.Fields[4].Value == "Maakt een toernooi."));
	}

	[TestMethod]
	public async Task HandleHelp_ShowsOnlyTheCommandName_WhenTheCommandHasNothingElse()
	{
		// Arrange.
		SetCommand("Help");
		IDiscordCommand command = Substitute.For<IDiscordCommand>();
		command.Name.Returns("Ignore");
		command.Overloads.Returns([CreateOverload()]);
		command.Aliases.Returns(["i"]);
		command.Description.Returns("Negeert commando's.");
		ICommandsNextExtension commandsNext = Substitute.For<ICommandsNextExtension>();
		commandsNext.RegisteredCommands.Returns(new Dictionary<string, IDiscordCommand> { { "ignore", command } });
		_ctxMock!.CommandsNext.Returns(commandsNext);

		// Act.
		await _commands!.HandleHelp(_ctxMock!, "ignore");

		// Assert.
		await _messageServiceMock!.Received(1).CreateEmbed(_channelMock!, Arg.Is<EmbedOptions>(o =>
			o.Fields.Count == 3 &&
			o.Fields[1].Name == "Alias" && o.Fields[1].Value == "i" &&
			o.Fields[2].Name == "Omschrijving" && o.Fields[2].Value == "Negeert commando's."));
	}

	private static DSharpPlus.CommandsNext.CommandOverload CreateOverload(params string[] argumentNames)
	{
		DSharpPlus.CommandsNext.CommandOverload overload = (DSharpPlus.CommandsNext.CommandOverload) System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(DSharpPlus.CommandsNext.CommandOverload));
		List<DSharpPlus.CommandsNext.CommandArgument> arguments = [];

		foreach (string name in argumentNames)
		{
			DSharpPlus.CommandsNext.CommandArgument argument = (DSharpPlus.CommandsNext.CommandArgument) System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(DSharpPlus.CommandsNext.CommandArgument));
			typeof(DSharpPlus.CommandsNext.CommandArgument).GetProperty(nameof(DSharpPlus.CommandsNext.CommandArgument.Name))!.SetValue(argument, name);
			arguments.Add(argument);
		}

		typeof(DSharpPlus.CommandsNext.CommandOverload).GetProperty(nameof(DSharpPlus.CommandsNext.CommandOverload.Arguments))!.SetValue(overload, arguments);
		return overload;
	}

	#endregion

	#region Deputy poll

	private (IDiscordChannel Deputies, IDiscordChannel Polls) ArrangeDeputyPoll()
	{
		SetCommand("Deputypoll", DeputyRoleId);
		IDiscordChannel deputies = SetupChannel(601, (o, id) => o.Deputies = id);
		SetupChannel(602, (o, id) => o.BotNotifications = id);
		IDiscordChannel polls = SetupChannel(603, (o, id) => o.DeputiesPolls = id);
		_channelMock!.Id.Returns(601UL);
		return (deputies, polls);
	}

	private void SetupRole(ulong id, string? mention)
	{
		IDiscordRole? role = null;

		if (mention != null)
		{
			role = Substitute.For<IDiscordRole>();
			role.Mention.Returns(mention);
		}

		_guildMock!.GetRole(id).Returns(role);
	}

	private void SetupConfirmedPlayer(string name, WotbAccountInfo account, params (bool TimedOut, string? Content)[] replies)
	{
		_userServiceMock!.SearchPlayer(_channelMock!, _memberMock!, Arg.Any<IDiscordUser>(), "TestGuild", name).Returns(account);
		SetupReplies(replies);
	}

	private void SetupReplies(params (bool TimedOut, string? Content)[] replies)
	{
		List<IDiscordInteractivityResult<IDiscordMessage>> results = [];

		foreach ((bool timedOut, string? content) in replies)
		{
			IDiscordMessage? reply = null;

			if (content != null)
			{
				reply = Substitute.For<IDiscordMessage>();
				reply.Content.Returns(content);
			}

			IDiscordInteractivityResult<IDiscordMessage> result = Substitute.For<IDiscordInteractivityResult<IDiscordMessage>>();
			result.TimedOut.Returns(timedOut);
			result.Result.Returns(reply!);
			results.Add(result);
		}

		IDiscordInteractivityExtension interactivity = Substitute.For<IDiscordInteractivityExtension>();
		interactivity.WaitForMessageAsync(Arg.Any<Func<IDiscordMessage, bool>>()).Returns(results[0], [.. results.Skip(1)]);
		IDiscordClient client = Substitute.For<IDiscordClient>();
		client.GetInteractivity().Returns(interactivity);
		_ctxMock!.Client.Returns(client);
	}

	[TestMethod]
	public async Task HandleDeputyPoll_PostsPollWithTheStatsOfThePlayer_WhenTheSubjectIsInactive()
	{
		// Arrange. Both dates are a day later in local time (UTC+2 in the tests) than in UTC.
		(_, IDiscordChannel polls) = ArrangeDeputyPoll();
		_options!.Value.RoleIds.DeputyNlbe = 701;
		SetupRole(701, "<@&701>");
		_memberMock!.DisplayName.Returns("[TAG] Moderator_1");
		WotbAccountInfo account = new()
		{
			AccountId = 1,
			Nickname = "Ghost",
			LastBattleTime = new DateTime(2026, 3, 3, 22, 30, 0, DateTimeKind.Utc)
		};
		SetupConfirmedPlayer("Ghost", account, (false, "JA"));
		_clansRepositoryMock!.GetAccountClanInfoAsync(1).Returns(new WotbAccountClanInfo { AccountId = 1, JoinedAt = new DateTime(2025, 12, 31, 23, 0, 0, DateTimeKind.Utc), Clan = new WotbClanInfo { Tag = "NLBE" } });
		_blitzstarsServiceMock!.Get90DayBattles(1).Returns(12);

		// Act.
		await _commands!.HandleDeputyPoll(_ctxMock!, "nlbe", "inactief", "Ghost");

		// Assert.
		await _messageServiceMock!.Received(1).CreateEmbed(polls, Arg.Is<EmbedOptions>(o =>
			o.Content == "<@&701>" &&
			o.Title == "Poll" &&
			o.Author.Name == "[TAG] Moderator_1" &&
			o.Emojis.Count == 3 &&
			o.Description.StartsWith("**Ghost** van **NLBE** heeft zijn laatste battle gespeeld op 4-3-2026 en heeft de laatste 90 dagen **12** battles gespeeld.") &&
			o.Description.Contains("Deze speler sloot zich op 1-1-2026 aan in de clan.")));
		VerifyLogged(LogLevel.Information, "Deputy poll (inactief) about Ghost posted in");
	}

	[TestMethod]
	public async Task HandleDeputyPoll_PostsPollWithoutClan_WhenThePlayerHasNoClan()
	{
		// Arrange.
		(_, IDiscordChannel polls) = ArrangeDeputyPoll();
		SetupConfirmedPlayer("Ghost", new WotbAccountInfo { AccountId = 1, Nickname = "Ghost" }, (false, "ja"));
		_clansRepositoryMock!.GetAccountClanInfoAsync(1).Returns((WotbAccountClanInfo?) null);

		// Act.
		await _commands!.HandleDeputyPoll(_ctxMock!, "nlbe", "inactief", "Ghost");

		// Assert.
		await _messageServiceMock!.Received(1).CreateEmbed(polls, Arg.Is<EmbedOptions>(o => o.Description.StartsWith("**Ghost** heeft zijn laatste battle")));
	}

	[TestMethod]
	public async Task HandleDeputyPoll_PostsPollWithUnknownDates_WhenWargamingHasNoDates()
	{
		// Arrange.
		(_, IDiscordChannel polls) = ArrangeDeputyPoll();
		SetupConfirmedPlayer("Ghost", new WotbAccountInfo { AccountId = 1, Nickname = "Ghost" }, (false, "ja"));
		_clansRepositoryMock!.GetAccountClanInfoAsync(1).Returns(new WotbAccountClanInfo { AccountId = 1, Clan = new WotbClanInfo { Tag = "NLBE" } });

		// Act.
		await _commands!.HandleDeputyPoll(_ctxMock!, "nlbe", "inactief", "Ghost");

		// Assert.
		await _messageServiceMock!.Received(1).CreateEmbed(polls, Arg.Is<EmbedOptions>(o =>
			o.Description.Contains("gespeeld op een onbekende datum en") &&
			o.Description.Contains("sloot zich op een onbekende datum aan") &&
			!o.Description.Contains("<dd-mm")));
	}

	[TestMethod]
	public async Task HandleDeputyPoll_AsksJaNeeOrStop_WhenAskingIfThePlayerIsRight()
	{
		// Arrange.
		ArrangeDeputyPoll();
		SetupConfirmedPlayer("Ghost", new WotbAccountInfo { AccountId = 1, Nickname = "Ghost" }, (false, "stop"));

		// Act.
		await _commands!.HandleDeputyPoll(_ctxMock!, "nlbe", "overstap", "Ghost");

		// Assert.
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", "**Is dit de gebruiker dat je zocht? ( ja / nee / stop )**", MessageSeverity.Information);
	}

	[TestMethod]
	public async Task HandleDeputyPoll_PostsPollForTheClanOfTheNewCandidate_WhenTheSubjectIsNew()
	{
		// Arrange.
		(_, IDiscordChannel polls) = ArrangeDeputyPoll();
		SetupConfirmedPlayer("Ghost", new WotbAccountInfo { AccountId = 1, Nickname = "Ghost" }, (false, "ja"));

		// Act.
		await _commands!.HandleDeputyPoll(_ctxMock!, "nlbe", "nieuw", "Ghost", "Some", "Clan");

		// Assert.
		await _messageServiceMock!.Received(1).CreateEmbed(polls, Arg.Is<EmbedOptions>(o =>
			o.Description.Contains("nieuwe kandidaat voor **Some Clan** gemeld, **Ghost**.") &&
			o.Description.Contains("[www.blitzstars.com/player/eu/Ghost](https://www.blitzstars.com/player/eu/Ghost)")));
	}

	[TestMethod]
	public async Task HandleDeputyPoll_AsksForTheClan_WhenTheSubjectIsNewAndNoClanIsGiven()
	{
		// Arrange.
		(_, IDiscordChannel polls) = ArrangeDeputyPoll();
		SetupConfirmedPlayer("Ghost", new WotbAccountInfo { AccountId = 1, Nickname = "Ghost" }, (false, "ja"));

		// Act.
		await _commands!.HandleDeputyPoll(_ctxMock!, "nlbe", "nieuw", "Ghost");

		// Assert.
		await _messageServiceMock!.DidNotReceive().CreateEmbed(polls, Arg.Any<EmbedOptions>());
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", "**Je moet de clan meegeven waarin de speler wilt joinen!**", MessageSeverity.Warning);
		VerifyLogged(LogLevel.Information, "Deputy poll not posted: no clan given for the new candidate Ghost.");
	}

	[TestMethod]
	[DataRow("nlbe", true, true, true, "<@&1>")]
	[DataRow("nlbe", true, false, true, "@Deputy-NLBE")]
	[DataRow("nlbe2", true, true, true, "<@&2>")]
	[DataRow("nlbe2", true, false, false, "@Deputy-NLBE2")]
	[DataRow("ALL", true, true, true, "<@&3>")]
	[DataRow("all", false, true, true, "<@&1> <@&2>")]
	[DataRow("all", false, true, false, "@Deputy")]
	[DataRow("all", false, false, true, "@Deputy")]
	public async Task HandleDeputyPoll_TagsTheRolesOfTheTag_WhenThePollIsPosted(string tag, bool deputyRole, bool nlbeRole, bool nlbe2Role, string expectedContent)
	{
		// Arrange.
		(_, IDiscordChannel polls) = ArrangeDeputyPoll();
		_options!.Value.RoleIds.DeputyNlbe = 701;
		_options.Value.RoleIds.DeputyNlbe2 = 702;
		SetupRole(701, nlbeRole ? "<@&1>" : null);
		SetupRole(702, nlbe2Role ? "<@&2>" : null);
		SetupRole(DeputyRoleId, deputyRole ? "<@&3>" : null);
		SetupConfirmedPlayer("Ghost", new WotbAccountInfo { AccountId = 1, Nickname = "Ghost" }, (false, "ja"));

		// Act.
		await _commands!.HandleDeputyPoll(_ctxMock!, tag, "overstap", "Ghost");

		// Assert.
		await _messageServiceMock!.Received(1).CreateEmbed(polls, Arg.Is<EmbedOptions>(o => o.Content == expectedContent && o.Description.StartsWith("**Ghost** zou graag willen overstappen")));
	}

	[TestMethod]
	public async Task HandleDeputyPoll_SaysTheTagIsWrong_WhenTheTagIsUnknown()
	{
		// Arrange.
		(_, IDiscordChannel polls) = ArrangeDeputyPoll();

		// Act.
		await _commands!.HandleDeputyPoll(_ctxMock!, "nobody", "nieuw", "Ghost");

		// Assert.
		await _messageServiceMock!.DidNotReceive().CreateEmbed(polls, Arg.Any<EmbedOptions>());
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", "**Je hebt een verkeerde `Tag` meegegeven.**", MessageSeverity.Warning);
		VerifyLogged(LogLevel.Information, "Deputy poll not posted: unknown tag nobody.");
	}

	[TestMethod]
	public async Task HandleDeputyPoll_SaysTheSubjectIsWrong_WhenTheSubjectIsUnknown()
	{
		// Arrange.
		(_, IDiscordChannel polls) = ArrangeDeputyPoll();

		// Act.
		await _commands!.HandleDeputyPoll(_ctxMock!, "nlbe", "other", "Ghost");

		// Assert.
		await _messageServiceMock!.DidNotReceive().CreateEmbed(polls, Arg.Any<EmbedOptions>());
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", "**Je hebt een verkeerde `Wat` meegegeven.**", MessageSeverity.Warning);
		VerifyLogged(LogLevel.Information, "Deputy poll not posted: unknown subject other.");
	}

	[TestMethod]
	public async Task HandleDeputyPoll_SaysWhereToUseTheCommand_WhenUsedOutsideTheDeputiesChannel()
	{
		// Arrange.
		(IDiscordChannel deputies, IDiscordChannel polls) = ArrangeDeputyPoll();
		deputies.Mention.Returns("#deputies");
		_channelMock!.Id.Returns(999UL);

		// Act.
		await _commands!.HandleDeputyPoll(_ctxMock!, "nlbe", "nieuw", "Ghost");

		// Assert.
		await _messageServiceMock!.DidNotReceive().CreateEmbed(polls, Arg.Any<EmbedOptions>());
		await _messageServiceMock!.Received(1).SendMessage(_channelMock, _memberMock!, "TestGuild", "**Je mag deze commando enkel vanuit #deputies uitvoeren!**", MessageSeverity.Warning);
	}

	[TestMethod]
	public async Task HandleDeputyPoll_PostsNothing_WhenTheCallerStops()
	{
		// Arrange.
		(_, IDiscordChannel polls) = ArrangeDeputyPoll();
		SetupConfirmedPlayer("Ghost", new WotbAccountInfo { AccountId = 1, Nickname = "Ghost" }, (false, "stop"));

		// Act.
		await _commands!.HandleDeputyPoll(_ctxMock!, "nlbe", "nieuw", "Ghost", "Clan");

		// Assert.
		await _messageServiceMock!.DidNotReceive().CreateEmbed(polls, Arg.Any<EmbedOptions>());
		VerifyLogged(LogLevel.Information, "Deputy poll stopped by");
	}

	[TestMethod]
	[DataRow(true, null)]
	[DataRow(false, null)]
	public async Task HandleDeputyPoll_SaysNoResponse_WhenTheConfirmationIsNotGiven(bool timedOut, string? content)
	{
		// Arrange.
		(_, IDiscordChannel polls) = ArrangeDeputyPoll();
		SetupConfirmedPlayer("Ghost", new WotbAccountInfo { AccountId = 1, Nickname = "Ghost" }, (timedOut, content));

		// Act.
		await _commands!.HandleDeputyPoll(_ctxMock!, "nlbe", "nieuw", "Ghost", "Clan");

		// Assert.
		await _messageServiceMock!.DidNotReceive().CreateEmbed(polls, Arg.Any<EmbedOptions>());
		await _messageServiceMock!.Received(1).SayNoResponse(_channelMock!);
		VerifyLogged(LogLevel.Information, "Deputy poll stopped: no confirmation of player Ghost given in time.");
	}

	[TestMethod]
	public async Task HandleDeputyPoll_PostsNothing_WhenNoPlayerIsFound()
	{
		// Arrange.
		(_, IDiscordChannel polls) = ArrangeDeputyPoll();
		_userServiceMock!.SearchPlayer(_channelMock!, _memberMock!, Arg.Any<IDiscordUser>(), "TestGuild", "Nobody").Returns((WotbAccountInfo?) null);

		// Act.
		await _commands!.HandleDeputyPoll(_ctxMock!, "nlbe", "nieuw", "Nobody", "Clan");

		// Assert.
		await _messageServiceMock!.DidNotReceive().CreateEmbed(polls, Arg.Any<EmbedOptions>());
		VerifyLogged(LogLevel.Information, "Deputy poll stopped: no WoTB player found for Nobody.");
	}

	[TestMethod]
	public async Task HandleDeputyPoll_SearchesTheNewName_WhenTheCallerAnswersSomethingElse()
	{
		// Arrange.
		(_, IDiscordChannel polls) = ArrangeDeputyPoll();
		_userServiceMock!.SearchPlayer(_channelMock!, _memberMock!, Arg.Any<IDiscordUser>(), "TestGuild", "Gost").Returns(new WotbAccountInfo { AccountId = 2, Nickname = "Gost" });
		_userServiceMock.SearchPlayer(_channelMock!, _memberMock!, Arg.Any<IDiscordUser>(), "TestGuild", "Ghost").Returns(new WotbAccountInfo { AccountId = 1, Nickname = "Ghost" });
		SetupReplies((false, "nee"), (false, "Ghost"), (false, "ja"));

		// Act.
		await _commands!.HandleDeputyPoll(_ctxMock!, "nlbe", "overstap", "Gost");

		// Assert.
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", "**Geef opnieuw een naam:**", MessageSeverity.Information);
		await _messageServiceMock!.Received(1).CreateEmbed(polls, Arg.Is<EmbedOptions>(o => o.Description.StartsWith("**Ghost** zou graag")));
	}

	[TestMethod]
	public async Task HandleDeputyPoll_KeepsTheName_WhenTheNewNameIsEmpty()
	{
		// Arrange.
		(_, IDiscordChannel polls) = ArrangeDeputyPoll();
		_userServiceMock!.SearchPlayer(_channelMock!, _memberMock!, Arg.Any<IDiscordUser>(), "TestGuild", "Ghost").Returns(new WotbAccountInfo { AccountId = 1, Nickname = "Ghost" });
		SetupReplies((false, "nee"), (false, null), (false, "ja"));

		// Act.
		await _commands!.HandleDeputyPoll(_ctxMock!, "nlbe", "overstap", "Ghost");

		// Assert.
		await _userServiceMock.Received(2).SearchPlayer(_channelMock!, _memberMock!, Arg.Any<IDiscordUser>(), "TestGuild", "Ghost");
		await _messageServiceMock!.Received(1).CreateEmbed(polls, Arg.Any<EmbedOptions>());
	}

	[TestMethod]
	public async Task HandleDeputyPoll_SaysNoResponse_WhenNoNewNameIsGivenInTime()
	{
		// Arrange.
		(_, IDiscordChannel polls) = ArrangeDeputyPoll();
		SetupConfirmedPlayer("Ghost", new WotbAccountInfo { AccountId = 1, Nickname = "Ghost" }, (false, "nee"), (true, null));

		// Act.
		await _commands!.HandleDeputyPoll(_ctxMock!, "nlbe", "overstap", "Ghost");

		// Assert.
		await _messageServiceMock!.DidNotReceive().CreateEmbed(polls, Arg.Any<EmbedOptions>());
		await _messageServiceMock!.Received(1).SayNoResponse(_channelMock!);
		VerifyLogged(LogLevel.Information, "Deputy poll stopped: no new player name given in time.");
	}

	#endregion

	#region Reaction removal and the tournament log

	private (IDiscordMessage SignUp, IDiscordMessage LogEntry) ArrangeTournamentReactionRemoval(string logContent, ulong authorId = 555, bool signUpMessageExists = true)
	{
		SetCommand("RemoveReaction", DeputyRoleId);
		IDiscordChannel tournamentLogChannel = SetupChannel(502, (o, id) => o.TournamentLog = id);
		_options!.Value.ChannelIds.TournamentSignUp = 900;
		_options.Value.BotUserId = 555;

		IDiscordUser reactingUser = Substitute.For<IDiscordUser>();
		reactingUser.Id.Returns(77UL);
		IDiscordMember reactingMember = CreateServerMember("user", "1", "Player");
		_guildMock!.GetMemberAsync(77UL).Returns(reactingMember);
		IDiscordUser author = Substitute.For<IDiscordUser>();
		author.Id.Returns(authorId);

		IDiscordMessage signUp = Substitute.For<IDiscordMessage>();
		signUp.GetReactionsAsync(Arg.Any<IDiscordEmoji>()).Returns([reactingUser]);
		signUp.Author.Returns(author);
		signUp.Timestamp.Returns(new DateTimeOffset(new DateTime(2026, 5, 6, 10, 0, 0, DateTimeKind.Local)).ToUniversalTime());
		IDiscordChannel signUpChannel = Substitute.For<IDiscordChannel>();
		signUpChannel.Name.Returns("toernooi-aanmelden");
		signUpChannel.Id.Returns(900UL);
		signUpChannel.GetMessagesAsync(Arg.Any<int>()).Returns(new IDiscordMessage[] { signUpMessageExists ? signUp : null! });
		_guildMock.Channels.Returns(new Dictionary<ulong, IDiscordChannel> { { 900, signUpChannel } });

		IDiscordMessage logEntry = Substitute.For<IDiscordMessage>();
		logEntry.Content.Returns(logContent);
		tournamentLogChannel.GetMessagesAsync(Arg.Any<int>()).Returns(new IDiscordMessage[] { logEntry });
		_discordMessageUtilsMock!.SortMessages(Arg.Any<IReadOnlyList<IDiscordMessage>>()).Returns(new Dictionary<DateTime, List<IDiscordMessage>>
		{
			{ new DateTime(2026, 5, 6, 10, 0, 0), [logEntry] }
		});
		_discordMessageUtilsMock.GetEmojiAsString(Arg.Any<string>()).Returns("two");
		return (signUp, logEntry);
	}

	[TestMethod]
	public async Task HandleRemoveResponse_RemovesTheLogEntriesOfTheReaction_WhenTheSignUpMessageIsFromTheBot()
	{
		// Arrange.
		(_, IDiscordMessage logEntry) = ArrangeTournamentReactionRemoval("6-05-2026 10:00:00|teams|Player|:two:");

		// Act.
		await _commands!.HandleRemoveResponse(_ctxMock!, "toernooi-aanmelden", "1", ":two:");

		// Assert.
		await logEntry.Received(1).DeleteAsync();
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", "**In de log werden er ook aanpassingen gedaan om het teams commando up-to-date te houden.**", MessageSeverity.Information);
		VerifyLogged(LogLevel.Information, "Removed 1 matching tournament log entries.");
	}

	[TestMethod]
	[DataRow("6-05-2026 10:00:00|teams|Someone else|:two:", DisplayName = "Other player")]
	[DataRow("6-05-2026 10:00:00|other|Player|:two:", DisplayName = "Other log type")]
	public async Task HandleRemoveResponse_KeepsTheLog_WhenNoEntryBelongsToTheReaction(string logContent)
	{
		// Arrange.
		(_, IDiscordMessage logEntry) = ArrangeTournamentReactionRemoval(logContent);

		// Act.
		await _commands!.HandleRemoveResponse(_ctxMock!, "toernooi-aanmelden", "1", ":two:");

		// Assert.
		await logEntry.DidNotReceive().DeleteAsync();
		await _messageServiceMock!.DidNotReceive().SendMessage(_channelMock!, _memberMock!, "TestGuild", Arg.Is<string>(s => s.Contains("In de log")), Arg.Any<MessageSeverity>());
		VerifyLogged(LogLevel.Information, "Removed 0 matching tournament log entries.");
	}

	[TestMethod]
	public async Task HandleRemoveResponse_KeepsTheLog_WhenTheSignUpMessageIsNotFromTheBot()
	{
		// Arrange.
		(_, IDiscordMessage logEntry) = ArrangeTournamentReactionRemoval("6-05-2026 10:00:00|teams|Player|:two:", authorId: 1);

		// Act.
		await _commands!.HandleRemoveResponse(_ctxMock!, "toernooi-aanmelden", "1", ":two:");

		// Assert.
		await logEntry.DidNotReceive().DeleteAsync();
		await _messageServiceMock!.DidNotReceive().SendMessage(_channelMock!, _memberMock!, "TestGuild", Arg.Is<string>(s => s.Contains("In de log")), Arg.Any<MessageSeverity>());
	}

	[TestMethod]
	public async Task HandleRemoveResponse_KeepsTheLog_WhenTheLogHasNoEntriesOfThatDay()
	{
		// Arrange.
		(_, IDiscordMessage logEntry) = ArrangeTournamentReactionRemoval("6-05-2026 10:00:00|teams|Player|:two:");
		_discordMessageUtilsMock!.SortMessages(Arg.Any<IReadOnlyList<IDiscordMessage>>()).Returns(new Dictionary<DateTime, List<IDiscordMessage>>
		{
			{ new DateTime(2026, 5, 5, 10, 0, 0), [logEntry] }
		});

		// Act.
		await _commands!.HandleRemoveResponse(_ctxMock!, "toernooi-aanmelden", "1", ":two:");

		// Assert.
		await logEntry.DidNotReceive().DeleteAsync();
		_loggerMock!.DidNotReceive().Log(LogLevel.Information, Arg.Any<EventId>(), Arg.Is<object>(o => o!.ToString()!.Contains("matching tournament log entries")), null, Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task HandleRemoveResponse_SaysTheMessageIsNotFound_WhenTheSignUpMessageIsMissing()
	{
		// Arrange.
		ArrangeTournamentReactionRemoval("6-05-2026 10:00:00|teams|Player|:two:", signUpMessageExists: false);

		// Act.
		await _commands!.HandleRemoveResponse(_ctxMock!, "toernooi-aanmelden", "1", ":two:");

		// Assert.
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", "**Het bericht kon niet gevonden worden!**", MessageSeverity.Warning);
	}

	[TestMethod]
	public async Task HandleRemoveResponse_ReportsFailure_WhenTheReactionCannotBeRemoved()
	{
		// Arrange.
		(IDiscordMessage signUp, _) = ArrangeTournamentReactionRemoval("6-05-2026 10:00:00|teams|Player|:two:");
		InvalidOperationException ex = new("Discord is down");
		signUp.GetReactionsAsync(Arg.Any<IDiscordEmoji>()).Returns<IReadOnlyList<IDiscordUser>>(_ => throw ex);

		// Act.
		await _commands!.HandleRemoveResponse(_ctxMock!, "toernooi-aanmelden", "1", ":two:");

		// Assert.
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", "**Kon reactie(:two:) van bericht(1) in kanaal(toernooi-aanmelden) niet verwijderen!**", MessageSeverity.Error);
		_loggerMock!.Received(1).Log(LogLevel.Warning, Arg.Any<EventId>(), Arg.Is<object>(o => o!.ToString()! == "Could not remove reaction :two: from message 1 in toernooi-aanmelden."), ex, Arg.Any<Func<object, Exception?, string>>());
	}

	#endregion

	#region Less common paths

	[TestMethod]
	public async Task HandleTournament_PostsTheGivenType_WhenATypeIsGiven()
	{
		// Arrange.
		SetCommand("Tournament", TournamentDirectorsRoleId);
		IDiscordChannel signUpChannel = SetupChannel(501, (o, id) => o.TournamentSignUp = id);
		_tournamentServiceMock!.CheckIfAllWithinRange(Arg.Any<string[]>(), 1, 10).Returns(true);

		// Act.
		await _commands!.HandleTournament(_ctxMock!, "Clan war", "Morgen 20u", "10");

		// Assert.
		await _messageServiceMock!.Received(1).CreateEmbed(signUpChannel, Arg.Is<EmbedOptions>(o => o.Content == "@everyone" && o.Fields[0].Value == "Clan war"));
	}

	[TestMethod]
	public async Task HandleTournaments_ShowsTheEndOfTheRegistrations_WhenItIsKnown()
	{
		// Arrange.
		SetCommand("Tournaments", TournamentDirectorsRoleId);
		DateTime end = new(2026, 1, 9, 12, 0, 0, DateTimeKind.Utc);
		_tournamentServiceMock!.InitialiseTournaments(false).Returns(Task.FromResult<List<WotbTournamentInfo>>([new WotbTournamentInfo { Title = "Cup", RegistrationEndAt = end }]));

		// Act.
		await _commands!.HandleTournaments(_ctxMock!);

		// Assert.
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", Arg.Is<string>(s => s.Contains("1: Cup -> Registraties: ? - " + end.ToLocalTime().ConvertToDate())), MessageSeverity.Information);
	}

	[TestMethod]
	public async Task HandleTagTeams_UsesTheStandardText_WhenNoTextIsGiven()
	{
		// Arrange.
		SetCommand("TagTeams", TournamentDirectorsRoleId);
		List<Tier> tiers = [new Tier()];
		_tournamentServiceMock!.ReadTeams(_channelMock!, _memberMock!, "TestGuild", Arg.Any<string[]>()).Returns(tiers);
		_tournamentServiceMock.GetIndividualParticipants(tiers, _guildMock!).Returns([]);
		_tournamentServiceMock.GetMentions(Arg.Any<List<Tuple<ulong, string>>>(), _guildMock!.Id).Returns(["@a"]);

		// Act.
		await _commands!.HandleTagTeams(_ctxMock!);

		// Assert.
		await _channelMock!.Received(1).SendMessageAsync("**@a**", EmbedArg.Is(MessageSeverity.Information, "Oproep voor de deelnemers van het toernooi."));
	}

	[TestMethod]
	public async Task HandleTeams_KeepsTheStoredName_WhenTheTierWasEditedWithRedundance()
	{
		// Arrange.
		SetCommand("Teams", NlbeRoleId);
		Tier tier = new()
		{
			TierNummer = "8",
			Organisator = "Organizer"
		};
		tier.AddDeelnemer("Stored name", 1);
		tier.MarkEditedWithRedundance();
		List<Tier> tiers = [tier];
		_tournamentServiceMock!.ReadTeams(_channelMock!, _memberMock!, "TestGuild", Arg.Any<string[]>()).Returns(tiers);
		_tournamentServiceMock.GetIndividualParticipants(tiers, _guildMock!).Returns([new(1, "Stored name")]);

		// Act.
		await _commands!.HandleTeams(_ctxMock!);

		// Assert.
		await _guildMock!.DidNotReceiveWithAnyArgs().GetMemberAsync(default);
		await _messageServiceMock!.Received(1).CreateEmbed(_channelMock!, Arg.Is<EmbedOptions>(o => o.Fields[0].Value.Contains("1. Stored name")));
	}

	[TestMethod]
	[DataRow(601UL, DisplayName = "Deputies channel")]
	[DataRow(602UL, DisplayName = "Bot Notifications channel")]
	[DataRow(603UL, DisplayName = "Deputies Polls channel")]
	public async Task HandleDeputyPoll_DoesNothing_WhenAChannelIsMissing(ulong missingChannelId)
	{
		// Arrange.
		ArrangeDeputyPoll();
		_guildMock!.GetChannel(missingChannelId).Returns((IDiscordChannel?) null);

		// Act.
		await _commands!.HandleDeputyPoll(_ctxMock!, "nlbe", "nieuw", "Ghost", "Clan");

		// Assert.
		Assert.IsEmpty(_messageServiceMock!.ReceivedCalls());
		Assert.IsEmpty(_userServiceMock!.ReceivedCalls());
	}

	[TestMethod]
	public async Task HandleDeputyPoll_Throws_WhenAnEmojiOfThePollDoesNotExist()
	{
		// Arrange.
		(_, IDiscordChannel polls) = ArrangeDeputyPoll();
		SetupConfirmedPlayer("Ghost", new WotbAccountInfo { AccountId = 1, Nickname = "Ghost" }, (false, "ja"));
		_discordMessageUtilsMock!.Configure().GetDiscordEmoji(":thinking:").Returns((IDiscordEmoji?) null);

		Task Act()
		{
			return _commands!.HandleDeputyPoll(_ctxMock!, "nlbe", "overstap", "Ghost");
		}

		// Act.
		InvalidOperationException exception = await Assert.ThrowsExactlyAsync<InvalidOperationException>(Act);

		// Assert.
		Assert.AreEqual("Emoji :thinking: does not exist.", exception.Message);
		await _messageServiceMock!.DidNotReceive().CreateEmbed(polls, Arg.Any<EmbedOptions>());
	}

	[TestMethod]
	public async Task HandleDeputyPoll_OnlyAcceptsAnswersOfTheCallerInTheSameChannel()
	{
		// Arrange.
		ArrangeDeputyPoll();
		SetupCaller(42);
		SetupConfirmedPlayer("Ghost", new WotbAccountInfo { AccountId = 1, Nickname = "Ghost" }, (false, "nee"), (false, "Ghost"), (false, "stop"));

		// Act.
		await _commands!.HandleDeputyPoll(_ctxMock!, "nlbe", "overstap", "Ghost");

		// Assert.
		AssertOnlyAcceptsAnswersOf(callerId: 42, channelId: 601, expectedQuestions: 3);
	}

	[TestMethod]
	public async Task HandlePlayer_OnlyAcceptsAChoiceOfTheCallerInTheSameChannel()
	{
		// Arrange.
		SetCommand("user");
		SetupCaller(42);
		_channelMock!.Id.Returns(601UL);
		SetServerMembers(CreateServerMember("Bob", "0001", "Bob"), CreateServerMember("Bobby", "0002", "Bobby"));
		SetupReply("2");

		// Act.
		await _commands!.HandlePlayer(_ctxMock!, "bob");

		// Assert.
		AssertOnlyAcceptsAnswersOf(callerId: 42, channelId: 601, expectedQuestions: 1);
	}

	[TestMethod]
	public async Task HandleHelp_NamesOneArgument_WhenTheCommandHasOne()
	{
		// Arrange.
		SetCommand("Help");
		IDiscordCommand command = Substitute.For<IDiscordCommand>();
		command.Name.Returns("Clan");
		command.Overloads.Returns([CreateOverload("clan_naam")]);
		command.Aliases.Returns([]);
		ICommandsNextExtension commandsNext = Substitute.For<ICommandsNextExtension>();
		commandsNext.RegisteredCommands.Returns(new Dictionary<string, IDiscordCommand> { { "clan", command } });
		_ctxMock!.CommandsNext.Returns(commandsNext);

		// Act.
		await _commands!.HandleHelp(_ctxMock!, "clan");

		// Assert.
		await _messageServiceMock!.Received(1).CreateEmbed(_channelMock!, Arg.Is<EmbedOptions>(o => o.Fields[1].Name == "Argument" && o.Fields[1].Value == "(clan naam)"));
	}

	[TestMethod]
	public async Task HandlePlayerList_ListsMembersWithoutAccountDate_ByNickname_WhenOptionBIsGiven()
	{
		// Arrange.
		SetCommand("userlist");
		IDiscordMember first = CreateServerMember("Zoe", "0001", "Anna");
		IDiscordMember second = CreateServerMember("Amy", "0002", "Bella");
		SetServerMembers(second, first);
		_accountsRepositoryMock!.SearchByNameAsync(WorldOfTanksBlitzApi.SearchType.Exact, Arg.Any<string>()).Returns([]);

		// Act.
		await _commands!.HandlePlayerList(_ctxMock!, "-ob", "");

		// Assert.
		_userServiceMock!.Received(1).ListInMemberEmbed(3, Arg.Is<List<IDiscordMember>>(l => l.SequenceEqual(new[] { first, second })), "-ob");
	}

	[TestMethod]
	[DataRow("-on", DisplayName = "Account not found")]
	[DataRow("-cn", DisplayName = "Clan information not found")]
	public async Task HandlePlayerList_ListsTheMemberWithoutAMessage_WhenTheDetailsDoNotExist(string option)
	{
		// Arrange.
		SetCommand("userlist");
		IDiscordMember member = CreateServerMember("Gone", "0001", "[NLBE] Gone");
		SetServerMembers(member);
		SetupAccount("Gone", 1);
		_accountsRepositoryMock!.GetByIdAsync(1).Returns((WotbAccountInfo?) null);
		_clansRepositoryMock!.GetAccountClanInfoAsync(1).Returns((WotbAccountClanInfo?) null);

		// Act.
		await _commands!.HandlePlayerList(_ctxMock!, option, "[NLBE]");

		// Assert.
		_userServiceMock!.Received(1).ListInMemberEmbed(3, Arg.Is<List<IDiscordMember>>(l => l.Single() == member), option);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().SendMessage(default!, default!, default!, default!, default);
	}

	[TestMethod]
	public async Task HandleClanMembers_KeepsTheOrder_WhenSortedByLastActive()
	{
		// Arrange.
		SetCommand("Clanmembers");
		WotbClanInfo clanInfo = new()
		{
			ClanId = 42,
			Members = [new WotbClanMember() { AccountName = "b" }, new WotbClanMember() { AccountName = "a" }]
		};
		_clanServiceMock!.SearchForClan(_channelMock!, _memberMock!, "TestGuild", "NLBE", true, Arg.Any<IDiscordUser>()).Returns(new WotbClanListItem { ClanId = 42, Tag = "NLBE", MembersCount = 2 });
		_clansRepositoryMock!.GetByIdAsync(42, true).Returns(clanInfo);
		_userServiceMock!.ListInPlayerEmbed(3, Arg.Any<List<WotbClanMember>>(), Arg.Any<string>(), _guildMock!).Returns([]);

		// Act.
		await _commands!.HandleClanMembers(_ctxMock!, "-d", "NLBE");

		// Assert.
		await _userServiceMock.Received(1).ListInPlayerEmbed(3, Arg.Is<List<WotbClanMember>>(l => l[0].AccountName == "b"), "-d", _guildMock!);
		await _messageServiceMock!.Received(1).CreateEmbed(_channelMock!, Arg.Is<EmbedOptions>(o => o.Title == "Clanmembers van [NLBE] (Gevonden: 2) (Gesorteerd: laatst actief)"));
	}

	[TestMethod]
	public async Task HandlePlayerInfo_SaysIdNotFoundAndLogsTheError_WhenThePlayerCannotBeLoaded()
	{
		// Arrange.
		SetCommand("PlayerInfo");
		InvalidOperationException ex = new("API down");
		_accountsRepositoryMock!.GetByIdAsync(123).ThrowsAsync(ex);

		// Act.
		await _commands!.HandlePlayerInfo(_ctxMock!, "-i", "123");

		// Assert.
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", "**GebruikersID (`123`) kon niet gevonden worden!**", MessageSeverity.Error);
		_loggerMock!.Received(1).Log(LogLevel.Error, Arg.Any<EventId>(), Arg.Is<object>(o => o!.ToString() == "User with ID 123 could not be found or loaded."), ex, Arg.Any<Func<object, Exception?, string>>());
		await AssertOnlyFailureConfirmed();
	}

	[TestMethod]
	public async Task HandleUpdateHof_WarnsAndFails_WhenThereIsNothingToDoButAMessageCouldNotBeRead()
	{
		// Arrange.
		SetCommand("UpdateHOF", DiscordAdminRoleId);
		_hallOfFameServiceMock!.UpdateTanksAndTitles(_guildMock!, true).Returns(new HofUpdateResult { Failed = 1 });

		// Act.
		await _commands!.HandleUpdateHof(_ctxMock!);

		// Assert.
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", Arg.Is<string>(s => s!.Contains("niets aan te passen")), MessageSeverity.Warning);
		await AssertOnlyFailureConfirmed();
	}

	[TestMethod]
	public async Task HandleUpdateHof_ChangesNothing_WhenTheReplyHasNoText()
	{
		// Arrange.
		SetCommand("UpdateHOF", DiscordAdminRoleId);
		_hallOfFameServiceMock!.UpdateTanksAndTitles(_guildMock!, true).Returns(new HofUpdateResult { Messages = 1 });
		ArrangeConfirmation(null);

		// Act.
		await _commands!.HandleUpdateHof(_ctxMock!);

		// Assert.
		await _hallOfFameServiceMock.DidNotReceive().UpdateTanksAndTitles(_guildMock!, false);
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", "**Geannuleerd: er is niets aangepast.**", MessageSeverity.Information);
	}

	[TestMethod]
	public async Task HandleRestoreHof_WarnsAndFails_WhenAMessageCouldNotBeChanged()
	{
		// Arrange.
		SetCommand("RestoreHOF", DiscordAdminRoleId);
		HofBackup backup = new(DateTimeOffset.UtcNow, "nlbe updatehof", []);
		_hallOfFameServiceMock!.PreviewBackup(_guildMock!, 0).Returns(new HofBackupResult { Backup = backup, Messages = 2 });
		_hallOfFameServiceMock.RestoreBackup(_guildMock!, backup).Returns(new HofBackupResult { Backup = backup, Messages = 1, Failed = 1 });
		ArrangeConfirmation("ja");

		// Act.
		await _commands!.HandleRestoreHof(_ctxMock!);

		// Assert.
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", Arg.Is<string>(s => s!.Contains("teruggezet!")), MessageSeverity.Warning);
		await AssertOnlyFailureConfirmed();
	}

	[TestMethod]
	public async Task HandleHofPlayer_AlignsThePlacesAndSeparatesTheTanks_WhenATierHasSeveralTanks()
	{
		// Arrange.
		SetCommand("hofplayer", NlbeRoleId);
		TankHof third = Hof("Player", "Tiger", 1500, 7);
		third.Place = 3;
		_hallOfFameServiceMock!.GetTankHofsPerPlayer(_guildMock!).Returns(
		[
			new("Player", [Hof("Player", "Tiger", 2000, 7), third, Hof("Player", "Long tank name that does not fit", 1000, 7), Hof("Player", "IS-7", 3000, 10)])
		]);
		string expectedTier7 =
			"```Tiger           nr.1       2000 dmg\n" +
			"Tiger           nr.3       1500 dmg\n" +
			"\n" +
			"Long tank name  nr.1       1000 dmg```";
		string expectedTier10 = "```\nIS-7            nr.1       3000 dmg```";

		// Act.
		await _commands!.HandleHofPlayer(_ctxMock!, "Player");

		// Assert.
		await _messageServiceMock!.Received(1).CreateEmbed(_channelMock!, Arg.Is<EmbedOptions>(e => e!.Fields.Select(field => field.Value).SequenceEqual(new[] { expectedTier7, expectedTier10 })));
	}

	private void SetupCaller(ulong id)
	{
		IDiscordUser caller = Substitute.For<IDiscordUser>();
		caller.Id.Returns(id);
		_ctxMock!.User.Returns(caller);
	}

	/// <summary>
	/// Checks the filter of every question the command asked: only a message of the caller in the channel of the command is an answer.
	/// </summary>
	private void AssertOnlyAcceptsAnswersOf(ulong callerId, ulong channelId, int expectedQuestions)
	{
		List<Func<IDiscordMessage, bool>> filters = [.. _ctxMock!.Client.GetInteractivity().ReceivedCalls().Select(call => call.GetArguments()[0]).OfType<Func<IDiscordMessage, bool>>()];
		Assert.HasCount(expectedQuestions, filters);

		foreach (Func<IDiscordMessage, bool> filter in filters)
		{
			Assert.IsTrue(filter(CreateAnswer(callerId, channelId)), "The answer of the caller should be accepted.");
			Assert.IsFalse(filter(CreateAnswer(callerId + 1, channelId)), "The answer of someone else should be ignored.");
			Assert.IsFalse(filter(CreateAnswer(callerId, channelId + 1)), "An answer in another channel should be ignored.");
		}
	}

	private static IDiscordMessage CreateAnswer(ulong authorId, ulong channelId)
	{
		IDiscordUser author = Substitute.For<IDiscordUser>();
		author.Id.Returns(authorId);
		IDiscordChannel channel = Substitute.For<IDiscordChannel>();
		channel.Id.Returns(channelId);
		IDiscordMessage message = Substitute.For<IDiscordMessage>();
		message.Author.Returns(author);
		message.Channel.Returns(channel);
		return message;
	}

	#endregion
}
