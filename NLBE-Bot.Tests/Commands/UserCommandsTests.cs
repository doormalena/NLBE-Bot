namespace NLBE_Bot.Tests.Commands;

using DSharpPlus;
using DSharpPlus.Exceptions;
using Microsoft.Extensions.Logging;
using NLBE_Bot.Commands;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Models;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using NSubstitute.Extensions;
using WorldOfTanksBlitzApi.Models;

[TestClass]
public class UserCommandsTests : CommandTestsBase
{
	private UserCommands? _commands;

	[TestInitialize]
	public void Setup()
	{
		ILogger<UserCommands> logger = Substitute.For<ILogger<UserCommands>>();
		_loggerMock = logger;
		_commands = new UserCommands(_discordClientMock!, logger, _discordMessageUtilsMock!, CreateServices(), CreateLookups());
		// Nobody is a member of the server, unless a test says so.
		_guildMock!.GetMemberAsync(Arg.Any<ulong>()).Returns((IDiscordMember?) null);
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
	public async Task HandlePlayer_ShowsMember_WhenIdBelongsToAMemberOfTheServer()
	{
		// Arrange.
		SetCommand("user");
		IDiscordMember member = CreateServerMember("someone_123", "0", "[NLBE] Player");
		_guildMock!.GetMemberAsync(123UL).Returns(member);

		// Act.
		await _commands!.HandlePlayer(_ctxMock!, "-i", "123");

		// Assert.
		await _userServiceMock!.Received(1).ShowMemberInfo(_channelMock!, member);
		await _discordClientMock!.DidNotReceiveWithAnyArgs().GetUserAsync(default);
		await _messageServiceMock!.Received(1).ConfirmCommandExecuted(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandFailed(default!);
	}

	[TestMethod]
	public async Task HandlePlayer_SaysSomethingWentWrong_WhenLookingUpTheMemberFails()
	{
		// Arrange.
		SetCommand("user");
		InvalidOperationException ex = new("Discord is down");
		_guildMock!.GetMemberAsync(5UL).ThrowsAsync(ex);

		// Act.
		await _commands!.HandlePlayer(_ctxMock!, "-i", "5");

		// Assert.
		await _messageServiceMock!.Received(1).SaySomethingWentWrong(_channelMock!, _memberMock!, "TestGuild");
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().SayNoResults(default!, default!);
		await _userServiceMock!.DidNotReceiveWithAnyArgs().ShowMemberInfo(default!, default!);
		_loggerMock!.Received(1).Log(LogLevel.Error, Arg.Any<EventId>(), Arg.Any<object>(), ex, Arg.Any<Func<object, Exception?, string>>());
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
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
	[DataRow("play")]
	[DataRow("PLAYER")]
	[DataRow("[nlbe] pl")]
	public async Task HandlePlayer_ShowsMember_WhenOnlyTheNicknameMatches(string term)
	{
		// Arrange.
		SetCommand("user");
		IDiscordMember player = CreateServerMember("someone_123", "0", "[NLBE] Player");
		SetServerMembers(CreateServerMember("alice", "0", "Alice"), player);

		// Act.
		await _commands!.HandlePlayer(_ctxMock!, term);

		// Assert.
		await _userServiceMock!.Received(1).ShowMemberInfo(_channelMock!, player);
		await _messageServiceMock!.Received(1).ConfirmCommandExecuted(_messageMock!);
	}

	[TestMethod]
	public async Task HandlePlayer_ListsNicknameMatchesFirst_WhenTheUsernameOfAnotherMemberMatchesToo()
	{
		// Arrange.
		SetCommand("user");
		IDiscordMember usernameMatch = CreateServerMember("player_one", "0", "Alice");
		SetServerMembers(usernameMatch, CreateServerMember("someone_123", "0", "[NLBE] Player"));
		SetupReply("2");
		string expected = @"1. \[NLBE\] Player (someone\_123#0)" + Environment.NewLine + @"2. Alice (player\_one#0)" + Environment.NewLine;

		// Act.
		await _commands!.HandlePlayer(_ctxMock!, "player");

		// Assert.
		await _messageServiceMock!.Received(1).SayMultipleResults(_channelMock!, expected);
		await _userServiceMock!.Received(1).ShowMemberInfo(_channelMock!, usernameMatch);
	}

	[TestMethod]
	[DataRow("player", DisplayName = "Nickname and username match")]
	[DataRow("someone", DisplayName = "Only the username matches")]
	public async Task HandlePlayer_ShowsMemberOnce_WhenTheUsernameMatches(string term)
	{
		// Arrange.
		SetCommand("user");
		IDiscordMember player = CreateServerMember("Someone_player", "0", "[NLBE] Player");
		SetServerMembers(CreateServerMember("alice", "0", "Alice"), player);

		// Act.
		await _commands!.HandlePlayer(_ctxMock!, term);

		// Assert.
		await _userServiceMock!.Received(1).ShowMemberInfo(_channelMock!, player);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().SayMultipleResults(default!, default!);
	}

	[TestMethod]
	public async Task HandlePlayer_ListsNicknamesWithUsernames_WhenSeveralNicknamesMatch()
	{
		// Arrange.
		SetCommand("user");
		IDiscordMember second = CreateServerMember("someone_456", "0", "Play`er*");
		SetServerMembers(CreateServerMember("someone_123", "0", "[NLBE] Player"), second, CreateServerMember("alice", "0", "Alice"));
		SetupReply("2");
		string expected = @"1. \[NLBE\] Player (someone\_123#0)" + Environment.NewLine + @"2. Play\`er\* (someone\_456#0)" + Environment.NewLine;

		// Act.
		await _commands!.HandlePlayer(_ctxMock!, "play");

		// Assert.
		await _messageServiceMock!.Received(1).SayMultipleResults(_channelMock!, expected);
		await _userServiceMock!.Received(1).ShowMemberInfo(_channelMock!, second);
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
	public async Task HandlePlayer_SaysNotFound_WhenNoNicknameOrUsernameMatches()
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
		await _messageServiceMock!.Received(1).SayMultipleResults(_channelMock!, Arg.Is<string>(s => s.Contains("1. Bob (Bob#0001)") && s.Contains("2. Bobby (Bobby#0002)")));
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

	private void SetServerMembers(params IDiscordMember[] members)
	{
		_guildMock!.GetAllMembersAsync().Returns(members);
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
	public void Constructor_ThrowsArgumentNullException_WhenAnyDependencyIsNull()
	{
		// Arrange.
		ILogger<UserCommands> logger = Substitute.For<ILogger<UserCommands>>();

		// Act & Assert.
		Assert.ThrowsExactly<ArgumentNullException>(() => new UserCommands(null!, logger, _discordMessageUtilsMock!, CreateServices(), CreateLookups()));
		Assert.ThrowsExactly<ArgumentNullException>(() => new UserCommands(_discordClientMock!, null!, _discordMessageUtilsMock!, CreateServices(), CreateLookups()));
		Assert.ThrowsExactly<ArgumentNullException>(() => new UserCommands(_discordClientMock!, logger, null!, CreateServices(), CreateLookups()));
		Assert.ThrowsExactly<ArgumentNullException>(() => new UserCommands(_discordClientMock!, logger, _discordMessageUtilsMock!, null!, CreateLookups()));
		Assert.ThrowsExactly<ArgumentNullException>(() => new UserCommands(_discordClientMock!, logger, _discordMessageUtilsMock!, CreateServices(), null!));
	}
}
