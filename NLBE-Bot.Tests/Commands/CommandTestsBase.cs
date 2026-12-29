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
	private protected IBlitzstarsService? _blitzstarsServiceMock;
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
}
