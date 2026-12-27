namespace NLBE_Bot.Tests.Services;

using DSharpPlus.Entities;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NLBE_Bot.Helpers;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Models;
using NLBE_Bot.Services;
using NSubstitute;
using System;
using System.Threading.Tasks;
using WorldOfTanksBlitzApi.Models;

[TestClass]
public class MessageServiceTests
{
	private IDiscordClient? _discordClientMock;
	private ILogger<MessageService>? _loggerMock;
	private IDiscordMessageUtils? _discordMessageUtilsMock;
	private IMapService? _mapServiceMock;
	private ITankCardService? _tankCardServiceMock;
	private MessageService? _service;
	private IDiscordChannel? _channelMock;
	private IDiscordMember? _memberMock;
	private IDiscordUser? _userMock;

	[TestInitialize]
	public void Setup()
	{
		_discordClientMock = Substitute.For<IDiscordClient>();
		_loggerMock = Substitute.For<ILogger<MessageService>>();
		_discordMessageUtilsMock = Substitute.For<IDiscordMessageUtils>();
		_mapServiceMock = Substitute.For<IMapService>();
		_tankCardServiceMock = Substitute.For<ITankCardService>();

		_service = new MessageService(
			_discordClientMock,
			_loggerMock,
			_discordMessageUtilsMock,
			_mapServiceMock,
			_tankCardServiceMock
		);

		_channelMock = Substitute.For<IDiscordChannel>();
		_memberMock = Substitute.For<IDiscordMember>();
		_userMock = Substitute.For<IDiscordUser>();
	}

	[TestMethod]
	public async Task AskQuestion_ShouldThrow_WhenChannelIsNull()
	{
		// Act & Assert.
		await Assert.ThrowsExactlyAsync<ArgumentNullException>(() =>
			_service!.AskQuestion(null!, _userMock!, "Q", TimeSpan.FromMinutes(1), MessageSeverity.Information));
	}

	[TestMethod]
	public async Task AskQuestion_ReturnsTheAnswer_WhenAnsweredInTime()
	{
		// Arrange.
		IDiscordMessage discordMessage = Substitute.For<IDiscordMessage>();
		discordMessage.Content.Returns("Answer");

		IDiscordInteractivityResult<IDiscordMessage> resultMock = Substitute.For<IDiscordInteractivityResult<IDiscordMessage>>();
		resultMock.TimedOut.Returns(false);
		resultMock.Result.Returns(discordMessage);

		TimeSpan timeout = TimeSpan.FromDays(2);
		_userMock!.Mention.Returns("<@1>");
		_channelMock!.GetNextMessageAsync(_userMock!, timeout).Returns(Task.FromResult(resultMock));

		// Act.
		string? answer = await _service!.AskQuestion(_channelMock!, _userMock!, "Q", timeout, MessageSeverity.Information);

		// Assert.
		Assert.AreEqual("Answer", answer);
		await _channelMock.Received(1).SendMessageAsync("<@1>", EmbedArg.Is(MessageSeverity.Information, "Q"));
	}

	[TestMethod]
	public async Task AskQuestion_ReturnsNull_WhenNotAnsweredInTime()
	{
		// Arrange.
		IDiscordInteractivityResult<IDiscordMessage> resultMock = Substitute.For<IDiscordInteractivityResult<IDiscordMessage>>();
		resultMock.TimedOut.Returns(true);
		_channelMock!.GetNextMessageAsync(_userMock!, Arg.Any<TimeSpan>()).Returns(Task.FromResult(resultMock));

		_userMock!.Username.Returns("Player");

		// Act.
		string? answer = await _service!.AskQuestion(_channelMock!, _userMock!, "Q", TimeSpan.FromDays(2), MessageSeverity.Information);

		// Assert.
		Assert.IsNull(answer);
		_loggerMock!.Received(1).Log(
			LogLevel.Debug,
			Arg.Any<EventId>(),
			Arg.Is<object>(v => v!.ToString()!.StartsWith("Player did not answer the question")),
			null,
			Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task SendMessage_ShouldReturnMessage_WhenNoException()
	{
		// Arrange.
		IDiscordMessage messageMock = Substitute.For<IDiscordMessage>();
		_channelMock!.SendMessageAsync(EmbedArg.Is(MessageSeverity.Information, "hello")).Returns(Task.FromResult(messageMock));

		// Act.
		IDiscordMessage? result = await _service!.SendMessage(_channelMock!, _memberMock!, "GuildName", "hello", MessageSeverity.Information);

		// Assert.
		Assert.AreSame(messageMock, result);
	}

	[TestMethod]
	public async Task SendMessage_ShowsMentionsAsText_WhenMessageContainsThem()
	{
		// Act.
		await _service!.SendMessage(_channelMock!, _memberMock!, "GuildName", "a <@&1> <#2> @b", MessageSeverity.Information);

		// Assert.
		await _channelMock!.Received(1).SendMessageAsync(EmbedArg.Is(MessageSeverity.Information, "a <@\u200B&1> <#2> @\u200Bb"));
	}

	[TestMethod]
	public async Task SendMessage_ShouldCallSayBotNotAuthorized_AndSendPrivateMessage_WhenUnauthorized()
	{
		// Arrange.
		_channelMock!.SendMessageAsync(EmbedArg.Is(MessageSeverity.Information, "msg"))
			   .Returns<Task<IDiscordMessage>>(_ => throw new Exception("unauthorized"));

		// Act.
		IDiscordMessage? result = await _service!.SendMessage(_channelMock!, _memberMock!, "GuildName", "msg", MessageSeverity.Information);

		// Assert.
		Assert.IsNull(result);
		_loggerMock!.Received().Log(
			LogLevel.Error,
			Arg.Any<EventId>(),
			Arg.Is<object>(v => v!.ToString()!.Contains("Could not send message to channel")),
			Arg.Any<Exception>(),
			Arg.Any<Func<object, Exception?, string>>());
		await _channelMock.Received(1).SendMessageAsync(Arg.Is<IDiscordEmbed>(e => e.Description.Contains("De bot heeft onvoldoende rechten")));
		await _channelMock.DidNotReceive().SendMessageAsync(Arg.Is<IDiscordEmbed>(e => e.Description.Contains("te veel characters")));
		await _memberMock!.Received(1).SendMessageAsync("msg");
	}

	[TestMethod]
	public async Task SendMessage_ShouldCallSayTooManyCharacters_AndSendPrivateMessage_WhenOtherException()
	{
		// Arrange.
		_channelMock!.SendMessageAsync(EmbedArg.Is(MessageSeverity.Information, "msg"))
			   .Returns<Task<IDiscordMessage>>(_ => throw new Exception("Some other error"));

		// Act.
		IDiscordMessage? result = await _service!.SendMessage(_channelMock!, _memberMock!, "GuildName", "msg", MessageSeverity.Information);

		// Assert.
		Assert.IsNull(result);
		_loggerMock!.Received().Log(
			LogLevel.Error,
			Arg.Any<EventId>(),
			Arg.Is<object>(v => v!.ToString()!.Contains("Could not send message to channel")),
			Arg.Any<Exception>(),
			Arg.Any<Func<object, Exception?, string>>());
		await _channelMock.Received(1).SendMessageAsync(Arg.Is<IDiscordEmbed>(e => e.Description.Contains("te veel characters")));
		await _channelMock.DidNotReceive().SendMessageAsync(Arg.Is<IDiscordEmbed>(e => e.Description.Contains("De bot heeft onvoldoende rechten")));
		await _memberMock!.Received(1).SendMessageAsync("msg");
	}

	[TestMethod]
	public async Task SendPrivateMessage_ShouldReturnTrue_WhenNoException()
	{
		// Arrange.
		IDiscordMessage messageMock = Substitute.For<IDiscordMessage>();
		_memberMock!.SendMessageAsync("Test message").Returns(Task.FromResult(messageMock));

		// Act.
		IDiscordMessage? result = await _service!.SendPrivateMessage(_memberMock!, "TestGuild", "Test message");

		// Assert.
		Assert.IsNotNull(result);
		_loggerMock!.Received(0).Log(
			   LogLevel.Error,
			   Arg.Any<EventId>(),
			   Arg.Any<object>(),
			   Arg.Any<Exception>(),
			   Arg.Any<Func<object, Exception?, string>>()
		   );
	}

	[TestMethod]
	public async Task SendPrivateMessage_ShouldReturnFalse_AndLogError_WhenExceptionThrown()
	{
		// Arrange.
		_memberMock!.DisplayName.Returns("TestUser");
		_memberMock.SendMessageAsync("Test message")
				   .Returns<Task>(_ => throw new Exception("fail"));

		// Act.
		IDiscordMessage? result = await _service!.SendPrivateMessage(_memberMock!, "TestGuild", "Test message");

		// Assert.
		Assert.IsNull(result);
		_loggerMock!.Received().Log(
			LogLevel.Error,
			Arg.Any<EventId>(),
			Arg.Is<object>(v => v!.ToString()!.Contains("Could not send private message to member")),
			Arg.Any<Exception>(),
			Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task SaySomethingWentWrong_ShouldCallSendMessage_WithExpectedParameters()
	{
		// Arrange.
		string guildName = "TestGuild";

		// Create partial substitute so we can verify SendMessage was called
		MessageService serviceSub = Substitute.ForPartsOf<MessageService>(
			_discordClientMock!,
			_loggerMock!,
			_discordMessageUtilsMock!,
			_mapServiceMock!,
			_tankCardServiceMock!
		);

		// Stub SendMessage so it doesn't run the real implementation
		serviceSub.SendMessage(_channelMock!, _memberMock!, guildName, "**Er ging iets mis, probeer het opnieuw!**", MessageSeverity.Error)
				  .Returns(Task.FromResult<IDiscordMessage?>(null));

		// Act.
		await serviceSub.SaySomethingWentWrong(_channelMock!, _memberMock!, guildName);

		// Assert.
		await serviceSub.Received(1).SendMessage(
			_channelMock!,
			_memberMock!,
			guildName,
			"**Er ging iets mis, probeer het opnieuw!**", MessageSeverity.Error
		);
	}

	[TestMethod]
	public async Task SayTooManyCharacters_ShouldSendEmbed_WhenNoException()
	{
		// Arrange.
		_channelMock!.SendMessageAsync(Arg.Any<IDiscordEmbed>())
			   .Returns(Task.FromResult<IDiscordMessage>(null!));

		// Act.
		await _service!.SayTooManyCharacters(_channelMock!);

		// Assert.
		await _channelMock!.Received(1).SendMessageAsync(Arg.Any<IDiscordEmbed>());
		_loggerMock!.Received(0).Log(
			LogLevel.Error,
			Arg.Any<EventId>(),
			Arg.Any<object>(),
			Arg.Any<Exception>(),
			Arg.Any<Func<object, Exception?, string>>()
		);
	}

	[TestMethod]
	public async Task SayTooManyCharacters_ShouldLogError_WhenExceptionThrown()
	{
		// Arrange.
		_channelMock!.SendMessageAsync(Arg.Any<IDiscordEmbed>())
			   .Returns<Task<IDiscordMessage>>(_ => throw new Exception("fail"));
		_channelMock.Name.Returns("bot-test");

		// Act.
		await _service!.SayTooManyCharacters(_channelMock!);

		// Assert.
		_loggerMock!.Received(1).Log(
			LogLevel.Error,
			Arg.Any<EventId>(),
			Arg.Is<object>(v => v!.ToString()! == "Could not send the embedded message Onvoldoende rechten to channel bot-test."),
			Arg.Any<Exception>(),
			Arg.Any<Func<object, Exception?, string>>()
		);
	}

	[TestMethod]
	public async Task SayBotNotAuthorized_ShouldSendEmbed_WhenNoException()
	{
		// Arrange.
		_channelMock!.SendMessageAsync(null!, Arg.Any<IDiscordEmbed>())
			   .Returns(Task.FromResult<IDiscordMessage>(null!));

		// Act.
		await _service!.SayBotNotAuthorized(_channelMock!);

		// Assert.
		await _channelMock!.Received(1).SendMessageAsync(Arg.Any<IDiscordEmbed>());
		_loggerMock!.Received(0).Log(
			LogLevel.Error,
			Arg.Any<EventId>(),
			Arg.Any<object>(),
			Arg.Any<Exception>(),
			Arg.Any<Func<object, Exception?, string>>()
		);
	}

	[TestMethod]
	public async Task SayBotNotAuthorized_ShouldLogError_WhenExceptionThrown()
	{
		// Arrange.
		_channelMock!.SendMessageAsync(Arg.Any<IDiscordEmbed>())
			   .Returns<Task<IDiscordMessage>>(_ => throw new Exception("fail"));

		// Act.
		await _service!.SayBotNotAuthorized(_channelMock!);

		// Assert.
		_loggerMock!.Received(1).Log(
			LogLevel.Error,
			Arg.Any<EventId>(),
			Arg.Is<object>(v => v!.ToString()!.Contains("Could not send the embedded message")),
			Arg.Any<Exception>(),
			Arg.Any<Func<object, Exception?, string>>()
		);
	}

	[TestMethod]
	public async Task ConfirmCommandExecuting_ShouldAddInProgressReaction()
	{
		// Arrange.
		IDiscordMessage messageMock = Substitute.For<IDiscordMessage>();
		IDiscordEmoji inProgressEmoji = Substitute.For<IDiscordEmoji>();

		_discordMessageUtilsMock!
			.GetDiscordEmoji(Constants.IN_PROGRESS_REACTION)
			.Returns(inProgressEmoji);

		// Act.
		await _service!.ConfirmCommandExecuting(messageMock);

		// Assert.
		_discordMessageUtilsMock.Received(1).GetDiscordEmoji(Constants.IN_PROGRESS_REACTION);
		await messageMock.Received(1).CreateReactionAsync(inProgressEmoji);
	}

	[TestMethod]
	public async Task ConfirmCommandExecuted_ShouldRemoveInProgressAndAddCompletedReaction()
	{
		// Arrange.
		IDiscordMessage messageMock = Substitute.For<IDiscordMessage>();
		IDiscordEmoji inProgressEmoji = Substitute.For<IDiscordEmoji>();
		IDiscordEmoji completedEmoji = Substitute.For<IDiscordEmoji>();

		_discordMessageUtilsMock!
			.GetDiscordEmoji(Constants.IN_PROGRESS_REACTION)
			.Returns(inProgressEmoji);
		_discordMessageUtilsMock!
			.GetDiscordEmoji(Constants.ACTION_COMPLETED_REACTION)
			.Returns(completedEmoji);

		// Act.
		await _service!.ConfirmCommandExecuted(messageMock);

		// Assert.
		_discordMessageUtilsMock.Received(1).GetDiscordEmoji(Constants.IN_PROGRESS_REACTION);
		_discordMessageUtilsMock.Received(1).GetDiscordEmoji(Constants.ACTION_COMPLETED_REACTION);
		await messageMock.Received(1).DeleteReactionsEmojiAsync(inProgressEmoji);
		await messageMock.Received(1).CreateReactionAsync(completedEmoji);
	}

	[TestMethod]
	public async Task ConfirmCommandFailed_ShouldRemoveInProgressAndAddErrorReaction()
	{
		// Arrange.
		IDiscordMessage messageMock = Substitute.For<IDiscordMessage>();
		IDiscordEmoji inProgressEmoji = Substitute.For<IDiscordEmoji>();
		IDiscordEmoji errorEmoji = Substitute.For<IDiscordEmoji>();
		_discordMessageUtilsMock!.GetDiscordEmoji(Constants.IN_PROGRESS_REACTION).Returns(inProgressEmoji);
		_discordMessageUtilsMock.GetDiscordEmoji(Constants.ERROR_REACTION).Returns(errorEmoji);

		// Act.
		await _service!.ConfirmCommandFailed(messageMock);

		// Assert.
		await messageMock.Received(1).DeleteReactionsEmojiAsync(inProgressEmoji);
		await messageMock.Received(1).CreateReactionAsync(errorEmoji);
	}

	[TestMethod]
	public async Task SayTheUserIsNotAllowed_ShouldSendEmbed_WhenNoException()
	{
		// Arrange.
		IDiscordMessage messageMock = Substitute.For<IDiscordMessage>();
		_channelMock!.SendMessageAsync(Arg.Any<IDiscordEmbed>())
			   .Returns(Task.FromResult(messageMock));

		// Act.
		await _service!.SayTheUserIsNotAllowed(_channelMock!);

		// Assert.
		await _channelMock!.Received(1).SendMessageAsync(Arg.Any<IDiscordEmbed>());
		_loggerMock!.Received(0).Log(
			LogLevel.Error,
			Arg.Any<EventId>(),
			Arg.Any<object>(),
			Arg.Any<Exception>(),
			Arg.Any<Func<object, Exception?, string>>()
		);
	}

	[TestMethod]
	public async Task SayTheUserIsNotAllowed_ShouldLogError_WhenExceptionThrown()
	{
		// Arrange.
		_channelMock!.SendMessageAsync(Arg.Any<IDiscordEmbed>())
			   .Returns<Task<IDiscordMessage>>(_ => throw new Exception("fail"));

		// Act.
		await _service!.SayTheUserIsNotAllowed(_channelMock!);

		// Assert.
		_loggerMock!.Received(1).Log(
			LogLevel.Error,
			Arg.Any<EventId>(),
			Arg.Is<object>(v => v!.ToString()!.Contains("Could not send the embedded message")),
			Arg.Any<Exception>(),
			Arg.Any<Func<object, Exception?, string>>()
		);
	}

	[TestMethod]
	public async Task SayNoResults_ShouldSendEmbed_WhenNoException()
	{
		// Arrange.
		IDiscordMessage messageMock = Substitute.For<IDiscordMessage>();
		_channelMock!.SendMessageAsync(Arg.Any<IDiscordEmbed>())
			   .Returns(Task.FromResult(messageMock));

		// Act.
		await _service!.SayNoResults(_channelMock!, "Test_description");

		// Assert.
		await _channelMock!.Received(1).SendMessageAsync(Arg.Any<IDiscordEmbed>());
		_loggerMock!.Received(0).Log(
			LogLevel.Error,
			Arg.Any<EventId>(),
			Arg.Any<object>(),
			Arg.Any<Exception>(),
			Arg.Any<Func<object, Exception?, string>>()
		);
	}

	[TestMethod]
	public async Task SayNoResults_ShouldLogError_WhenExceptionThrown()
	{
		// Arrange.
		_channelMock!.SendMessageAsync(Arg.Any<IDiscordEmbed>())
			   .Returns<Task<IDiscordMessage>>(_ => throw new Exception("fail"));

		// Act.
		await _service!.SayNoResults(_channelMock!, "Test_description");

		// Assert.
		_loggerMock!.Received(1).Log(
			LogLevel.Error,
			Arg.Any<EventId>(),
			Arg.Is<object>(v => v!.ToString()!.Contains("Could not send the embedded message")),
			Arg.Any<Exception>(),
			Arg.Any<Func<object, Exception?, string>>()
		);
	}

	[TestMethod]
	public async Task SayMultipleResults_ShouldReturnMessage_WhenNoException()
	{
		// Arrange.
		IDiscordMessage messageMock = Substitute.For<IDiscordMessage>();
		_channelMock!.SendMessageAsync(Arg.Any<IDiscordEmbed>())
			   .Returns(Task.FromResult(messageMock));

		// Act.
		IDiscordMessage? result = await _service!.SayMultipleResults(_channelMock!, "Test description");

		// Assert.
		Assert.AreSame(messageMock, result);
		await _channelMock!.Received(1).SendMessageAsync(Arg.Any<IDiscordEmbed>());
		_loggerMock!.Received(0).Log(
			LogLevel.Error,
			Arg.Any<EventId>(),
			Arg.Any<object>(),
			Arg.Any<Exception>(),
			Arg.Any<Func<object, Exception?, string>>()
		);
	}

	[TestMethod]
	public async Task SayMultipleResults_ShouldLogErrorAndReturnNull_WhenExceptionThrown()
	{
		// Arrange.
		_channelMock!.SendMessageAsync(Arg.Any<IDiscordEmbed>())
			   .Returns<Task<IDiscordMessage>>(_ => throw new Exception("fail"));

		// Act.
		IDiscordMessage? result = await _service!.SayMultipleResults(_channelMock!, "Test description");

		// Assert.
		Assert.IsNull(result);
		_loggerMock!.Received(1).Log(
			LogLevel.Error,
			Arg.Any<EventId>(),
			Arg.Is<object>(v => v!.ToString()!.Contains("Could not send the embedded message")),
			Arg.Any<Exception>(),
			Arg.Any<Func<object, Exception?, string>>()
		);
	}

	[TestMethod]
	[DataRow("", "**De battle mag niet in dit type room gespeeld zijn!**")]
	[DataRow("Training", "**De battle mag niet in een Training room gespeeld zijn!**")]
	public async Task SayCannotBePlayedAt_TellsTheChannelWhichRoomIsNotAllowed(string roomType, string expectedMessage)
	{
		// Arrange.
		IDiscordMessage messageMock = Substitute.For<IDiscordMessage>();
		_channelMock!.SendMessageAsync(EmbedArg.Is(MessageSeverity.Warning, expectedMessage)).Returns(Task.FromResult(messageMock));

		// Act.
		IDiscordMessage? result = await _service!.SayCannotBePlayedAt(_channelMock!, _memberMock!, "TestGuild", roomType);

		// Assert.
		Assert.AreSame(messageMock, result);
		await _memberMock!.DidNotReceiveWithAnyArgs().SendMessageAsync(default!);
	}

	[TestMethod]
	public async Task SaySomethingWentWrong_WithText_SendsTheTextInTheGivenSeverity_AndReturnsTheMessage()
	{
		// Arrange.
		IDiscordMessage messageMock = Substitute.For<IDiscordMessage>();
		_channelMock!.SendMessageAsync(EmbedArg.Is(MessageSeverity.Error, "Test text")).Returns(Task.FromResult(messageMock));

		// Act.
		IDiscordMessage? result = await _service!.SaySomethingWentWrong(_channelMock!, _memberMock!, "TestGuild", "Test text", MessageSeverity.Error);

		// Assert.
		Assert.AreSame(messageMock, result);
	}

	[TestMethod]
	public async Task SayWrongAttachments_ShouldCallSendMessage_WithExpectedParameters_AndReturnResult()
	{
		// Arrange.
		IDiscordMessage messageMock = Substitute.For<IDiscordMessage>();

		// Create partial substitute so we can verify SendMessage was called
		MessageService serviceSub = Substitute.ForPartsOf<MessageService>(
			_discordClientMock!,
			_loggerMock!,
			_discordMessageUtilsMock!,
			_mapServiceMock!,
			_tankCardServiceMock!
		);

		// Stub SendMessage to return our expected message
		serviceSub.SendMessage(_channelMock!, _memberMock!, "TestGuild", "**Geen bruikbare documenten in de bijlage gevonden!**", MessageSeverity.Warning)
				  .Returns(Task.FromResult<IDiscordMessage?>(messageMock));

		// Act.
		await serviceSub.SayWrongAttachments(_channelMock!, _memberMock!, "TestGuild");

		// Assert.
		await serviceSub.Received(1).SendMessage(
			_channelMock!,
			_memberMock!,
			"TestGuild",
			"**Geen bruikbare documenten in de bijlage gevonden!**", MessageSeverity.Warning
		);
	}

	[TestMethod]
	public async Task SayNoAttachments_ShouldCallSendMessage_WithExpectedParameters_AndReturnResult()
	{
		// Arrange.
		IDiscordMessage messageMock = Substitute.For<IDiscordMessage>();

		// Create partial substitute so we can verify SendMessage was called
		MessageService serviceSub = Substitute.ForPartsOf<MessageService>(
			_discordClientMock!,
			_loggerMock!,
			_discordMessageUtilsMock!,
			_mapServiceMock!,
			_tankCardServiceMock!
		);

		// Stub SendMessage to return our expected message
		serviceSub.SendMessage(_channelMock!, _memberMock!, "TestGuild", "**Geen documenten in de bijlage gevonden!**", MessageSeverity.Warning)
				  .Returns(Task.FromResult<IDiscordMessage?>(messageMock));

		// Act.
		await serviceSub.SayNoAttachments(_channelMock!, _memberMock!, "TestGuild");

		// Assert.
		await serviceSub.Received(1).SendMessage(
			_channelMock!,
			_memberMock!,
			"TestGuild",
			"**Geen documenten in de bijlage gevonden!**", MessageSeverity.Warning
		);
	}

	[TestMethod]
	public async Task SayNoResponse_ShouldCallSendMessage_WithExpectedParameters_AndReturnResult()
	{
		// Arrange.
		IDiscordMessage messageMock = Substitute.For<IDiscordMessage>();

		MessageService serviceSub = Substitute.ForPartsOf<MessageService>(
			_discordClientMock!,
			_loggerMock!,
			_discordMessageUtilsMock!,
			_mapServiceMock!,
			_tankCardServiceMock!
		);

		serviceSub.SendMessage(_channelMock!, _memberMock!, "TestGuild", "`Time-out: Geen antwoord.`", MessageSeverity.Warning)
				  .Returns(Task.FromResult<IDiscordMessage?>(messageMock));

		// Act.
		await serviceSub.SayNoResponse(_channelMock!, _memberMock!, "TestGuild");

		// Assert.
		await serviceSub.Received(1).SendMessage(
			_channelMock!,
			_memberMock!,
			"TestGuild",
			"`Time-out: Geen antwoord.`", MessageSeverity.Warning
		);
	}

	[TestMethod]
	public async Task SayMustBeNumber_ShouldSendMessage_WithExpectedParameters()
	{
		// Arrange.
		IDiscordMessage messageMock = Substitute.For<IDiscordMessage>();
		_channelMock!.SendMessageAsync(EmbedArg.Is(MessageSeverity.Warning, "**Je moest een cijfer geven!**"))
					 .Returns(Task.FromResult(messageMock));

		// Act.
		await _service!.SayMustBeNumber(_channelMock!);

		// Assert.
		await _channelMock!.Received(1).SendMessageAsync(EmbedArg.Is(MessageSeverity.Warning, "**Je moest een cijfer geven!**"));
	}

	[TestMethod]
	public async Task SayNumberTooSmall_ShouldSendMessage_WithExpectedParameters()
	{
		// Arrange.
		IDiscordMessage messageMock = Substitute.For<IDiscordMessage>();
		_channelMock!.SendMessageAsync(EmbedArg.Is(MessageSeverity.Warning, "**Dat cijfer was te klein!**"))
					 .Returns(Task.FromResult(messageMock));

		// Act.
		await _service!.SayNumberTooSmall(_channelMock!);

		// Assert.
		await _channelMock!.Received(1).SendMessageAsync(EmbedArg.Is(MessageSeverity.Warning, "**Dat cijfer was te klein!**"));
	}

	[TestMethod]
	public async Task SayNumberTooBig_ShouldSendMessage_WithExpectedParameters()
	{
		// Arrange.
		IDiscordMessage messageMock = Substitute.For<IDiscordMessage>();
		_channelMock!.SendMessageAsync(EmbedArg.Is(MessageSeverity.Warning, "**Dat cijfer was te groot!**"))
					 .Returns(Task.FromResult(messageMock));

		// Act.
		await _service!.SayNumberTooBig(_channelMock!);

		// Assert.
		await _channelMock!.Received(1).SendMessageAsync(EmbedArg.Is(MessageSeverity.Warning, "**Dat cijfer was te groot!**"));
	}

	[TestMethod]
	public async Task SayBeMoreSpecific_ShouldCallCreateEmbed_WithExpectedParameters()
	{
		// Arrange.
		EmbedOptions options = new()
		{
			Title = "Wees specifieker",
			Description = "Er waren te veel resultaten, probeer iets specifieker te zijn!"
		};

		MessageService serviceSub = Substitute.ForPartsOf<MessageService>(
			_discordClientMock!,
			_loggerMock!,
			_discordMessageUtilsMock!,
			_mapServiceMock!,
			_tankCardServiceMock!
		);

		// Stub CreateEmbed so it doesn't run the real implementation
		IDiscordMessage messageMock = Substitute.For<IDiscordMessage>();
		serviceSub.CreateEmbed(_channelMock!, Arg.Any<EmbedOptions>())
				  .Returns(Task.FromResult(messageMock));

		// Act.
		await serviceSub.SayBeMoreSpecific(_channelMock!);

		// Assert.
		await serviceSub.Received(1).CreateEmbed(
			_channelMock!,
			Arg.Is<EmbedOptions>(opts =>
				opts!.Title == options.Title &&
				opts.Description == options.Description &&
				opts.Severity == MessageSeverity.Warning
			)
		);
	}

	[TestMethod]
	[DataRow("SayReplayNotWorthy", "TestMap", "http://image.url/", true, DisplayName = "NotWorthy - RespondAsync with thumbnail")]
	[DataRow("SayReplayIsWorthy", "OtherMap", null, false, DisplayName = "IsWorthy - RespondAsync no map match")]
	[DataRow("SayReplayIsWorthy", "TestMap", null, false, DisplayName = "IsWorthy - RespondAsync no thumbnail (empty name)")]
	public async Task SayReplay_Wrappers_ShouldBehaveAsExpected(string methodName, string battleMapName, string? mapUrl, bool expectThumbnail)
	{
		// Arrange.
		int mapId = 23;
		WotInspectorBattle battle = new()
		{
			MapId = mapId
		};

		// If we don't expect a thumbnail, simulate empty name in map list
		string mapNameForList = expectThumbnail ? battleMapName : string.Empty;
		Dictionary<string, MapInfo> maps = [];
		maps.Add(mapId.ToString(), new MapInfo() { Id = mapId, Name = mapNameForList, ImageUrl = mapUrl });

		_mapServiceMock!.GetAllMaps()
			.Returns(Task.FromResult(maps));

		IDiscordMessage expectedMessage = Substitute.For<IDiscordMessage>();
		static void AssertThumbnail(object embedObj, bool shouldHaveThumbnail, string? expectedUrl)
		{
			DiscordEmbedWrapper wrapper = (DiscordEmbedWrapper) embedObj;
			if (shouldHaveThumbnail)
			{
				Assert.AreEqual(expectedUrl, wrapper.Thumbnail.Url.ToString());
			}
			else if (wrapper.Thumbnail != null)
			{
				Assert.Fail("Expected no thumbnail to be set.");
			}
		}

		IDiscordMessage lastCreated = Substitute.For<IDiscordMessage>();

		lastCreated.RespondAsync(Arg.Do<IDiscordEmbed>(embed => AssertThumbnail(embed, expectThumbnail, mapUrl)))
									.Returns(Task.FromResult(expectedMessage));

		// Act.
		IDiscordMessage result = methodName switch
		{
			"SayReplayNotWorthy" => await _service!.SayReplayNotWorthy(_channelMock!, battle, "Extra", lastCreated),
			"SayReplayIsWorthy" => await _service!.SayReplayIsWorthy(_channelMock!, battle, "Extra", 1, "Leo", lastCreated),
			_ => throw new ArgumentException("Unknown method name")
		};

		// Assert.
		Assert.AreSame(expectedMessage, result);
	}

	[TestMethod]
	public async Task SayReplayIsWorthy_StartsWithThePositionAndTheTank()
	{
		// Arrange.
		_mapServiceMock!.GetAllMaps().Returns(Task.FromResult(new Dictionary<string, MapInfo>()));
		IDiscordMessage lastCreated = Substitute.For<IDiscordMessage>();
		IDiscordEmbed? sent = null;
		lastCreated.RespondAsync(Arg.Do<IDiscordEmbed>(embed => sent = embed)).Returns(Task.FromResult(Substitute.For<IDiscordMessage>()));

		// Act.
		await _service!.SayReplayIsWorthy(_channelMock!, new WotInspectorBattle(), "Damage: 4090", 2, "Leo", lastCreated);

		// Assert.
		Assert.IsNotNull(sent);
		Assert.AreEqual("Hoera! :trophy:", sent.Title);
		Assert.AreEqual("Je replay staat op **plaats 2** in de Hall Of Fame van de Leo!\n\nDamage: 4090", sent.Description);
	}

	[TestMethod]
	[DataRow(true, DisplayName = "Worthy")]
	[DataRow(false, DisplayName = "Not worthy")]
	public async Task SayReplay_ShowsTheTankPictureAndKeepsTheMapPicture_WhenBothAreKnown(bool worthy)
	{
		// Arrange.
		WotInspectorBattle battle = new() { MapId = 23, VehicleDescr = 1841 };
		_mapServiceMock!.GetAllMaps().Returns(new Dictionary<string, MapInfo> { ["23"] = new() { Id = 23, Name = "Mines", ImageUrl = "https://map.example/mines.jpg" } });
		_tankCardServiceMock!.GetImageUrl(1841).Returns("https://tank.example/1841.webp");
		IDiscordMessage upload = Substitute.For<IDiscordMessage>();
		IDiscordEmbed? sent = null;
		upload.RespondAsync(Arg.Do<IDiscordEmbed>(embed => sent = embed)).Returns(Substitute.For<IDiscordMessage>());

		// Act.
		_ = worthy
			? await _service!.SayReplayIsWorthy(_channelMock!, battle, "Extra", 1, "WZ-120", upload)
			: await _service!.SayReplayNotWorthy(_channelMock!, battle, "Extra", upload);

		// Assert.
		Assert.IsNotNull(sent);
		Assert.AreEqual("https://map.example/mines.jpg", sent.Thumbnail?.Url?.ToString());
		Assert.AreEqual("https://tank.example/1841.webp", sent.Inner.Image?.Url?.ToString());
	}

	[TestMethod]
	[DataRow("https://tank.example/1841.webp", DisplayName = "Known picture")]
	[DataRow("", DisplayName = "No picture")]
	public async Task CreateEmbed_ShowsTheTankPicture_WhenItIsKnown(string imageUrl)
	{
		// Arrange.
		_tankCardServiceMock!.GetImageUrl(1841).Returns(imageUrl);
		EmbedOptions options = new() { Title = "Resultaat", Description = "Description", Thumbnail = "https://map.example/mines.jpg", TankId = 1841 };
		IDiscordEmbed? sent = null;
		_discordClientMock!.SendMessageAsync(_channelMock!, options.Content, Arg.Do<IDiscordEmbed>(embed => sent = embed)).Returns(Substitute.For<IDiscordMessage>());

		// Act.
		await _service!.CreateEmbed(_channelMock!, options);

		// Assert.
		Assert.IsNotNull(sent);
		Assert.AreEqual("https://map.example/mines.jpg", sent.Thumbnail?.Url?.ToString());
		Assert.AreEqual(imageUrl, sent.Inner.Image?.Url?.ToString() ?? string.Empty);
	}

	[TestMethod]
	public async Task CreateEmbed_ShouldBuildEmbedAndSendViaRespondAsync_WhenIsForReplay()
	{
		// Arrange.
		IDiscordMessage expectedMessage = Substitute.For<IDiscordMessage>();
		IDiscordMessage lastCreated = Substitute.For<IDiscordMessage>();

		IDiscordEmoji emoji = Substitute.For<IDiscordEmoji>();

		EmbedOptions options = new()
		{
			Title = "MyTitle",
			Description = "MyDescription",
			Thumbnail = "http://thumb.url/",
			Author = new DiscordEmbedBuilder.EmbedAuthor { Name = "AuthorName" },
			ImageUrl = "http://image.url/",
			Fields = [new EmbedField { Name = "Field1", Value = "Value1", Inline = false }],
			Footer = "Footer text",
			IsForReplay = true,
			Content = "Some content",
			Emojis = [emoji]
		};

		lastCreated.RespondAsync(options.Content, Arg.Do<IDiscordEmbed>(embed =>
		{
			DiscordEmbedWrapper wrapper = (DiscordEmbedWrapper) embed;
			Assert.AreEqual("MyTitle", wrapper.Title);
			Assert.AreEqual(MessageStyle.InformationColor.Value, wrapper.Inner.Color.Value.Value);
			Assert.AreEqual("MyDescription", wrapper.Description);
			Assert.AreEqual("http://thumb.url/", wrapper.Thumbnail.Url.ToString());
			Assert.AreEqual("http://image.url/", wrapper.Image.Url.ToString());
			Assert.AreEqual("Footer text", wrapper.Footer.Text);
		}))
		.Returns(Task.FromResult(expectedMessage));

		// Act.
		IDiscordMessage result = await _service!.CreateEmbed(_channelMock!, options, lastCreated);

		// Assert.
		Assert.AreSame(expectedMessage, result);
		await lastCreated.Received(1).RespondAsync(options.Content, Arg.Any<IDiscordEmbed>());
		await expectedMessage.Received(1).CreateReactionAsync(emoji);
	}

	[TestMethod]
	public async Task CreateEmbed_ShouldSendViaDiscordClient_WhenNotForReplay()
	{
		// Arrange.
		IDiscordMessage expectedMessage = Substitute.For<IDiscordMessage>();

		EmbedOptions options = new()
		{
			Title = "Title",
			Description = "Description",
			IsForReplay = false,
			Content = "Content"
		};

		_discordClientMock!.SendMessageAsync(_channelMock!, options.Content, Arg.Any<IDiscordEmbed>())
						   .Returns(Task.FromResult(expectedMessage));

		// Act.
		IDiscordMessage result = await _service!.CreateEmbed(_channelMock!, options);

		// Assert.
		Assert.AreSame(expectedMessage, result);
		await _discordClientMock!.Received(1).SendMessageAsync(_channelMock!, options.Content, Arg.Any<IDiscordEmbed>());
	}

	[TestMethod]
	public async Task CreateEmbed_ShouldNotAddThumbnailOrFooter_WhenEmpty()
	{
		// Arrange
		IDiscordMessage expectedMessage = Substitute.For<IDiscordMessage>();
		IDiscordEmbed? capturedEmbed = null;

		EmbedOptions options = new()
		{
			Title = "Title",
			Description = "Description",
			Thumbnail = "",
			Footer = "",
			IsForReplay = false,
			Content = "Content"
		};

		_discordClientMock!
			.SendMessageAsync(
				_channelMock!,
				options.Content,
				Arg.Do<IDiscordEmbed>(embed => capturedEmbed = embed)
			)
			.Returns(Task.FromResult(expectedMessage));

		// Act
		IDiscordMessage result = await _service!.CreateEmbed(_channelMock!, options);

		// Assert
		Assert.AreSame(expectedMessage, result);

		// Now inspect the captured embed
		Assert.IsNotNull(capturedEmbed, "Embed should have been passed to SendMessageAsync.");
		DiscordEmbedWrapper wrapper = (DiscordEmbedWrapper) capturedEmbed!;

		if (wrapper.Thumbnail != null)
		{
			Assert.Fail("Expected no thumbnail to be set.");
		}

		if (wrapper.Footer != null)
		{
			Assert.Fail("Expected no footer to be set.");
		}
	}

	[TestMethod]
	public async Task CreateEmbed_ShouldOnlyAddFieldsWithNonEmptyValue()
	{
		// Arrange.
		IDiscordMessage expectedMessage = Substitute.For<IDiscordMessage>();

		EmbedOptions options = new()
		{
			Title = "Title",
			Description = "Description",
			Fields =
			[
				new() { Name = "Field1", Value = "Value1", Inline = false },
				new() { Name = "Field2", Value = "", Inline = true }
			],
			IsForReplay = false,
			Content = "Content"
		};

		_discordClientMock!.SendMessageAsync(_channelMock!, options.Content, Arg.Do<IDiscordEmbed>(embed =>
		{
			DiscordEmbedWrapper wrapper = (DiscordEmbedWrapper) embed;
			Assert.HasCount(1, wrapper.Fields); // Only one field added
			Assert.AreEqual("Field1", wrapper.Fields[0].Name);
		}))
		.Returns(Task.FromResult(expectedMessage));

		// Act.
		IDiscordMessage result = await _service!.CreateEmbed(_channelMock!, options);

		// Assert.
		Assert.AreSame(expectedMessage, result);
	}

	[TestMethod]
	public async Task WaitForReply_ExplainsHowToAnswer_BelowTheList()
	{
		// Arrange.
		IDiscordInteractivityExtension interactivity = Substitute.For<IDiscordInteractivityExtension>();
		IDiscordInteractivityResult<IDiscordMessage> result = Substitute.For<IDiscordInteractivityResult<IDiscordMessage>>();
		result.TimedOut.Returns(true);
		interactivity.WaitForMessageAsync(Arg.Any<Func<IDiscordMessage, bool>>()).Returns(Task.FromResult(result));
		_discordClientMock!.GetInteractivity().Returns(interactivity);

		// Act.
		await _service!.WaitForReply(_channelMock!, _userMock!, "1. Player1\n", Names(1));

		// Assert.
		await _channelMock!.Received(1).SendMessageAsync(Arg.Is<IDiscordEmbed>(embed => embed.Description.EndsWith("Typ het nummer of de naam uit de lijst.")));
	}

	[TestMethod]
	[DataRow(10UL, 20UL, true)]
	[DataRow(11UL, 20UL, false)]
	[DataRow(10UL, 21UL, false)]
	public async Task WaitForReply_WaitsForAMessageOfTheUserInTheChannel_ComparedById(ulong channelId, ulong authorId, bool expected)
	{
		// Arrange.
		_channelMock!.Id.Returns(10UL);
		_userMock!.Id.Returns(20UL);
		IDiscordChannel messageChannel = Substitute.For<IDiscordChannel>();
		messageChannel.Id.Returns(channelId);
		IDiscordUser messageAuthor = Substitute.For<IDiscordUser>();
		messageAuthor.Id.Returns(authorId);
		IDiscordMessage reply = Substitute.For<IDiscordMessage>();
		reply.Channel.Returns(messageChannel);
		reply.Author.Returns(messageAuthor);
		Func<IDiscordMessage, bool>? predicate = null;
		IDiscordInteractivityExtension interactivity = Substitute.For<IDiscordInteractivityExtension>();
		IDiscordInteractivityResult<IDiscordMessage> result = Substitute.For<IDiscordInteractivityResult<IDiscordMessage>>();
		result.TimedOut.Returns(true);
		interactivity.WaitForMessageAsync(Arg.Do<Func<IDiscordMessage, bool>>(value => predicate = value)).Returns(Task.FromResult(result));
		_discordClientMock!.GetInteractivity().Returns(interactivity);

		// Act.
		await _service!.WaitForReply(_channelMock, _userMock, "desc", Names(2));

		// Assert.
		Assert.IsNotNull(predicate);
		Assert.AreEqual(expected, predicate(reply));
	}

	[TestMethod]
	[DataRow("2", 5, 1, false, false, false, DisplayName = "Valid number in range")]
	[DataRow("99", 5, -1, true, false, false, DisplayName = "Number too big")]
	[DataRow("0", 5, -1, false, true, false, DisplayName = "Number too small")]
	[DataRow(" 3 ", 5, 2, false, false, false, DisplayName = "Valid number with spaces")]
	[DataRow("player4", 5, 3, false, false, false, DisplayName = "Name from the list, ignoring case")]
	[DataRow("abc", 5, -1, false, false, true, DisplayName = "Neither a number nor a name from the list")]
	public async Task WaitForReply_ShouldHandleMessageInputScenarios(
		string input,
		int count,
		int expectedResult,
		bool expectTooBig,
		bool expectTooSmall,
		bool expectNotInList)
	{
		// Arrange.
		IDiscordMessage message = Substitute.For<IDiscordMessage>();
		message.Content.Returns(input);

		// Create partial substitute so we can verify calls to public methods
		MessageService serviceSub = Substitute.ForPartsOf<MessageService>(
			_discordClientMock!,
			_loggerMock!,
			_discordMessageUtilsMock!,
			_mapServiceMock!,
			_tankCardServiceMock!
		);

		IDiscordInteractivityResult<IDiscordMessage> result = Substitute.For<IDiscordInteractivityResult<IDiscordMessage>>();
		result.TimedOut.Returns(false);
		result.Result.Returns(message);

		IDiscordInteractivityExtension interactivity = Substitute.For<IDiscordInteractivityExtension>();
		interactivity.WaitForMessageAsync(Arg.Any<Func<IDiscordMessage, bool>>())
					 .Returns(Task.FromResult(result));

		_discordClientMock!.GetInteractivity().Returns(interactivity);

		serviceSub.WhenForAnyArgs(s => s.SayMultipleResults(default!, default!))
				 .DoNotCallBase();
		serviceSub.SayMultipleResults(_channelMock!, "desc").Returns(Task.FromResult<IDiscordMessage?>(null));

		serviceSub.WhenForAnyArgs(s => s.SayNumberTooBig(default!)).DoNotCallBase();
		serviceSub.WhenForAnyArgs(s => s.SayNumberTooSmall(default!)).DoNotCallBase();

		// Act.
		int resultIndex = await serviceSub.WaitForReply(_channelMock!, _userMock!, "desc", Names(count));

		// Assert.
		Assert.AreEqual(expectedResult, resultIndex);

		if (expectTooBig)
		{
			await serviceSub.Received(1).SayNumberTooBig(_channelMock!);
		}
		else
		{
			await serviceSub.Received(0).SayNumberTooBig(_channelMock!);
		}

		if (expectTooSmall)
		{
			await serviceSub.Received(1).SayNumberTooSmall(_channelMock!);
		}
		else
		{
			await serviceSub.Received(0).SayNumberTooSmall(_channelMock!);
		}

		await _channelMock!.Received(expectNotInList ? 1 : 0).SendMessageAsync(EmbedArg.Is(MessageSeverity.Warning, "**Dat staat niet in de lijst!** " + MessageService.ChooseFromListInstruction));
	}

	[TestMethod]
	[DataRow(true, new[] { 1 }, 5, 0, null, false, DisplayName = "Valid emoji reaction")]
	[DataRow(true, new[] { 10 }, 5, -1, "**Dat was geen van de optionele emoji's!**", false, DisplayName = "Invalid emoji index")]
	[DataRow(true, new[] { 1, 2 }, 5, -1, "**Je mocht maar 1 reactie geven!**", false, DisplayName = "Multiple emoji reactions")]
	[DataRow(true, new int[0], 5, -1, null, true, DisplayName = "No emoji reactions")]
	[DataRow(false, null, 5, -1, null, true, DisplayName = "No original message")]
	public async Task WaitForReply_ShouldHandleEmojiTimeoutScenarios(
		bool hasMessage,
		int[]? emojiIndices,
		int count,
		int expectedResult,
		string? expectedText,
		bool expectSayNoResponse)
	{
		// Arrange.
		IDiscordMessage? discMessage = hasMessage ? Substitute.For<IDiscordMessage>() : null;

		IDiscordInteractivityResult<IDiscordMessage> result = Substitute.For<IDiscordInteractivityResult<IDiscordMessage>>();
		result.TimedOut.Returns(true);

		IDiscordInteractivityExtension interactivity = Substitute.For<IDiscordInteractivityExtension>();
		interactivity.WaitForMessageAsync(Arg.Any<Func<IDiscordMessage, bool>>())
					 .Returns(Task.FromResult(result));

		_discordClientMock!.GetInteractivity().Returns(interactivity);

		// Create partial substitute so we can verify calls to public methods
		MessageService serviceSub = Substitute.ForPartsOf<MessageService>(
			_discordClientMock!,
			_loggerMock!,
			_discordMessageUtilsMock!,
			_mapServiceMock!,
			_tankCardServiceMock!
		);

		if (discMessage != null && emojiIndices != null)
		{
			List<IDiscordEmoji> emojis = [];
			foreach (int i in emojiIndices)
			{
				string emojiName = Emoj.GetName(i);
				IDiscordEmoji emoji = Substitute.For<IDiscordEmoji>();
				emoji.Name.Returns(emojiName);

				_discordMessageUtilsMock!.GetDiscordEmoji(emojiName).Returns(emoji);
				_discordMessageUtilsMock.GetEmojiAsString(emojiName).Returns(emojiName);

				discMessage.GetReactionsAsync(emoji)
						   .Returns(Task.FromResult<IReadOnlyList<IDiscordUser>>([_userMock!]));

				emojis.Add(emoji);
			}
		}

		if (expectedText != null)
		{
			IDiscordMessage message = Substitute.For<IDiscordMessage>();
			_channelMock!.SendMessageAsync(EmbedArg.Is(MessageSeverity.Warning, expectedText)).Returns(Task.FromResult(message));
		}

		serviceSub.SayMultipleResults(_channelMock!, "desc").ReturnsForAnyArgs(Task.FromResult(discMessage));
		serviceSub.WhenForAnyArgs(s => s.SayNoResponse(default!)).DoNotCallBase();

		// Act.
		int resultIndex = await serviceSub.WaitForReply(_channelMock!, _userMock!, "desc", Names(count));

		// Assert.
		Assert.AreEqual(expectedResult, resultIndex);

		if (expectedText != null)
		{
			await _channelMock!.Received(1).SendMessageAsync(EmbedArg.Is(MessageSeverity.Warning, expectedText));
		}

		if (expectSayNoResponse)
		{
			await serviceSub.Received(1).SayNoResponse(_channelMock!);
		}
		else
		{
			await serviceSub.Received(0).SayNoResponse(_channelMock!);
		}
	}

	private static List<string> Names(int count)
	{
		return [.. Enumerable.Range(1, count).Select(i => "Player" + i)];
	}
}
