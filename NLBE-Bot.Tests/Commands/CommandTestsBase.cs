namespace NLBE_Bot.Tests.Commands;

using DSharpPlus;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NLBE_Bot.Configuration;
using NLBE_Bot.Helpers;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Services;
using NSubstitute;
using WorldOfTanksBlitzApi.Interfaces;

/// <summary>
/// The mocks and helpers for the tests of a command class. The test class creates the command class itself, after <see cref="SetupMocks"/>.
/// </summary>
public abstract class CommandTestsBase
{
	private protected const ulong AdministratorRoleId = 101;
	private protected const ulong DeputyRoleId = 102;
	private protected const ulong DiscordAdminRoleId = 103;
	private protected const ulong NlbeRoleId = 104;
	private protected const ulong Nlbe2RoleId = 105;
	private protected const ulong TournamentDirectorsRoleId = 106;

	private DiscordClient? _realDiscordClient;
	private protected IDiscordClient? _discordClientMock;
	private protected ILogger? _loggerMock;
	private protected IOptions<BotOptions>? _options;
	private protected IClanService? _clanServiceMock;
	private protected IVehiclesRepository? _vehiclesRepositoryMock;
	private protected IDiscordMessageUtils? _discordMessageUtilsMock;
	private protected IBotState? _botStateMock;
	private protected IAccountsRepository? _accountsRepositoryMock;
	private protected IClansRepository? _clansRepositoryMock;
	private protected IUserService? _userServiceMock;
	private protected IMessageService? _messageServiceMock;
	private protected IMapService? _mapServiceMock;
	private protected ITournamentService? _tournamentServiceMock;
	private protected IHallOfFameService? _hallOfFameServiceMock;
	private protected IWeeklyEventService? _weeklyEventServiceMock;
	private protected ICatchUpService? _catchUpServiceMock;
	private protected IDiscordCommandContext? _ctxMock;
	private protected IDiscordMessage? _messageMock;
	private protected IDiscordChannel? _channelMock;
	private protected IDiscordMember? _memberMock;
	private protected IDiscordGuild? _guildMock;

	[TestInitialize]
	public void SetupMocks()
	{
		_discordClientMock = Substitute.For<IDiscordClient>();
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
	public void DisposeClient()
	{
		_realDiscordClient?.Dispose();
	}

	private protected BotServices CreateServices()
	{
		return new(_messageServiceMock!, _userServiceMock!, _clanServiceMock!, _mapServiceMock!, _tournamentServiceMock!, _hallOfFameServiceMock!, _weeklyEventServiceMock!);
	}

	private protected WotbLookups CreateLookups()
	{
		return new(_accountsRepositoryMock!, _clansRepositoryMock!, _vehiclesRepositoryMock!);
	}

	private protected IDiscordChannel SetupChannel(ulong id, Action<ChannelIdsOptions, ulong> configure)
	{
		configure(_options!.Value.ChannelIds, id);
		IDiscordChannel channel = Substitute.For<IDiscordChannel>();
		channel.Id.Returns(id);
		_guildMock!.GetChannel(id).Returns(channel);
		return channel;
	}

	private protected void VerifyLogged(LogLevel level, string text)
	{
		_loggerMock!.Received(1).Log(
			level,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains(text)),
			null,
			Arg.Any<Func<object, Exception?, string>>());
	}

	private protected async Task AssertOnlyFailureConfirmed()
	{
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandExecuted(default!);
	}

	private protected void SetCommand(string name, params ulong[] roleIds)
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

	private protected static IDiscordMember CreateServerMember(string username, string discriminator, string displayName)
	{
		IDiscordMember member = Substitute.For<IDiscordMember>();
		member.Username.Returns(username);
		member.Discriminator.Returns(discriminator);
		member.DisplayName.Returns(displayName);
		return member;
	}

	private protected void SetupReply(string content)
	{
		IDiscordMessage reply = Substitute.For<IDiscordMessage>();
		reply.Content.Returns(content);
		SetupInteractivity(timedOut: false, reply);
	}

	private protected void SetupInteractivity(bool timedOut, IDiscordMessage? reply)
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

	private protected void VerifyLoggedWarning(string text)
	{
		_loggerMock!.Received(1).Log(
			LogLevel.Warning,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains(text)),
			Arg.Any<Exception?>(),
			Arg.Any<Func<object, Exception?, string>>());
	}

	private protected void SetupCaller(ulong id)
	{
		IDiscordUser caller = Substitute.For<IDiscordUser>();
		caller.Id.Returns(id);
		_ctxMock!.User.Returns(caller);
	}

	/// <summary>
	/// Checks the filter of every question the command asked: only a message of the caller in the channel of the command is an answer.
	/// </summary>
	private protected void AssertOnlyAcceptsAnswersOf(ulong callerId, ulong channelId, int expectedQuestions)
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

	private protected static IDiscordMessage CreateAnswer(ulong authorId, ulong channelId)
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
}
