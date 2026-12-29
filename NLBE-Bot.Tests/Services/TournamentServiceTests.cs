namespace NLBE_Bot.Tests.Services;

using DSharpPlus.Entities;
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
public class TournamentServiceTests
{
	private const ulong BotUserId = 900;
	private const ulong ServerId = 1000;
	private const ulong SignUpChannelId = 10;
	private const ulong TournamentLogChannelId = 20;

	private ITournamentsRepository? _tournamentsRepositoryMock;
	private IMessageService? _messageServiceMock;
	private ILogger<TournamentService>? _loggerMock;
	private IUserService? _userServiceMock;
	private IDiscordMessageUtils? _discordMessageUtilsMock;
	private IDiscordClient? _discordClientMock;
	private IDiscordGuild? _guildMock;
	private IDiscordChannel? _signUpChannelMock;
	private IDiscordChannel? _tournamentLogChannelMock;
	private IDiscordMember? _memberMock;
	private TournamentService? _service;

	[TestInitialize]
	public void Setup()
	{
		_tournamentsRepositoryMock = Substitute.For<ITournamentsRepository>();
		_messageServiceMock = Substitute.For<IMessageService>();
		_loggerMock = Substitute.For<ILogger<TournamentService>>();
		_userServiceMock = Substitute.For<IUserService>();
		_discordMessageUtilsMock = Substitute.For<IDiscordMessageUtils>();
		_discordMessageUtilsMock.GetEmojiAsString(Arg.Any<string>()).Returns(call => call.Arg<string>());
		_discordClientMock = Substitute.For<IDiscordClient>();
		_guildMock = Substitute.For<IDiscordGuild>();
		_signUpChannelMock = Substitute.For<IDiscordChannel>();
		_tournamentLogChannelMock = Substitute.For<IDiscordChannel>();
		_memberMock = Substitute.For<IDiscordMember>();
		BotOptions options = new()
		{
			BotUserId = BotUserId,
			ServerId = ServerId,
			ChannelIds = new()
			{
				TournamentSignUp = SignUpChannelId,
				TournamentLog = TournamentLogChannelId
			}
		};
		_service = new TournamentService(_loggerMock,
										 Options.Create(options),
										 _userServiceMock,
										 _messageServiceMock,
										 _discordMessageUtilsMock,
										 _discordClientMock,
										 _tournamentsRepositoryMock);
	}

	[TestMethod]
	public async Task InitialiseTournaments_LoadsRecentAndUpcomingTournaments_WhenAllIsFalse()
	{
		// Arrange.
		DateTime now = DateTime.UtcNow;
		SetupTournaments(
			Tournament(1, now.AddDays(-60), now.AddDays(-45)),
			Tournament(2, now.AddDays(-10), now.AddDays(-5)),
			Tournament(3, now.AddDays(1), now.AddDays(2)),
			Tournament(4, now.AddDays(-1), null),
			Tournament(5, now.AddDays(-60), null),
			Tournament(6, null));

		// Act.
		List<WotbTournamentInfo> result = await _service!.InitialiseTournaments(false);

		// Assert.
		CollectionAssert.AreEqual(new List<long> { 4, 3, 2 }, result.Select(t => t.TournamentId).ToList());
		await _tournamentsRepositoryMock!.DidNotReceive().GetByIdAsync(1);
		await _tournamentsRepositoryMock!.DidNotReceive().GetByIdAsync(5);
		await _tournamentsRepositoryMock!.DidNotReceive().GetByIdAsync(6);
	}

	[TestMethod]
	public async Task InitialiseTournaments_LoadsAllTournamentsWithStartDateInReverseOrder_WhenAllIsTrue()
	{
		// Arrange.
		SetupTournaments(Tournament(1, DateTime.UtcNow.AddDays(-1)), Tournament(2, DateTime.UtcNow.AddDays(1)), Tournament(3, null));

		// Act.
		List<WotbTournamentInfo> result = await _service!.InitialiseTournaments(true);

		// Assert.
		CollectionAssert.AreEqual(new List<long> { 2, 1 }, result.Select(t => t.TournamentId).ToList());
	}

	[TestMethod]
	public async Task InitialiseTournaments_SkipsAndLogsWarning_WhenDetailsAreMissing()
	{
		// Arrange.
		SetupTournaments(Tournament(1, DateTime.UtcNow.AddDays(1)));
		_tournamentsRepositoryMock!.GetByIdAsync(1).Returns((WotbTournamentInfo?) null);

		// Act.
		List<WotbTournamentInfo> result = await _service!.InitialiseTournaments(true);

		// Assert.
		Assert.IsEmpty(result);
		_loggerMock!.Received(1).Log(
			LogLevel.Warning,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains("Wargaming returned no details for tournament 1.")),
			null,
			Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task InitialiseTournaments_LogsWarning_WhenThereAreNoTournaments()
	{
		// Arrange.
		SetupTournaments();

		// Act.
		List<WotbTournamentInfo> result = await _service!.InitialiseTournaments(true);

		// Assert.
		Assert.IsEmpty(result);
		_loggerMock!.Received(1).Log(
			LogLevel.Warning,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains("The Wargaming tournaments response contained no data.")),
			null,
			Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task ShowTournamentInfo_ShowsTiersTypeStateAndMediaLink_FromStages()
	{
		// Arrange.
		WotbTournamentInfo tournament = new()
		{
			TournamentId = 1,
			Title = "Blitz Cup",
			Status = "registration_started",
			Description = "Beschrijving",
			MediaLinks = [new WotbTournamentMediaLink { Url = "https://twitch.tv/wot_blitz" }],
			Stages =
			[
				new WotbTournamentStage { MinTier = 8, MaxTier = 8, BattleLimit = 3, Type = "SE", State = "in_progress" },
				new WotbTournamentStage { MinTier = 6, MaxTier = 10, BattleLimit = 5, Type = "RR" },
			],
		};

		// Act.
		await _service!.ShowTournamentInfo(Substitute.For<IDiscordChannel>(), tournament, "1ste toernooi");

		// Assert.
		await _messageServiceMock!.Received(1).CreateEmbed(Arg.Any<IDiscordChannel>(), Arg.Is<EmbedOptions>(options =>
			options.Title == "1ste toernooi" &&
			HasField(options, "Status", "registration started") &&
			HasField(options, "Tiers", "VI tot X") &&
			HasField(options, "Type", "Single elimination") &&
			HasField(options, "Staat", "in progress") &&
			HasField(options, "Best of", "3") &&
			options.Fields.Any(f => f.Value.Contains("https://twitch.tv/wot_blitz"))), Arg.Any<IDiscordMessage?>());
	}

	[TestMethod]
	public async Task ShowTournamentInfo_ShowsDatesAmountsAndRules_WhenTheyAreSet()
	{
		// Arrange.
		DateTime start = new(2026, 5, 1, 18, 30, 0, DateTimeKind.Utc);
		WotbTournamentInfo tournament = new()
		{
			Title = "Blitz Cup",
			Status = "upcoming",
			Description = "Beschrijving",
			Rules = "Geen artillerie",
			OtherRules = "Andere regels",
			PrizeDescription = "Goud",
			StartAt = start,
			RegistrationStartAt = start.AddDays(-7),
			RegistrationEndAt = start.AddDays(-1),
			MatchesStartAt = start.AddHours(1),
			EndAt = start.AddHours(5),
			MinPlayersCount = 4,
			Fee = new WotbTournamentAmount { Amount = 10, Currency = "gold" },
			WinnerAward = new WotbTournamentAmount { Amount = 100 },
			MediaLinks = [],
			Stages = [],
		};

		// Act.
		await _service!.ShowTournamentInfo(Substitute.For<IDiscordChannel>(), tournament, "Toernooi");

		// Assert.
		await _messageServiceMock!.Received(1).CreateEmbed(Arg.Any<IDiscordChannel>(), Arg.Is<EmbedOptions>(options =>
			HasField(options, "Titel", "Blitz Cup") &&
			HasField(options, "Start op", start.ToLocalTime().ConvertToDate()) &&
			HasField(options, "Registreren", "Vanaf\n" + start.AddDays(-7).ToLocalTime().ConvertToDate() + "\ntot\n" + start.AddDays(-1).ToLocalTime().ConvertToDate()) &&
			HasField(options, "Matchen beginnen op", start.AddHours(1).ToLocalTime().ConvertToDate()) &&
			HasField(options, "Matchen eindigen op", start.AddHours(5).ToLocalTime().ConvertToDate()) &&
			HasField(options, "Minimum spelers vereist", "4") &&
			HasField(options, "Prijsbeschrijving", "Goud") &&
			HasField(options, "Overige regels", "Andere regels") &&
			HasField(options, "Inschrijvingsgeld", "10 (gold)") &&
			HasField(options, "Winnaarsgeld", "100") &&
			HasField(options, "Regels", "Geen artillerie") &&
			HasField(options, "Toernooi beschrijving", "Beschrijving") &&
			!options.Fields.Any(field => field.Name == "Tiers")), Arg.Any<IDiscordMessage?>());
	}

	[TestMethod]
	public async Task ShowTournamentInfo_LeavesOutEmptyValuesAndDuplicateRules_WhenTheyAreNotSet()
	{
		// Arrange.
		WotbTournamentInfo tournament = new()
		{
			Title = "Blitz Cup",
			Status = "upcoming",
			Description = "Dezelfde tekst",
			Rules = "Dezelfde tekst",
			Fee = new WotbTournamentAmount { Amount = 0, Currency = "gold" },
			MediaLinks = [],
			Stages = [],
		};

		// Act.
		await _service!.ShowTournamentInfo(Substitute.For<IDiscordChannel>(), tournament, "Toernooi");

		// Assert.
		await _messageServiceMock!.Received(1).CreateEmbed(Arg.Any<IDiscordChannel>(), Arg.Is<EmbedOptions>(options =>
			options.Fields.Count == 3 &&
			HasField(options, "Titel", "Blitz Cup") &&
			HasField(options, "Status", "upcoming") &&
			HasField(options, "Toernooi beschrijving", "Dezelfde tekst")), Arg.Any<IDiscordMessage?>());
	}

	[TestMethod]
	public async Task ShowTournamentInfo_MovesSectionsToTheirOwnFields_WhenTheTextIsTooLong()
	{
		// Arrange.
		string prizes = new('p', 600);
		string format = new('f', 600);
		string rules = new('r', 600);
		WotbTournamentInfo tournament = new()
		{
			Title = "Blitz Cup",
			Status = "upcoming",
			Description = "Intro\nPrijzen:\n" + prizes + "\n\nFormat:\n" + format + "\nEinde\n\nLaatste:",
			Rules = "Regels:\n" + rules + "\n" + rules,
			MediaLinks = [],
			Stages = [],
		};

		// Act.
		await _service!.ShowTournamentInfo(Substitute.For<IDiscordChannel>(), tournament, "Toernooi");

		// Assert.
		await _messageServiceMock!.Received(1).CreateEmbed(Arg.Any<IDiscordChannel>(), Arg.Is<EmbedOptions>(options =>
			options.Fields.Any(field => field.Name == "Regels:" && field.Value.Contains(rules + Environment.NewLine + rules)) &&
			options.Fields.Any(field => field.Name == "Regels" && field.Value.Length == 0) &&
			options.Fields.Any(field => field.Name == "Prijzen:" && field.Value.Contains(prizes) && !field.Value.Contains(format)) &&
			options.Fields.Any(field => field.Name == "Format:" && field.Value.Contains(format) && field.Value.Contains("Einde")) &&
			!options.Fields.Any(field => field.Name == "Laatste:") &&
			options.Fields.Any(field => field.Name == "Toernooi beschrijving" && field.Value.StartsWith("Intro"))), Arg.Any<IDiscordMessage?>());
	}

	[TestMethod]
	public async Task ShowTournamentInfo_LeavesOutDescription_WhenItIsStillTooLong()
	{
		// Arrange.
		WotbTournamentInfo tournament = new()
		{
			Title = "Blitz Cup",
			Status = "upcoming",
			Description = new string('d', 1100),
			MediaLinks = [],
			Stages = [],
		};

		// Act.
		await _service!.ShowTournamentInfo(Substitute.For<IDiscordChannel>(), tournament, "Toernooi");

		// Assert.
		await _messageServiceMock!.Received(1).CreateEmbed(Arg.Any<IDiscordChannel>(), Arg.Is<EmbedOptions>(options =>
			!options.Fields.Any(field => field.Name == "Toernooi beschrijving")), Arg.Any<IDiscordMessage?>());
	}

	[TestMethod]
	[DataRow(new[] { "1", "2" }, "**Je mag maar één cijfer meegeven!**")]
	[DataRow(new[] { "een" }, "**Je moet cijfer meegeven!**")]
	[DataRow(new[] { "101" }, "**Het getal mag maximum 100 zijn!**")]
	[DataRow(new[] { "0" }, "**Het getal moet groter zijn dan 0!**")]
	public async Task ReadTeams_SaysWhatIsWrongAndReturnsNull_WhenTheNumberIsInvalid(string[] parameters, string expectedMessage)
	{
		// Arrange.
		IDiscordChannel channel = SetupTeamChannels();

		// Act.
		List<Tier>? result = await _service!.ReadTeams(channel, _memberMock!, "NLBE", parameters);

		// Assert.
		Assert.IsNull(result);
		await _messageServiceMock!.Received(1).SendMessage(channel, _memberMock!, "NLBE", expectedMessage, MessageSeverity.Warning);
		await _signUpChannelMock!.DidNotReceiveWithAnyArgs().GetMessagesAsync(default);
	}

	[TestMethod]
	public async Task ReadTeams_ReturnsEmptyList_WhenTheTournamentLogChannelIsMissing()
	{
		// Arrange.
		IDiscordChannel channel = SetupTeamChannels();
		_guildMock!.GetChannel(TournamentLogChannelId).Returns((IDiscordChannel?) null);

		// Act.
		List<Tier>? result = await _service!.ReadTeams(channel, _memberMock!, "NLBE", []);

		// Assert.
		Assert.IsNotNull(result);
		Assert.IsEmpty(result);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().SendMessage(default!, default, default!, default!, default);
	}

	[TestMethod]
	public async Task ReadTeams_SaysMessageNotFound_WhenTheChannelHasTooFewMessages()
	{
		// Arrange.
		IDiscordChannel channel = SetupTeamChannels();
		_signUpChannelMock!.GetMessagesAsync(3).Returns([Substitute.For<IDiscordMessage>()]);
		_signUpChannelMock.Name.Returns("sign-up");

		// Act.
		List<Tier>? result = await _service!.ReadTeams(channel, _memberMock!, "NLBE", ["3"]);

		// Assert.
		Assert.IsNull(result);
		await _messageServiceMock!.Received(1).SendMessage(channel, _memberMock!, "NLBE", "**Dit bericht kon niet gevonden worden!**", MessageSeverity.Warning);
		_loggerMock!.Received(1).Log(LogLevel.Information, Arg.Any<EventId>(), Arg.Is<object>(o => o.ToString() == "Tournament sign-up message 3 not found in sign-up; no teams read."), null, Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task ReadTeams_LogsErrorAndSaysMessageNotFound_WhenTheMessagesCannotBeLoaded()
	{
		// Arrange.
		IDiscordChannel channel = SetupTeamChannels();
		InvalidOperationException exception = new("Discord is down");
		_signUpChannelMock!.GetMessagesAsync(1).Returns(Task.FromException<IReadOnlyList<IDiscordMessage>>(exception));

		// Act.
		List<Tier>? result = await _service!.ReadTeams(channel, _memberMock!, "NLBE", []);

		// Assert.
		Assert.IsNull(result);
		await _messageServiceMock!.Received(1).SendMessage(channel, _memberMock!, "NLBE", "**Dit bericht kon niet gevonden worden!**", MessageSeverity.Warning);
		_loggerMock!.Received(1).Log(LogLevel.Error, Arg.Any<EventId>(), Arg.Any<object>(), exception, Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task ReadTeams_ReadsTeamsFromTheLog_WhenTheBotPostedTheSignUpMessage()
	{
		// Arrange.
		IDiscordChannel channel = SetupTeamChannels();
		DateTimeOffset postedAt = new DateTimeOffset(new DateTime(2026, 5, 1, 20, 0, 0, DateTimeKind.Local)).ToUniversalTime();
		IDiscordMessage signUpMessage = CreateMessage(BotUserId, postedAt, string.Empty);
		_signUpChannelMock!.GetMessagesAsync(1).Returns([signUpMessage]);
		string tier6 = Emoj.GetName(6);
		string tier8 = Emoj.GetName(8);
		List<IDiscordMessage> logEntries =
		[
			CreateMessage(BotUserId, postedAt.AddMinutes(2), "01-05-2026 20:02|Teams|[TAG] Bob\\_1|" + tier8 + "|Org|222"),
			CreateMessage(BotUserId, postedAt.AddMinutes(1), "01-05-2026 20:01|Teams|Alice|" + tier8 + "|[TAG] Org\\_1|111"),
			CreateMessage(BotUserId, postedAt.AddMinutes(3), "01-05-2026 20:03|Teams|Carol|" + tier6 + "|Org|333"),
			CreateMessage(BotUserId, postedAt.AddMinutes(4), "01-05-2026 20:04|Other|Dave|" + tier6 + "|Org|444"),
		];
		IReadOnlyList<IDiscordMessage> logMessages = [.. logEntries];
		_tournamentLogChannelMock!.GetMessagesAsync(100).Returns(logMessages);
		_discordMessageUtilsMock!.SortMessages(logMessages).Returns(new Dictionary<DateTime, List<IDiscordMessage>>
		{
			[postedAt.LocalDateTime.AddDays(-1)] = [],
			[postedAt.LocalDateTime] = logEntries,
		});

		// Act.
		List<Tier>? result = await _service!.ReadTeams(channel, _memberMock!, "NLBE", []);

		// Assert.
		Assert.IsNotNull(result);
		Assert.HasCount(2, result);
		Assert.AreEqual(tier6, result[0].TierNummer);
		Assert.AreEqual(6, result[0].Index);
		Assert.AreEqual(tier8, result[1].TierNummer);
		Assert.AreEqual("[TAG] Org_1", result[1].Organisator);
		CollectionAssert.AreEqual(new List<Tuple<ulong, string>> { new(111, "**Alice**"), new(222, @"**\[TAG\] Bob\_1**") }, result[1].Deelnemers);
	}

	[TestMethod]
	public async Task ReadTeams_ReturnsNoTeamsAndLogsDebug_WhenTheLogHasNoEntriesOfTheSignUpDay()
	{
		// Arrange.
		IDiscordChannel channel = SetupTeamChannels();
		DateTimeOffset postedAt = new DateTimeOffset(new DateTime(2026, 5, 1, 20, 0, 0, DateTimeKind.Local)).ToUniversalTime();
		IDiscordMessage signUpMessage = CreateMessage(BotUserId, postedAt, string.Empty);
		_signUpChannelMock!.GetMessagesAsync(1).Returns([signUpMessage]);
		IReadOnlyList<IDiscordMessage> logMessages = [];
		_tournamentLogChannelMock!.GetMessagesAsync(100).Returns(logMessages);
		_discordMessageUtilsMock!.SortMessages(logMessages).Returns([]);

		// Act.
		List<Tier>? result = await _service!.ReadTeams(channel, _memberMock!, "NLBE", []);

		// Assert.
		Assert.IsNotNull(result);
		Assert.IsEmpty(result);
		_loggerMock!.Received(1).Log(LogLevel.Debug, Arg.Any<EventId>(), Arg.Is<object>(o => o.ToString()!.StartsWith("The tournament log channel has no entries from ")), null, Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task ReadTeams_ReturnsTheTeamsFromTheReactionsWithoutPostingThem_WhenSomeoneElsePostedTheSignUpMessage()
	{
		// Arrange.
		IDiscordChannel channel = SetupTeamChannels();
		IDiscordMessage signUpMessage = CreateMessage(5, DateTimeOffset.UtcNow, string.Empty);
		_signUpChannelMock!.GetMessagesAsync(1).Returns([signUpMessage]);
		IDiscordEmoji tierEmoji = CreateEmoji(Emoj.GetName(8));
		IDiscordEmoji otherEmoji = CreateEmoji(":smile:");
		IDiscordUser alice = CreateUser(11, "alice");
		IDiscordUser bob = CreateUser(12, "bob");
		_discordMessageUtilsMock!.SortReactions(signUpMessage).Returns(new Dictionary<IDiscordEmoji, List<IDiscordUser>>
		{
			[tierEmoji] = [alice, bob],
			[otherEmoji] = [bob],
		});
		IDiscordMember aliceMember = Substitute.For<IDiscordMember>();
		aliceMember.DisplayName.Returns("[TAG] Alice_1");
		_guildMock!.GetMemberAsync(11).Returns(aliceMember);
		_guildMock.GetMemberAsync(12).Returns((IDiscordMember?) null);
		_discordClientMock!.Guilds.Returns(new Dictionary<ulong, IDiscordGuild> { [ServerId] = _guildMock });
		IDiscordMember organiser = Substitute.For<IDiscordMember>();
		organiser.DisplayName.Returns("Organisator");
		_userServiceMock!.GetDiscordMember(_guildMock, 5).Returns(organiser);

		// Act.
		List<Tier>? result = await _service!.ReadTeams(channel, _memberMock!, "NLBE", []);

		// Assert.
		Assert.IsNotNull(result);
		Assert.HasCount(1, result);
		Assert.AreEqual(8, result[0].Index);
		Assert.AreEqual("Organisator", result[0].Organisator);
		CollectionAssert.AreEqual(new List<Tuple<ulong, string>> { new(11, @"\[TAG\] Alice\_1"), new(12, @"Onbekend lid \(12\)") }, result[0].Deelnemers);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().CreateEmbed(default!, default!, default);
	}

	[TestMethod]
	public async Task ReadTeams_KeepsTheMarkedNames_WhenMembersSignedUpInSeveralTiers()
	{
		// Arrange.
		IDiscordChannel channel = SetupTeamChannels();
		IDiscordMessage signUpMessage = CreateMessage(5, DateTimeOffset.UtcNow, string.Empty);
		_signUpChannelMock!.GetMessagesAsync(1).Returns([signUpMessage]);
		IDiscordEmoji tier8 = CreateEmoji(Emoj.GetName(8));
		IDiscordEmoji tier9 = CreateEmoji(Emoj.GetName(9));
		IDiscordUser alice = CreateUser(11, "alice");
		IDiscordUser bob = CreateUser(12, "bob");
		_discordMessageUtilsMock!.SortReactions(signUpMessage).Returns(new Dictionary<IDiscordEmoji, List<IDiscordUser>>
		{
			[tier8] = [alice, bob],
			[tier9] = [alice],
		});
		IDiscordMember aliceMember = Substitute.For<IDiscordMember>();
		aliceMember.DisplayName.Returns("Alice");
		IDiscordMember bobMember = Substitute.For<IDiscordMember>();
		bobMember.DisplayName.Returns("Bob");
		_guildMock!.GetMemberAsync(11).Returns(aliceMember);
		_guildMock.GetMemberAsync(12).Returns(bobMember);
		_discordClientMock!.Guilds.Returns(new Dictionary<ulong, IDiscordGuild> { [ServerId] = _guildMock });
		IDiscordMember organiser = Substitute.For<IDiscordMember>();
		organiser.DisplayName.Returns("Organisator");
		_userServiceMock!.GetDiscordMember(_guildMock, 5).Returns(organiser);

		// Act.
		List<Tier>? teams = await _service!.ReadTeams(channel, _memberMock!, "NLBE", []);

		// Assert.
		Assert.IsNotNull(teams);
		Assert.HasCount(2, teams);
		Assert.IsTrue(teams.All(team => team.IsEditedWithRedundance()));
		Tier tier8Team = teams.Single(team => team.TierNummer == Emoj.GetName(8));
		Assert.IsTrue(tier8Team.Deelnemers.Any(user => user.Item1 == 11 && user.Item2.StartsWith('`')));
		Assert.IsTrue(tier8Team.Deelnemers.Any(user => user.Item1 == 12 && user.Item2.StartsWith("**")));
	}

	[TestMethod]
	public async Task ReadTeams_ReturnsNoTeams_WhenTheSignUpMessageHasNoTierReactions()
	{
		// Arrange.
		IDiscordChannel channel = SetupTeamChannels();
		IDiscordMessage signUpMessage = CreateMessage(5, DateTimeOffset.UtcNow, string.Empty);
		_signUpChannelMock!.GetMessagesAsync(1).Returns([signUpMessage]);
		_discordMessageUtilsMock!.SortReactions(signUpMessage).Returns([]);

		// Act.
		List<Tier>? result = await _service!.ReadTeams(channel, _memberMock!, "NLBE", []);

		// Assert.
		Assert.IsNotNull(result);
		Assert.IsEmpty(result);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().CreateEmbed(default!, default!, default);
	}

	[TestMethod]
	public async Task ReadTeams_FindsTheLogEntries_WhenTheServerIsNotOnUtc()
	{
		// Arrange. Discord timestamps are UTC, the log is written in local time: the same moment must match.
		IDiscordChannel channel = SetupTeamChannels();
		DateTimeOffset localPostedAt = new(new DateTime(2026, 7, 1, 0, 30, 0, DateTimeKind.Local));
		IDiscordMessage signUpMessage = CreateMessage(BotUserId, localPostedAt.ToUniversalTime(), string.Empty);
		_signUpChannelMock!.GetMessagesAsync(1).Returns([signUpMessage]);
		string tier8 = Emoj.GetName(8);
		IDiscordMessage entry = CreateMessage(BotUserId, localPostedAt, "1-07-2026 0:30:00|Teams|Alice|" + tier8 + "|Org|111");
		IReadOnlyList<IDiscordMessage> logMessages = [entry];
		_tournamentLogChannelMock!.GetMessagesAsync(100).Returns(logMessages);
		_discordMessageUtilsMock!.SortMessages(logMessages).Returns(new Dictionary<DateTime, List<IDiscordMessage>>
		{
			[new DateTime(2026, 7, 1, 0, 30, 0, DateTimeKind.Local)] = [entry],
		});

		// Act.
		List<Tier>? result = await _service!.ReadTeams(channel, _memberMock!, "NLBE", []);

		// Assert.
		Assert.IsNotNull(result);
		Assert.HasCount(1, result);
		Assert.AreEqual(tier8, result[0].TierNummer);
	}

	[TestMethod]
	public async Task GetMentions_MentionsByIdThenByNameAndElseUsesTheName()
	{
		// Arrange.
		IDiscordGuild guild = Substitute.For<IDiscordGuild>();
		_discordClientMock!.GetGuildAsync(ServerId).Returns(guild);
		IDiscordMember byId = Substitute.For<IDiscordMember>();
		byId.Mention.Returns("<@10>");
		guild.GetMemberAsync(10).Returns(byId);
		IDiscordMember byName = Substitute.For<IDiscordMember>();
		byName.DisplayName.Returns("[TAG] Bob");
		byName.Mention.Returns("<@20>");
		IDiscordMember withoutMention = Substitute.For<IDiscordMember>();
		withoutMention.DisplayName.Returns("Carol");
		withoutMention.Mention.Returns(string.Empty);
		guild.GetAllMembersAsync().Returns([byName, withoutMention]);

		// Act.
		List<string>? result = await _service!.GetMentions([new(10, "Alice"), new(0, "[OLD] bob"), new(30, "Carol"), new(0, "Nobody")], ServerId);

		// Assert.
		Assert.IsNotNull(result);
		CollectionAssert.AreEqual(new List<string> { "<@10>", "<@20>", "@Carol", "@Nobody" }, result);
	}

	[TestMethod]
	public async Task CatchUpSignUps_LogsOnlyTheMissingSignUps_OfTheBotsAnnouncements()
	{
		// Arrange.
		SetupTeamChannels();
		string tier8 = Emoj.GetName(8);
		string tier9 = Emoj.GetName(9);
		string notATier = ":smile:";
		DateTimeOffset postedAt = new DateTimeOffset(new DateTime(2026, 5, 1, 20, 0, 0, DateTimeKind.Local)).ToUniversalTime();
		IDiscordEmoji emoji8 = CreateEmoji(tier8);
		IDiscordEmoji emoji9 = CreateEmoji(tier9);
		IDiscordEmoji smile = CreateEmoji(notATier);
		IDiscordMessage announcement = CreateMessage(BotUserId, postedAt, string.Empty);
		IReadOnlyList<IDiscordReaction> reactions = [CreateReaction(emoji8), CreateReaction(emoji9), CreateReaction(smile)];
		announcement.Reactions.Returns(reactions);
		IDiscordUser logged = CreateUser(11, "logged");
		IDiscordUser missing = CreateUser(12, "missing");
		IDiscordUser bot = CreateUser(BotUserId, "bot");
		bot.IsBot.Returns(true);
		announcement.GetReactionsAsync(emoji8).Returns([bot, logged, missing]);
		announcement.GetReactionsAsync(emoji9).Returns([bot, logged]);
		IDiscordMessage byHand = CreateMessage(5, postedAt, string.Empty);
		IDiscordMessage older = CreateMessage(BotUserId, postedAt.AddDays(-1), string.Empty);
		IReadOnlyList<IDiscordReaction> olderReactions = [CreateReaction(emoji8)];
		older.Reactions.Returns(olderReactions);
		_signUpChannelMock!.GetMessagesAsync(5).Returns([byHand, announcement, older]);
		IDiscordMessage entry = CreateMessage(BotUserId, postedAt, "1-05-2026 20:00:00|Teams|Logged|" + tier8 + "|Org|11");
		IDiscordMessage otherEntry = CreateMessage(BotUserId, postedAt, "1-05-2026 20:00:00|Other|x|" + tier8 + "|Org|12");
		IReadOnlyList<IDiscordMessage> logMessages = [entry, otherEntry];
		_tournamentLogChannelMock!.GetMessagesAsync(100).Returns(logMessages);
		_discordMessageUtilsMock!.SortMessages(logMessages).Returns(new Dictionary<DateTime, List<IDiscordMessage>>
		{
			[postedAt.LocalDateTime] = [entry, otherEntry],
		});
		_discordMessageUtilsMock.GetDiscordEmoji(Arg.Any<string>()).Returns(call => call.Arg<string>() == tier8 ? emoji8 : call.Arg<string>() == tier9 ? emoji9 : smile);
		announcement.GetReactionsAsync(emoji8).Returns([bot, logged, missing]);
		IDiscordMessage reloaded = CreateMessage(BotUserId, postedAt, string.Empty);
		reloaded.Embeds.Returns([]);
		reloaded.Channel.Guild.Returns(_guildMock);
		_signUpChannelMock.GetMessageAsync(announcement.Id).Returns(reloaded);
		IDiscordMember organiser = Substitute.For<IDiscordMember>();
		organiser.DisplayName.Returns("Org");
		_userServiceMock!.GetDiscordMember(_guildMock!, BotUserId).Returns(organiser);
		IDiscordMember loggedMember = Substitute.For<IDiscordMember>();
		loggedMember.DisplayName.Returns("Logged");
		_guildMock!.GetMemberAsync(11).Returns(loggedMember);
		IDiscordMember missingMember = Substitute.For<IDiscordMember>();
		missingMember.DisplayName.Returns("Missing");
		_guildMock.GetMemberAsync(12).Returns(missingMember);

		// Act.
		int result = await _service!.CatchUpSignUps(_guildMock!);

		// Assert.
		Assert.AreEqual(2, result);
		await _tournamentLogChannelMock.Received(1).SendMessageAsync(Arg.Is<string>(content => content.EndsWith("|Teams|Missing|" + tier8 + "|Org|12")));
		await _tournamentLogChannelMock.Received(1).SendMessageAsync(Arg.Is<string>(content => content.EndsWith("|Teams|Logged|" + tier9 + "|Org|11")));
		await older.Received(1).GetReactionsAsync(emoji8);
		await byHand.DidNotReceiveWithAnyArgs().GetReactionsAsync(default!);
		_loggerMock!.Received(1).Log(LogLevel.Information, Arg.Any<EventId>(), Arg.Is<object>(o => o.ToString()!.Contains("for missed tournament sign-ups: 2 logged")), null, Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task CatchUpSignUps_SkipsAnnouncementsOlderThanTheReadableLog_WhenTheLogIsFull()
	{
		// Arrange.
		SetupTeamChannels();
		DateTimeOffset postedAt = new DateTimeOffset(new DateTime(2026, 5, 1, 20, 0, 0, DateTimeKind.Local)).ToUniversalTime();
		IDiscordMessage old = CreateMessage(BotUserId, postedAt.AddDays(-10), string.Empty);
		_signUpChannelMock!.GetMessagesAsync(5).Returns([old]);
		IReadOnlyList<IDiscordMessage> logMessages = [.. Enumerable.Range(0, 100).Select(_ => CreateMessage(BotUserId, postedAt, "x"))];
		_tournamentLogChannelMock!.GetMessagesAsync(100).Returns(logMessages);
		_discordMessageUtilsMock!.SortMessages(logMessages).Returns([]);

		// Act.
		int result = await _service!.CatchUpSignUps(_guildMock!);

		// Assert.
		Assert.AreEqual(0, result);
		await old.DidNotReceiveWithAnyArgs().GetReactionsAsync(default!);
		_loggerMock!.Received(1).Log(LogLevel.Debug, Arg.Any<EventId>(), Arg.Is<object>(o => o.ToString()!.Contains("the log no longer reaches back that far")), null, Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task CatchUpSignUps_ReturnsZero_WhenTheTournamentLogChannelIsMissing()
	{
		// Arrange.
		SetupTeamChannels();
		_guildMock!.GetChannel(TournamentLogChannelId).Returns((IDiscordChannel?) null);

		// Act.
		int result = await _service!.CatchUpSignUps(_guildMock);

		// Assert.
		Assert.AreEqual(0, result);
		await _signUpChannelMock!.DidNotReceiveWithAnyArgs().GetMessagesAsync(default);
	}

	[TestMethod]
	public async Task GenerateLogMessage_LogsTheSignUp_WhenTheBotOfferedTheTier()
	{
		// Arrange.
		SetupTeamChannels();
		IDiscordChannel signUpChannel = _signUpChannelMock!;
		string tier = Emoj.GetName(8);
		IDiscordEmoji tierEmoji = CreateEmoji(tier);
		_discordMessageUtilsMock!.GetDiscordEmoji(tier).Returns(tierEmoji);
		IDiscordMessage message = CreateMessage(BotUserId, new DateTimeOffset(2026, 5, 1, 20, 0, 0, TimeSpan.Zero), string.Empty);
		IDiscordUser bot = CreateUser(BotUserId, "bot");
		message.GetReactionsAsync(tierEmoji).Returns([bot]);
		IDiscordMember alice = Substitute.For<IDiscordMember>();
		alice.DisplayName.Returns("Alice");
		_guildMock!.GetMemberAsync(42).Returns(alice);
		IDiscordMessage reloaded = CreateMessage(BotUserId, DateTimeOffset.UtcNow, string.Empty);
		reloaded.Embeds.Returns([]);
		reloaded.Channel.Guild.Returns(_guildMock);
		signUpChannel.GetMessageAsync(message.Id).Returns(reloaded);
		IDiscordMember organiser = Substitute.For<IDiscordMember>();
		organiser.DisplayName.Returns("Org");
		_userServiceMock!.GetDiscordMember(_guildMock, BotUserId).Returns(organiser);

		// Act.
		await _service!.GenerateLogMessage(message, signUpChannel, 42, tier);

		// Assert.
		await _tournamentLogChannelMock!.Received(1).SendMessageAsync(Arg.Is<string>(content => content.EndsWith("|Teams|Alice|" + tier + "|Org|42")));
	}

	[TestMethod]
	public async Task GenerateLogMessage_RemovesTheReaction_WhenTheBotDidNotOfferTheTier()
	{
		// Arrange.
		SetupTeamChannels();
		string tier = Emoj.GetName(8);
		IDiscordEmoji tierEmoji = CreateEmoji(tier);
		_discordMessageUtilsMock!.GetDiscordEmoji(tier).Returns(tierEmoji);
		IDiscordMessage message = CreateMessage(BotUserId, DateTimeOffset.UtcNow, string.Empty);
		message.GetReactionsAsync(tierEmoji).Returns([]);

		// Act.
		await _service!.GenerateLogMessage(message, _signUpChannelMock!, 42, tier);

		// Assert.
		await message.Received(1).DeleteReactionsEmojiAsync(tierEmoji);
		await _tournamentLogChannelMock!.DidNotReceive().SendMessageAsync(Arg.Any<string>());
	}

	[TestMethod]
	public async Task GenerateLogMessage_DoesNothing_WhenSomeoneElsePostedTheMessage()
	{
		// Arrange.
		SetupTeamChannels();
		string tier = Emoj.GetName(8);
		IDiscordMessage message = CreateMessage(5, DateTimeOffset.UtcNow, string.Empty);

		// Act.
		await _service!.GenerateLogMessage(message, _signUpChannelMock!, 42, tier);

		// Assert.
		await message.DidNotReceiveWithAnyArgs().GetReactionsAsync(default!);
		await _tournamentLogChannelMock!.DidNotReceive().SendMessageAsync(Arg.Any<string>());
	}

	[TestMethod]
	public async Task ReadTeams_MarksParticipantsByHowManyTeamsTheyAreIn_WhenSomeoneElsePostedTheSignUpMessage()
	{
		// Arrange.
		IDiscordChannel channel = SetupTeamChannels();
		IDiscordMessage signUpMessage = CreateMessage(5, DateTimeOffset.UtcNow, string.Empty);
		_signUpChannelMock!.GetMessagesAsync(1).Returns([signUpMessage]);
		IDiscordEmoji tier8 = CreateEmoji(Emoj.GetName(8));
		IDiscordEmoji tier9 = CreateEmoji(Emoj.GetName(9));
		IDiscordEmoji tier7 = CreateEmoji(Emoj.GetName(7));
		IDiscordUser alice = CreateUser(11, "alice");
		IDiscordUser bob = CreateUser(12, "bob");
		IDiscordUser carol = CreateUser(13, "carol");
		_discordMessageUtilsMock!.SortReactions(signUpMessage).Returns(new Dictionary<IDiscordEmoji, List<IDiscordUser>>
		{
			[tier8] = [alice, bob, carol],
			[tier9] = [alice, bob],
			[tier7] = [alice],
		});
		foreach (IDiscordUser user in new[] { alice, bob, carol })
		{
			ulong id = user.Id;
			IDiscordMember member = Substitute.For<IDiscordMember>();
			string username = user.Username;
			member.DisplayName.Returns("[TAG] " + username);
			_guildMock!.GetMemberAsync(id).Returns(member);
		}

		_discordClientMock!.Guilds.Returns(new Dictionary<ulong, IDiscordGuild> { [ServerId] = _guildMock! });

		// Act.
		List<Tier>? result = await _service!.ReadTeams(channel, _memberMock!, "NLBE", []);

		// Assert.
		Assert.IsNotNull(result);
		Assert.HasCount(3, result);
		Tier eight = result.Single(tier => tier.Index == 8);
		Assert.IsTrue(eight.Deelnemers.Any(participant => participant.Item2.Contains("alice")));
		Assert.IsTrue(eight.Deelnemers.Any(participant => participant.Item2.Contains("`[TAG] bob`")));
		Assert.IsTrue(eight.Deelnemers.Any(participant => participant.Item2.Contains(@"**\[TAG\] carol**")));
	}

	[TestMethod]
	public async Task GenerateLogMessage_UsesTheOrganisatorField_WhenTheMessageHasEmbeds()
	{
		// Arrange.
		SetupTeamChannels();
		string tier = Emoj.GetName(8);
		IDiscordEmoji tierEmoji = CreateEmoji(tier);
		_discordMessageUtilsMock!.GetDiscordEmoji(tier).Returns(tierEmoji);
		IDiscordMessage message = CreateMessage(BotUserId, DateTimeOffset.UtcNow, string.Empty);
		IDiscordUser bot = CreateUser(BotUserId, "bot");
		message.GetReactionsAsync(tierEmoji).Returns([bot]);
		IDiscordMember alice = Substitute.For<IDiscordMember>();
		alice.DisplayName.Returns("Alice");
		_guildMock!.GetMemberAsync(42).Returns(alice);
		IDiscordEmbed embed = Substitute.For<IDiscordEmbed>();
		embed.Fields.Returns(new DiscordEmbedBuilder().AddField("Tier", "8").AddField("Organisator", "Zed").Build().Fields);
		IDiscordMessage reloaded = CreateMessage(BotUserId, DateTimeOffset.UtcNow, string.Empty);
		reloaded.Embeds.Returns([embed]);
		_signUpChannelMock!.GetMessageAsync(message.Id).Returns(reloaded);

		// Act.
		await _service!.GenerateLogMessage(message, _signUpChannelMock, 42, tier);

		// Assert.
		await _tournamentLogChannelMock!.Received(1).SendMessageAsync(Arg.Is<string>(content => content.EndsWith("|Teams|Alice|" + tier + "|Zed|42")));
	}

	[TestMethod]
	public async Task GenerateLogMessage_UsesAnEmptyOrganisator_WhenTheEmbedsHaveNoOrganisatorField()
	{
		// Arrange.
		SetupTeamChannels();
		string tier = Emoj.GetName(8);
		IDiscordEmoji tierEmoji = CreateEmoji(tier);
		_discordMessageUtilsMock!.GetDiscordEmoji(tier).Returns(tierEmoji);
		IDiscordMessage message = CreateMessage(BotUserId, DateTimeOffset.UtcNow, string.Empty);
		IDiscordUser bot = CreateUser(BotUserId, "bot");
		message.GetReactionsAsync(tierEmoji).Returns([bot]);
		IDiscordMember alice = Substitute.For<IDiscordMember>();
		alice.DisplayName.Returns("Alice");
		_guildMock!.GetMemberAsync(42).Returns(alice);
		IDiscordEmbed embed = Substitute.For<IDiscordEmbed>();
		embed.Fields.Returns(new DiscordEmbedBuilder().AddField("Tier", "8").Build().Fields);
		IDiscordMessage reloaded = CreateMessage(BotUserId, DateTimeOffset.UtcNow, string.Empty);
		reloaded.Embeds.Returns([embed]);
		_signUpChannelMock!.GetMessageAsync(message.Id).Returns(reloaded);

		// Act.
		await _service!.GenerateLogMessage(message, _signUpChannelMock, 42, tier);

		// Assert.
		await _tournamentLogChannelMock!.Received(1).SendMessageAsync(Arg.Is<string>(content => content.EndsWith("|Teams|Alice|" + tier + "||42")));
	}

	[TestMethod]
	public async Task GetIndividualParticipants_ReturnsNoParticipants_WhenThereAreNoTeams()
	{
		// Arrange.
		IDiscordGuild guild = Substitute.For<IDiscordGuild>();

		// Act.
		List<Tuple<ulong, string>> fromNull = await _service!.GetIndividualParticipants(null!, guild);
		List<Tuple<ulong, string>> fromEmpty = await _service.GetIndividualParticipants([], guild);

		// Assert.
		Assert.IsEmpty(fromNull);
		Assert.IsEmpty(fromEmpty);
	}

	[TestMethod]
	public async Task GetIndividualParticipants_ReturnsEachParticipantOnceSortedByName_WhenTheyAreInSeveralTeams()
	{
		// Arrange.
		IDiscordGuild guild = Substitute.For<IDiscordGuild>();
		IDiscordMember bobMember = Substitute.For<IDiscordMember>();
		bobMember.DisplayName.Returns("Bob");
		guild.GetMemberAsync(12).Returns(bobMember);
		guild.GetMemberAsync(13).Returns<IDiscordMember?>(_ => throw new InvalidOperationException("Gone."));
		Tier first = new()
		{
			Organisator = "Org"
		};
		first.AddDeelnemer("Zoe", 11);
		first.AddDeelnemer("Bob", 12);
		first.AddDeelnemer("Gone", 13);
		Tier second = new()
		{
			Organisator = "Org"
		};
		second.AddDeelnemer("Bob", 12);
		second.AddDeelnemer("Org", 14);

		// Act.
		List<Tuple<ulong, string>> result = await _service!.GetIndividualParticipants([first, second], guild);

		// Assert.
		CollectionAssert.AreEqual(new List<Tuple<ulong, string>> { new(12, "Bob"), new(13, "Gone"), new(0, "Org"), new(11, "Zoe") }, result);
	}

	[TestMethod]
	public async Task ReadTeams_RecognisesAParticipantInTwoTiers_WhenTheClanTagChangedInBetween()
	{
		// Arrange.
		IDiscordChannel channel = SetupTeamChannels();
		DateTimeOffset postedAt = new DateTimeOffset(new DateTime(2026, 5, 1, 20, 0, 0, DateTimeKind.Local)).ToUniversalTime();
		IDiscordMessage signUpMessage = CreateMessage(BotUserId, postedAt, string.Empty);
		_signUpChannelMock!.GetMessagesAsync(1).Returns([signUpMessage]);
		List<IDiscordMessage> logEntries =
		[
			CreateMessage(BotUserId, postedAt.AddMinutes(1), "01-05-2026 20:01|Teams|[NLBE] Bob\\_1|" + Emoj.GetName(8) + "|Org|222"),
			CreateMessage(BotUserId, postedAt.AddMinutes(2), "01-05-2026 20:02|Teams|[NLBE2] Bob\\_1|" + Emoj.GetName(6) + "|Org|222"),
		];
		IReadOnlyList<IDiscordMessage> logMessages = [.. logEntries];
		_tournamentLogChannelMock!.GetMessagesAsync(100).Returns(logMessages);
		_discordMessageUtilsMock!.SortMessages(logMessages).Returns(new Dictionary<DateTime, List<IDiscordMessage>> { [postedAt.LocalDateTime] = logEntries });

		// Act.
		List<Tier>? result = await _service!.ReadTeams(channel, _memberMock!, "NLBE", []);

		// Assert: code-formatted, because exactly one other tier has them.
		Assert.IsNotNull(result);
		CollectionAssert.AreEqual(new List<Tuple<ulong, string>> { new(222, "`[NLBE2] Bob_1`") }, result[0].Deelnemers);
		CollectionAssert.AreEqual(new List<Tuple<ulong, string>> { new(222, "`[NLBE] Bob_1`") }, result[1].Deelnemers);
	}

	[TestMethod]
	public async Task GetIndividualParticipants_IgnoresTheClanTag_WhenComparingAndSortingNames()
	{
		// Arrange.
		IDiscordGuild guild = Substitute.For<IDiscordGuild>();
		Tier team = new()
		{
			Organisator = "[NLBE] Org_1"
		};
		team.AddDeelnemer(@"\[ZZZ\] Alice", 11);
		team.AddDeelnemer(@"**\[NLBE2\] Org\_1**", 14);
		team.AddDeelnemer("Zoe", 0);
		team.AddDeelnemer(@"\[AAA\] Zoe", 0);

		// Act.
		List<Tuple<ulong, string>> result = await _service!.GetIndividualParticipants([team], guild);

		// Assert.
		Assert.HasCount(3, result);
		Assert.AreEqual(11UL, result[0].Item1);
		Assert.AreEqual("[NLBE] Org_1", result[1].Item2);
		Assert.AreEqual("Zoe", result[2].Item2);
	}

	private IDiscordChannel SetupTeamChannels()
	{
		IDiscordChannel channel = Substitute.For<IDiscordChannel>();
		channel.Guild.Returns(_guildMock);
		_signUpChannelMock!.Guild.Returns(_guildMock);
		_tournamentLogChannelMock!.Guild.Returns(_guildMock);
		_guildMock!.GetChannel(SignUpChannelId).Returns(_signUpChannelMock);
		_guildMock.GetChannel(TournamentLogChannelId).Returns(_tournamentLogChannelMock);
		return channel;
	}

	private static IDiscordMessage CreateMessage(ulong authorId, DateTimeOffset timestamp, string content)
	{
		IDiscordMessage message = Substitute.For<IDiscordMessage>();
		IDiscordUser author = CreateUser(authorId, "author");
		message.Author.Returns(author);
		message.Timestamp.Returns(timestamp);
		message.Content.Returns(content);
		return message;
	}

	private static IDiscordUser CreateUser(ulong id, string username)
	{
		IDiscordUser user = Substitute.For<IDiscordUser>();
		user.Id.Returns(id);
		user.Username.Returns(username);
		return user;
	}

	private static IDiscordReaction CreateReaction(IDiscordEmoji emoji)
	{
		IDiscordReaction reaction = Substitute.For<IDiscordReaction>();
		reaction.Emoji.Returns(emoji);
		return reaction;
	}

	private static IDiscordEmoji CreateEmoji(string name)
	{
		IDiscordEmoji emoji = Substitute.For<IDiscordEmoji>();
		emoji.ToString().Returns(name);
		emoji.Name.Returns(name);
		return emoji;
	}

	private static bool HasField(EmbedOptions options, string name, string value)
	{
		return options.Fields.Any(field => field.Name == name && field.Value.TrimEnd() == value);
	}

	private void SetupTournaments(params WotbTournament[] tournaments)
	{
		_tournamentsRepositoryMock!.GetAllAsync().Returns(tournaments);

		foreach (WotbTournament tournament in tournaments)
		{
			_tournamentsRepositoryMock.GetByIdAsync(tournament.TournamentId).Returns(new WotbTournamentInfo { TournamentId = tournament.TournamentId });
		}
	}

	private static WotbTournament Tournament(long id, DateTime? startAt, DateTime? endAt = null)
	{
		return new WotbTournament { TournamentId = id, StartAt = startAt, EndAt = endAt };
	}
}
