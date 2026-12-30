namespace NLBE_Bot.Tests.Commands;

using Microsoft.Extensions.Logging;
using NLBE_Bot.Commands;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Models;
using NLBE_Bot.Services;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using NSubstitute.Extensions;
using WorldOfTanksBlitzApi.Models;

[TestClass]
public class DeputyPollCommandsTests : CommandTestsBase
{
	private DeputyPollCommands? _commands;

	[TestInitialize]
	public void Setup()
	{
		ILogger<DeputyPollCommands> logger = Substitute.For<ILogger<DeputyPollCommands>>();
		_loggerMock = logger;
		_commands = new DeputyPollCommands(logger, _options!, _discordMessageUtilsMock!, CreateServices(), new WotbLookups(_accountsRepositoryMock!, _clansRepositoryMock!, _vehiclesRepositoryMock!), new FixedTimeProvider(Now));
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
			LastBattleTime = new DateTime(2026, 3, 3, 22, 30, 0, DateTimeKind.Utc),
			Statistics = new WotbAccountStatistics { All = new WotbAccountStatisticsDetails { Battles = 12300 }, Rating = new WotbAccountStatisticsRating { Battles = 45 } }
		};
		SetupConfirmedPlayer("Ghost", account, (false, "JA"));
		_clansRepositoryMock!.GetAccountClanInfoAsync(1).Returns(new WotbAccountClanInfo { AccountId = 1, JoinedAt = new DateTime(2025, 12, 31, 23, 0, 0, DateTimeKind.Utc), Clan = new WotbClanInfo { Tag = "NLBE" } });

		// Act.
		await _commands!.HandleDeputyPoll(_ctxMock!, "nlbe", "inactief", "Ghost");

		// Assert.
		await _messageServiceMock!.Received(1).CreateEmbed(polls, Arg.Is<EmbedOptions>(o =>
			o.Content == "<@&701>" &&
			o.Title == "Poll" &&
			o.Author.Name == "[TAG] Moderator_1" &&
			o.Emojis.Count == 3 &&
			o.Description.StartsWith("**Ghost** van **NLBE** heeft zijn laatste battle gespeeld op 4-3-2026 en heeft in totaal **12345** battles gespeeld.\n[Meer details op Blitzstars](https://www.blitzstars.com/player/eu/Ghost), als de speler daar gevolgd wordt.\n") &&
			o.Description.Contains("Deze speler sloot zich op 1-1-2026 aan in de clan.")));
		VerifyLogged(LogLevel.Information, "Deputy poll (inactief) about Ghost posted in");
	}

	[TestMethod]
	public async Task HandleDeputyPoll_PostsPollWithAnUnknownNumberOfBattles_WhenWargamingHasNoBattles()
	{
		// Arrange.
		(_, IDiscordChannel polls) = ArrangeDeputyPoll();
		SetupConfirmedPlayer("Ghost", new WotbAccountInfo { AccountId = 1, Nickname = "Ghost" }, (false, "ja"));

		// Act.
		await _commands!.HandleDeputyPoll(_ctxMock!, "nlbe", "inactief", "Ghost");

		// Assert.
		await _messageServiceMock!.Received(1).CreateEmbed(polls, Arg.Is<EmbedOptions>(o => o.Description.Contains("heeft in totaal een **onbekend** aantal battles gespeeld.")));
	}

	private static readonly DateTimeOffset Now = new(2026, 6, 30, 12, 0, 0, TimeSpan.Zero);

	private async Task<string> PostInactivePoll(params DateTime?[] lastBattles)
	{
		(_, IDiscordChannel polls) = ArrangeDeputyPoll();
		SetupConfirmedPlayer("Ghost", new WotbAccountInfo { AccountId = 1, Nickname = "Ghost" }, (false, "ja"));
		_accountsRepositoryMock!.GetTankStatisticsAsync(1).Returns([.. lastBattles.Select(time => new WotbTankStatistics { LastBattleTime = time })]);
		string description = string.Empty;
		await _messageServiceMock!.CreateEmbed(polls, Arg.Do<EmbedOptions>(o => description = o.Description));

		await _commands!.HandleDeputyPoll(_ctxMock!, "nlbe", "inactief", "Ghost");

		return description;
	}

	private static DateTime DaysAgo(double days)
	{
		return Now.UtcDateTime.AddDays(-days);
	}

	[TestMethod]
	public async Task HandleDeputyPoll_ShowsInHowManyTanksThePlayerPlayed_WhenTheSubjectIsInactive()
	{
		// Arrange & Act. A tank without a last battle was never played.
		string description = await PostInactivePoll(DaysAgo(0), DaysAgo(30), DaysAgo(30.01), DaysAgo(90), DaysAgo(90.01), null);

		// Assert.
		Assert.Contains("battles gespeeld.\nSpeelde in de laatste 30 dagen in **2** verschillende tanks en in de laatste 90 dagen in **4**.\n[Meer details", description);
	}

	[TestMethod]
	public async Task HandleDeputyPoll_WritesOneTank_WhenThePlayerPlayedOneTankInTheLast30Days()
	{
		// Arrange & Act.
		string description = await PostInactivePoll(DaysAgo(1), DaysAgo(60));

		// Assert.
		Assert.Contains("in de laatste 30 dagen in **1** tank en in de laatste 90 dagen in **2**.", description);
	}

	[TestMethod]
	public async Task HandleDeputyPoll_LeavesOutTheTanks_WhenThePlayerPlayedNoneInTheLast90Days()
	{
		// Arrange & Act.
		string description = await PostInactivePoll(DaysAgo(91), null);

		// Assert.
		Assert.Contains("battles gespeeld.\n[Meer details", description);
	}

	[TestMethod]
	public async Task HandleDeputyPoll_PostsPollWithoutTheTanks_WhenWargamingDoesNotGiveThem()
	{
		// Arrange.
		(_, IDiscordChannel polls) = ArrangeDeputyPoll();
		SetupConfirmedPlayer("Ghost", new WotbAccountInfo { AccountId = 1, Nickname = "Ghost" }, (false, "ja"));
		_accountsRepositoryMock!.GetTankStatisticsAsync(1).ThrowsAsync(new TimeoutException("Rate limited."));

		// Act.
		await _commands!.HandleDeputyPoll(_ctxMock!, "nlbe", "inactief", "Ghost");

		// Assert.
		await _messageServiceMock!.Received(1).CreateEmbed(polls, Arg.Is<EmbedOptions>(o => o.Description.Contains("battles gespeeld.\n[Meer details")));
		VerifyLoggedWarning("Could not read the tanks of Ghost");
	}

	[TestMethod]
	[DataRow("nieuw")]
	[DataRow("overstap")]
	public async Task HandleDeputyPoll_DoesNotAskForTheTanks_WhenTheSubjectIsNotInactive(string subject)
	{
		// Arrange.
		(_, IDiscordChannel polls) = ArrangeDeputyPoll();
		SetupConfirmedPlayer("Ghost", new WotbAccountInfo { AccountId = 1, Nickname = "Ghost" }, (false, "ja"));

		// Act.
		await _commands!.HandleDeputyPoll(_ctxMock!, "nlbe", subject, "Ghost", "Clan");

		// Assert.
		await _messageServiceMock!.Received(1).CreateEmbed(polls, Arg.Any<EmbedOptions>());
		await _accountsRepositoryMock!.DidNotReceive().GetTankStatisticsAsync(Arg.Any<long>());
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
	public void Constructor_ThrowsArgumentNullException_WhenAnyDependencyIsNull()
	{
		// Arrange.
		ILogger<DeputyPollCommands> logger = Substitute.For<ILogger<DeputyPollCommands>>();
		WotbLookups lookups = new(_accountsRepositoryMock!, _clansRepositoryMock!, _vehiclesRepositoryMock!);

		// Act & Assert.
		Assert.ThrowsExactly<ArgumentNullException>(() => new DeputyPollCommands(null!, _options!, _discordMessageUtilsMock!, CreateServices(), lookups, TimeProvider.System));
		Assert.ThrowsExactly<ArgumentNullException>(() => new DeputyPollCommands(logger, null!, _discordMessageUtilsMock!, CreateServices(), lookups, TimeProvider.System));
		Assert.ThrowsExactly<ArgumentNullException>(() => new DeputyPollCommands(logger, _options!, null!, CreateServices(), lookups, TimeProvider.System));
		Assert.ThrowsExactly<ArgumentNullException>(() => new DeputyPollCommands(logger, _options!, _discordMessageUtilsMock!, null!, lookups, TimeProvider.System));
		Assert.ThrowsExactly<ArgumentNullException>(() => new DeputyPollCommands(logger, _options!, _discordMessageUtilsMock!, CreateServices(), null!, TimeProvider.System));
		Assert.ThrowsExactly<ArgumentNullException>(() => new DeputyPollCommands(logger, _options!, _discordMessageUtilsMock!, CreateServices(), lookups, null!));
	}
}
