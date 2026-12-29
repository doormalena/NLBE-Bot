namespace NLBE_Bot.Tests.Commands;

using Microsoft.Extensions.Logging;
using NLBE_Bot.Commands;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Models;
using NSubstitute;

[TestClass]
public class ReactionCommandsTests : CommandTestsBase
{
	private ReactionCommands? _commands;

	[TestInitialize]
	public void Setup()
	{
		ILogger<ReactionCommands> logger = Substitute.For<ILogger<ReactionCommands>>();
		_loggerMock = logger;
		_commands = new ReactionCommands(logger, _options!, _discordMessageUtilsMock!, CreateServices());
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

	private void SetupNamedChannel(string name, ulong id, params IDiscordMessage[] messages)
	{
		IDiscordChannel channel = Substitute.For<IDiscordChannel>();
		channel.Name.Returns(name);
		channel.Id.Returns(id);
		channel.GetMessagesAsync(Arg.Any<int>()).Returns(messages);
		_guildMock!.Channels.Returns(new Dictionary<ulong, IDiscordChannel> { { id, channel } });
	}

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

	[TestMethod]
	public void Constructor_ThrowsArgumentNullException_WhenAnyDependencyIsNull()
	{
		// Arrange.
		ILogger<ReactionCommands> logger = Substitute.For<ILogger<ReactionCommands>>();

		// Act & Assert.
		Assert.ThrowsExactly<ArgumentNullException>(() => new ReactionCommands(null!, _options!, _discordMessageUtilsMock!, CreateServices()));
		Assert.ThrowsExactly<ArgumentNullException>(() => new ReactionCommands(logger, null!, _discordMessageUtilsMock!, CreateServices()));
		Assert.ThrowsExactly<ArgumentNullException>(() => new ReactionCommands(logger, _options!, null!, CreateServices()));
		Assert.ThrowsExactly<ArgumentNullException>(() => new ReactionCommands(logger, _options!, _discordMessageUtilsMock!, null!));
	}
}
