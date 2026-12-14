namespace NLBE_Bot.Tests.Services;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NLBE_Bot.Configuration;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Services;
using NSubstitute;

[TestClass]
public class ChannelServiceTests
{
	private IDiscordClient? _discordClientMock;
	private ILogger<ChannelService>? _loggerMock;
	private IDiscordGuild? _guildMock;
	private IOptions<BotOptions>? _options;
	private ChannelService? _channelService;

	[TestInitialize]
	public void Setup()
	{
		BotOptions botOptions = new()
		{
			ChannelIds = new()
			{
				OldMembers = 1234567890,
				Rules = 9876543210,
				Welcome = 1122334455
			},
			BotUserId = 4242,
			ServerId = 12345
		};
		_options = Options.Create(botOptions);
		_guildMock = Substitute.For<IDiscordGuild>();
		_discordClientMock = Substitute.For<IDiscordClient>();
		_discordClientMock!.GetGuildAsync(_options!.Value.ServerId).Returns(Task.FromResult(_guildMock));
		_loggerMock = Substitute.For<ILogger<ChannelService>>();
		_channelService = new ChannelService(_loggerMock, _options);
	}

	[TestMethod]
	public async Task CleanChannelAsync_ShouldDeleteBotAndUserMessages()
	{
		// Arrange.
		IDiscordChannel channelMock = Substitute.For<IDiscordChannel>();
		_guildMock!.GetChannel(_options!.Value.ChannelIds.Welcome).Returns(channelMock);

		ulong userId = 777UL;
		IDiscordMember member = Substitute.For<IDiscordMember>();
		member.Id.Returns(userId);

		IDiscordMessage botMessageMentioningUser = Substitute.For<IDiscordMessage>();
		botMessageMentioningUser.Pinned.Returns(false);
		botMessageMentioningUser.Author.Id.Returns(_options.Value.BotUserId);
		botMessageMentioningUser.Content.Returns($"<@{userId}> Welcome!");

		IDiscordMessage botMessageNotMentioningUser = Substitute.For<IDiscordMessage>();
		botMessageNotMentioningUser.Pinned.Returns(false);
		botMessageNotMentioningUser.Author.Id.Returns(_options.Value.BotUserId);
		botMessageNotMentioningUser.Content.Returns("Hello world");

		IDiscordMessage userMessage = Substitute.For<IDiscordMessage>();
		userMessage.Pinned.Returns(false);
		userMessage.Author.Id.Returns(userId);
		userMessage.Content.Returns("Hi!");

		IDiscordMessage pinnedMessage = Substitute.For<IDiscordMessage>();
		pinnedMessage.Pinned.Returns(true);

		channelMock.GetMessagesAsync(100).Returns(Task.FromResult<IReadOnlyList<IDiscordMessage>>(
			[botMessageMentioningUser, botMessageNotMentioningUser, userMessage, pinnedMessage]
		));

		// Act.
		await _channelService!.CleanChannelAsync(channelMock, member);

		// Assert.
		await channelMock.Received(1).DeleteMessageAsync(botMessageMentioningUser);
		await channelMock.Received(1).DeleteMessageAsync(userMessage);
		await channelMock.DidNotReceive().DeleteMessageAsync(botMessageNotMentioningUser);
		await channelMock.DidNotReceive().DeleteMessageAsync(pinnedMessage);
	}

	[TestMethod]
	public async Task CleanChannelAsync_DeletesTheMessagesAboutTheseUsers_InBothMentionForms()
	{
		// Arrange.
		IDiscordChannel channelMock = Substitute.For<IDiscordChannel>();
		channelMock.Name.Returns("welkom");
		ulong botId = _options!.Value.BotUserId;

		IDiscordMessage welcomeWithNickname = CreateMessage(botId, "<@!777> welkom op de NLBE Discord-server!");
		IDiscordMessage questionToOtherUser = CreateMessage(botId, "<@888> Wat is je WoTB-spelersnaam?");
		IDiscordMessage questionToThirdUser = CreateMessage(botId, "<@999> Wat is je WoTB-spelersnaam?");
		IDiscordMessage answerOfOtherUser = CreateMessage(888, "Player");
		IDiscordMessage answerOfThirdUser = CreateMessage(999, "Someone");
		IDiscordMessage similarId = CreateMessage(botId, "<@7770> Wat is je WoTB-spelersnaam?");
		IDiscordMessage pinnedWelcome = CreateMessage(botId, "<@777> pinned");
		pinnedWelcome.Pinned.Returns(true);

		channelMock.GetMessagesAsync(100).Returns(Task.FromResult<IReadOnlyList<IDiscordMessage>>(
			[welcomeWithNickname, questionToOtherUser, questionToThirdUser, answerOfOtherUser, answerOfThirdUser, similarId, pinnedWelcome]));

		// Act.
		await _channelService!.CleanChannelAsync(channelMock, [777UL, 888UL]);

		// Assert.
		await channelMock.Received(1).DeleteMessageAsync(welcomeWithNickname);
		await channelMock.Received(1).DeleteMessageAsync(questionToOtherUser);
		await channelMock.Received(1).DeleteMessageAsync(answerOfOtherUser);
		await channelMock.DidNotReceive().DeleteMessageAsync(questionToThirdUser);
		await channelMock.DidNotReceive().DeleteMessageAsync(answerOfThirdUser);
		await channelMock.DidNotReceive().DeleteMessageAsync(similarId);
		await channelMock.DidNotReceive().DeleteMessageAsync(pinnedWelcome);
		_loggerMock!.Received(1).Log(
			LogLevel.Information,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o.ToString() == "Deleted 3 message(s) in channel welkom."),
			null,
			Arg.Any<Func<object, Exception?, string>>());
	}

	private static IDiscordMessage CreateMessage(ulong authorId, string content)
	{
		// Built first: a substitute must not be configured while another one's Returns is being set up.
		IDiscordUser author = Substitute.For<IDiscordUser>();
		author.Id.Returns(authorId);

		IDiscordMessage message = Substitute.For<IDiscordMessage>();
		message.Author.Returns(author);
		message.Content.Returns(content);
		return message;
	}

	[TestMethod]
	public void Constructor_ThrowsArgumentNullException_WhenAnyDependencyIsNull()
	{
		// Act & Assert.
		Assert.ThrowsExactly<ArgumentNullException>(() => new ChannelService(null!, _options!));
		Assert.ThrowsExactly<ArgumentNullException>(() => new ChannelService(_loggerMock!, null!));
	}
}
