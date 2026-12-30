namespace NLBE_Bot.Tests.Commands;

using Microsoft.Extensions.Logging;
using NLBE_Bot.Commands;
using NLBE_Bot.Helpers;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Models;
using NSubstitute;
using WorldOfTanksBlitzApi.Models;

[TestClass]
public class TournamentCommandsTests : CommandTestsBase
{
	private TournamentCommands? _commands;

	[TestInitialize]
	public void Setup()
	{
		ILogger<TournamentCommands> logger = Substitute.For<ILogger<TournamentCommands>>();
		_loggerMock = logger;
		_commands = new TournamentCommands(logger, _options!, _discordMessageUtilsMock!, CreateServices());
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
	public void Constructor_ThrowsArgumentNullException_WhenAnyDependencyIsNull()
	{
		// Arrange.
		ILogger<TournamentCommands> logger = Substitute.For<ILogger<TournamentCommands>>();

		// Act & Assert.
		Assert.ThrowsExactly<ArgumentNullException>(() => new TournamentCommands(null!, _options!, _discordMessageUtilsMock!, CreateServices()));
		Assert.ThrowsExactly<ArgumentNullException>(() => new TournamentCommands(logger, null!, _discordMessageUtilsMock!, CreateServices()));
		Assert.ThrowsExactly<ArgumentNullException>(() => new TournamentCommands(logger, _options!, null!, CreateServices()));
		Assert.ThrowsExactly<ArgumentNullException>(() => new TournamentCommands(logger, _options!, _discordMessageUtilsMock!, null!));
	}
}
