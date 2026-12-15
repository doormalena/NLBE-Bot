namespace NLBE_Bot.Tests.EventHandlers;

using DSharpPlus.AsyncEvents;
using DSharpPlus.CommandsNext;
using DSharpPlus.CommandsNext.Exceptions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NLBE_Bot.Commands;
using NLBE_Bot.Configuration;
using NLBE_Bot.EventHandlers;
using NLBE_Bot.Interfaces;
using NSubstitute;
using System;
using System.Threading.Tasks;

[TestClass]
public class CommandEventHandlerTests
{
	private IOptions<BotOptions>? _optionsMock;
	private ILogger<CommandEventHandler>? _loggerMock;
	private IDiscordMessageUtils? _discordMessageUtilsMock;
	private IMessageService? _messageServiceMock;
	private CommandEventHandler? _handler;

	[TestInitialize]
	public void Setup()
	{
		_optionsMock = Substitute.For<IOptions<BotOptions>>();
		_optionsMock.Value.Returns(new BotOptions()
		{
			ServerId = 1000000
		});
		_loggerMock = Substitute.For<ILogger<CommandEventHandler>>();
		_discordMessageUtilsMock = Substitute.For<IDiscordMessageUtils>();
		_messageServiceMock = Substitute.For<IMessageService>();
		_handler = new CommandEventHandler(_loggerMock, _discordMessageUtilsMock, _messageServiceMock, _optionsMock);
	}

	[TestMethod]
	public void Register_RegistersAllHandlersAndEvents()
	{
		// Arrange.
		ICommandsNextExtension commandsNextExtension = Substitute.For<ICommandsNextExtension>();

		// Act.
		_handler!.Register(commandsNextExtension);

		// Assert.
		commandsNextExtension.Received(1).CommandExecuted += Arg.Any<AsyncEventHandler<CommandsNextExtension, CommandExecutionEventArgs>>();
		commandsNextExtension.Received(1).CommandErrored += Arg.Any<AsyncEventHandler<CommandsNextExtension, CommandErrorEventArgs>>();
	}

	[TestMethod]
	public async Task HandleCommandExecuted_LogsCommandName()
	{
		// Arrange.
		IDiscordCommand commandInfoMock = Substitute.For<IDiscordCommand>();
		commandInfoMock.Name.Returns("testcmd");

		// Act.
		await _handler!.HandleCommandExecuted(commandInfoMock);

		// Assert.
		_loggerMock!.Received().Log(
			LogLevel.Debug,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains("testcmd")),
			null,
			Arg.Any<Func<object, Exception?, string>>()
		);
	}

	[TestMethod]
	public async Task HandleCommandErrored_IgnoresIfNotInAllowedGuilds()
	{
		// Arrange.
		IDiscordCommandContext contextMock = Substitute.For<IDiscordCommandContext>();
		contextMock.GuildId.Returns(123UL); // Not a valid guild ID

		// Act.
		await _handler!.HandleCommandError(contextMock, null!, null!);

		// Assert.
		_loggerMock!.Received(1).Log(
			LogLevel.Debug,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains("Command error ignored: guild 123 is not the configured server.")),
			null,
			Arg.Any<Func<object, Exception?, string>>()
		);
		_loggerMock!.DidNotReceive().Log(
			Arg.Is<LogLevel>(level => level > LogLevel.Debug),
			Arg.Any<EventId>(),
			Arg.Any<object>(),
			Arg.Any<Exception?>(),
			Arg.Any<Func<object, Exception?, string>>()
		);
	}

	[TestMethod]
	public async Task HandleCommandError_SendsUnauthorizedMessage()
	{
		// Arrange.
		IDiscordCommandContext contextMock = Substitute.For<IDiscordCommandContext>();
		contextMock.GuildId.Returns(1000000UL);
		contextMock.SendUnauthorizedMessageAsync().Returns(Task.CompletedTask);

		// Act.
		await _handler!.HandleCommandError(contextMock, null!, new Exception("Unauthorized access"));

		// Assert.
		await contextMock.Received(1).SendUnauthorizedMessageAsync();
		_loggerMock!.Received(1).Log(LogLevel.Error, Arg.Any<EventId>(), Arg.Is<object>(v => v.ToString()!.Contains("the bot is not authorized to perform an action")), Arg.Any<Exception?>(), Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task HandleCommandError_HandlesCommandError()
	{
		// Arrange.
		IDiscordCommandContext contextMock = Substitute.For<IDiscordCommandContext>();
		contextMock.GuildId.Returns(1000000UL);

		IDiscordEmoji emojiInProgress = Substitute.For<IDiscordEmoji>();
		IDiscordEmoji emojiError = Substitute.For<IDiscordEmoji>();

		_discordMessageUtilsMock!.GetDiscordEmoji(Constants.IN_PROGRESS_REACTION).Returns(emojiInProgress);
		_discordMessageUtilsMock.GetDiscordEmoji(Constants.ERROR_REACTION).Returns(emojiError);

		contextMock.DeleteInProgressReactionAsync(emojiInProgress).Returns(Task.CompletedTask);
		contextMock.AddErrorReactionAsync(emojiError).Returns(Task.CompletedTask);

		IDiscordCommand commandMock = Substitute.For<IDiscordCommand>();
		commandMock.Name.Returns("testcmd");
		Exception ex = new("Some error");

		// Act.
		await _handler!.HandleCommandError(contextMock, commandMock, ex);

		// Assert.
		await contextMock.Received(1).DeleteInProgressReactionAsync(emojiInProgress);
		await contextMock.Received(1).AddErrorReactionAsync(emojiError);
		_loggerMock!.Received().Log(
			LogLevel.Error,
			Arg.Any<EventId>(),
			Arg.Is<object>(v => v!.ToString()!.Contains("testcmd")),
			ex,
			Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task HandleCommandError_LogsInformationAndMarksFailed_WhenArgumentsAreInvalid()
	{
		// Arrange.
		IDiscordCommandContext contextMock = CreateContextWithMessage("nlbe map");
		IDiscordCommand commandMock = Substitute.For<IDiscordCommand>();
		commandMock.Name.Returns("map");
		ArgumentException ex = new("Could not find a suitable overload for the command.");

		// Act.
		await _handler!.HandleCommandError(contextMock, commandMock, ex);

		// Assert.
		await contextMock.Received(1).AddErrorReactionAsync(Arg.Any<IDiscordEmoji>());
		_loggerMock!.Received(1).Log(
			LogLevel.Information,
			Arg.Any<EventId>(),
			Arg.Is<object>(v => v!.ToString()! == "Command map not executed: Could not find a suitable overload for the command. Message: nlbe map"),
			null,
			Arg.Any<Func<object, Exception?, string>>());
		AssertNoErrorLogged();
	}

	[TestMethod]
	public async Task HandleCommandError_LogsInformation_WhenChecksFailed()
	{
		// Arrange.
		IDiscordCommandContext contextMock = CreateContextWithMessage("nlbe deputypoll");
		IDiscordCommand commandMock = Substitute.For<IDiscordCommand>();
		commandMock.Name.Returns("deputypoll");
		ChecksFailedException ex = new(null!, null!, []);

		// Act.
		await _handler!.HandleCommandError(contextMock, commandMock, ex);

		// Assert.
		_loggerMock!.Received(1).Log(
			LogLevel.Information,
			Arg.Any<EventId>(),
			Arg.Is<object>(v => v!.ToString()!.StartsWith("Command deputypoll not executed:")),
			null,
			Arg.Any<Func<object, Exception?, string>>());
		AssertNoErrorLogged();
	}

	[TestMethod]
	public async Task HandleCommandError_ReactsWithOnePauseReaction_WhenCommandsAreIgnored()
	{
		// Arrange.
		IDiscordCommandContext contextMock = CreateContextWithMessage("nlbe teams");
		IDiscordCommand commandMock = Substitute.For<IDiscordCommand>();
		IDiscordEmoji pauseEmoji = Substitute.For<IDiscordEmoji>();
		_discordMessageUtilsMock!.GetDiscordEmoji(Constants.COMMANDS_IGNORED_REACTION).Returns(pauseEmoji);
		commandMock.Name.Returns("Teams");
		ChecksFailedException ex = new(null!, null!, [new RequireCommandsEnabledAttribute(), new RequireBotRolesAttribute(BotRole.Deputy)]);

		// Act.
		await _handler!.HandleCommandError(contextMock, commandMock, ex);

		// Assert.
		VerifyLogged(LogLevel.Information, "Command Teams ignored: commands are disabled (nlbe ignore commands).");
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().SayTheUserIsNotAllowed(default!);
		await contextMock.DidNotReceiveWithAnyArgs().AddErrorReactionAsync(default!);
		await contextMock.Message.Received(1).CreateReactionAsync(pauseEmoji);
		AssertNoErrorLogged();
	}


	[TestMethod]
	public async Task HandleCommandError_LogsWarningAndDoesNotThrow_WhenTheIgnoredReactionFails()
	{
		// Arrange.
		IDiscordCommandContext contextMock = CreateContextWithMessage("nlbe teams");
		IDiscordCommand commandMock = Substitute.For<IDiscordCommand>();
		commandMock.Name.Returns("Teams");
		IDiscordEmoji pauseEmoji = Substitute.For<IDiscordEmoji>();
		_discordMessageUtilsMock!.GetDiscordEmoji(Constants.COMMANDS_IGNORED_REACTION).Returns(pauseEmoji);
		InvalidOperationException exception = new("no permission");
		contextMock.Message.CreateReactionAsync(pauseEmoji).Returns(Task.FromException(exception));
		ChecksFailedException ex = new(null!, null!, [new RequireCommandsEnabledAttribute()]);

		// Act.
		await _handler!.HandleCommandError(contextMock, commandMock, ex);

		// Assert.
		_loggerMock!.Received(1).Log(
			LogLevel.Warning,
			Arg.Any<EventId>(),
			Arg.Is<object>(v => v!.ToString()!.Contains("Could not react to the ignored command Teams")),
			exception,
			Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task HandleCommandError_AddsNoReaction_WhenTheIgnoredEmojiIsUnknown()
	{
		// Arrange.
		IDiscordCommandContext contextMock = CreateContextWithMessage("nlbe teams");
		IDiscordCommand commandMock = Substitute.For<IDiscordCommand>();
		commandMock.Name.Returns("Teams");
		_discordMessageUtilsMock!.GetDiscordEmoji(Constants.COMMANDS_IGNORED_REACTION).Returns((IDiscordEmoji?) null);
		ChecksFailedException ex = new(null!, null!, [new RequireCommandsEnabledAttribute()]);

		// Act.
		await _handler!.HandleCommandError(contextMock, commandMock, ex);

		// Assert.
		await contextMock.Message.DidNotReceiveWithAnyArgs().CreateReactionAsync(default!);
		AssertNoErrorLogged();
	}
	[TestMethod]
	public async Task HandleCommandError_SaysTheUserIsNotAllowed_WhenTheMemberLacksARequiredRole()
	{
		// Arrange.
		IDiscordCommandContext contextMock = CreateContextWithMessage("nlbe hof");
		IDiscordUser userMock = Substitute.For<IDiscordUser>();
		userMock.Username.Returns("user");
		contextMock.User.Returns(userMock);
		IDiscordCommand commandMock = Substitute.For<IDiscordCommand>();
		commandMock.Name.Returns("hof");
		ChecksFailedException ex = new(null!, null!, [new RequireBotRolesAttribute(BotRole.Nlbe, BotRole.Nlbe2)]);

		// Act.
		await _handler!.HandleCommandError(contextMock, commandMock, ex);

		// Assert.
		VerifyLogged(LogLevel.Information, "Command hof denied: user does not have a required role.");
		await _messageServiceMock!.Received(1).SayTheUserIsNotAllowed(contextMock.Channel);
		await contextMock.DidNotReceiveWithAnyArgs().AddErrorReactionAsync(default!);
		AssertNoErrorLogged();
	}

	[TestMethod]
	public async Task HandleCommandError_LogsTheFailedChecks_WhenAnotherCheckFailed()
	{
		// Arrange.
		IDiscordCommandContext contextMock = CreateContextWithMessage("nlbe map");
		IDiscordCommand commandMock = Substitute.For<IDiscordCommand>();
		commandMock.Name.Returns("Map");
		ChecksFailedException ex = new(null!, null!, [new RequireConfiguredServerAttribute()]);

		// Act.
		await _handler!.HandleCommandError(contextMock, commandMock, ex);

		// Assert.
		VerifyLogged(LogLevel.Information, "Command Map not executed: check(s) RequireConfiguredServerAttribute failed.");
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().SayTheUserIsNotAllowed(default!);
		AssertNoErrorLogged();
	}

	private void VerifyLogged(LogLevel level, string text)
	{
		_loggerMock!.Received(1).Log(
			level,
			Arg.Any<EventId>(),
			Arg.Is<object>(v => v!.ToString() == text),
			null,
			Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task HandleCommandError_LogsErrorAndWarning_WhenMarkingTheCommandAsFailedFails()
	{
		// Arrange.
		IDiscordCommandContext contextMock = CreateContextWithMessage("nlbe hof");
		contextMock.Message.Id.Returns(42UL);
		InvalidOperationException reactionException = new("Message deleted");
		contextMock.DeleteInProgressReactionAsync(Arg.Any<IDiscordEmoji>()).Returns(Task.FromException(reactionException));
		IDiscordCommand commandMock = Substitute.For<IDiscordCommand>();
		commandMock.Name.Returns("hof");
		Exception ex = new("Some error");

		// Act.
		await _handler!.HandleCommandError(contextMock, commandMock, ex);

		// Assert.
		_loggerMock!.Received(1).Log(
			LogLevel.Error,
			Arg.Any<EventId>(),
			Arg.Is<object>(v => v!.ToString()! == "Error with command hof."),
			ex,
			Arg.Any<Func<object, Exception?, string>>());
		_loggerMock!.Received(1).Log(
			LogLevel.Warning,
			Arg.Any<EventId>(),
			Arg.Is<object>(v => v!.ToString()! == "Could not mark command hof as failed on message 42."),
			reactionException,
			Arg.Any<Func<object, Exception?, string>>());
	}

	private static IDiscordCommandContext CreateContextWithMessage(string content)
	{
		IDiscordCommandContext contextMock = Substitute.For<IDiscordCommandContext>();
		contextMock.GuildId.Returns(1000000UL);
		IDiscordMessage messageMock = Substitute.For<IDiscordMessage>();
		messageMock.Content.Returns(content);
		contextMock.Message.Returns(messageMock);
		return contextMock;
	}

	private void AssertNoErrorLogged()
	{
		_loggerMock!.DidNotReceive().Log(
			Arg.Is<LogLevel>(level => level >= LogLevel.Warning),
			Arg.Any<EventId>(),
			Arg.Any<object>(),
			Arg.Any<Exception?>(),
			Arg.Any<Func<object, Exception?, string>>());
	}
}

