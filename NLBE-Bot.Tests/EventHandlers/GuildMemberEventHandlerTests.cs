namespace NLBE_Bot.Tests.EventHandlers;

using DSharpPlus;
using DSharpPlus.AsyncEvents;
using DSharpPlus.EventArgs;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NLBE_Bot.Configuration;
using NLBE_Bot.EventHandlers;
using NLBE_Bot.Helpers;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Models;
using NLBE_Bot.Services;
using NSubstitute;
using WorldOfTanksBlitzApi;
using WorldOfTanksBlitzApi.Interfaces;
using WorldOfTanksBlitzApi.Models;

[TestClass]
public class GuildMemberEventHandlerTests
{
	private static readonly ulong[] OldWelcomeMessageIds = [1004UL];
	private static readonly ulong[] NewWelcomeMessageIds = [1000UL];

	private const long NlbeClanId = 865;
	private const long Nlbe2ClanId = 48814;

	private IDiscordClient? _discordClientMock;
	private ILogger<GuildMemberEventHandler>? _loggerMock;
	private IOptions<BotOptions>? _options;
	private IChannelService? _channelServiceMock;
	private IUserService? _userServiceMock;
	private IMessageService? _messageServiceMock;
	private IAccountsRepository? _accountsRepository;
	private IClansRepository? _clansRepository;
	private GuildMemberEventHandler? _handler;
	private IBotState? _botStateMock;
	private TimeProvider? _timeProvider;

	/// <summary>The fixed time of the tests.</summary>
	private static readonly DateTimeOffset Now = new(2026, 12, 14, 6, 0, 0, TimeSpan.Zero);

	[TestInitialize]
	public void Setup()
	{
		BotOptions botOptions = new()
		{
			ChannelIds = new()
			{
				Deputies = 5555555555,
				OldMembers = 1234567890,
				Rules = 9876543210,
				Welcome = 1122334455
			},
			RoleIds = new()
			{
				DiscordAdmin = 444444444,
				MustReadRules = 565656565,
				Noob = 0987654321
			},
			ServerId = 12345,
			ClanIds = [NlbeClanId, Nlbe2ClanId]
		};
		_options = Options.Create(botOptions);
		_discordClientMock = Substitute.For<IDiscordClient>();
		_loggerMock = Substitute.For<ILogger<GuildMemberEventHandler>>();
		_channelServiceMock = Substitute.For<IChannelService>();
		_userServiceMock = Substitute.For<IUserService>();
		_messageServiceMock = Substitute.For<IMessageService>();
		_accountsRepository = Substitute.For<IAccountsRepository>();
		_clansRepository = Substitute.For<IClansRepository>();
		_timeProvider = new FixedTimeProvider(Now);

		_handler = new GuildMemberEventHandler(
			_loggerMock,
			_options,
			_channelServiceMock,
			_userServiceMock,
			_messageServiceMock,
			_accountsRepository,
			_clansRepository,
			_timeProvider
		);
	}

	[TestMethod]
	public void Register_RegistersAllHandlersAndEvents()
	{
		// Act.
		_handler!.Register(_discordClientMock!, Substitute.For<IBotState>());

		// Assert.
		_discordClientMock!.Received(1).GuildMemberAdded += Arg.Any<AsyncEventHandler<DiscordClient, GuildMemberAddEventArgs>>();
		_discordClientMock!.Received(1).GuildMemberUpdated += Arg.Any<AsyncEventHandler<DiscordClient, GuildMemberUpdateEventArgs>>();
		_discordClientMock!.Received(1).GuildMemberRemoved += Arg.Any<AsyncEventHandler<DiscordClient, GuildMemberRemoveEventArgs>>();
	}

	[TestMethod]
	[DataRow(MissingDependency.WelcomeChannel)]
	[DataRow(MissingDependency.RulesChannel)]
	[DataRow(MissingDependency.NoobRole)]
	[DataRow(MissingDependency.MustReadRulesRole)]
	[DataRow(MissingDependency.User)]
	public async Task HandleMemberAdded_ReturnsEarly_WhenDependencyIsNull(MissingDependency missing)
	{
		// Arrange.
		IDiscordGuild guild = Substitute.For<IDiscordGuild>();
		guild.Id.Returns(_options!.Value.ServerId);
		IDiscordMember member = Substitute.For<IDiscordMember>();
		member.Id.Returns(999u);

		IDiscordChannel welcomeChannel = Substitute.For<IDiscordChannel>();
		IDiscordChannel rulesChannel = Substitute.For<IDiscordChannel>();
		IDiscordRole noobRole = Substitute.For<IDiscordRole>();
		IDiscordRole mustReadRulesRole = Substitute.For<IDiscordRole>();

		// Simulate null for the selected dependency
		switch (missing)
		{
			case MissingDependency.WelcomeChannel:
				guild.GetChannel(_options!.Value.ChannelIds.Welcome).Returns((IDiscordChannel?) null);
				break;

			case MissingDependency.RulesChannel:
				guild.GetChannel(_options!.Value.ChannelIds.Welcome).Returns(welcomeChannel);
				guild.GetChannel(_options!.Value.ChannelIds.Rules).Returns((IDiscordChannel?) null);
				break;

			case MissingDependency.NoobRole:
				guild.GetChannel(_options!.Value.ChannelIds.Welcome).Returns(welcomeChannel);
				guild.GetChannel(_options!.Value.ChannelIds.Rules).Returns(rulesChannel);
				guild.GetRole(_options!.Value.RoleIds.Noob).Returns((IDiscordRole?) null);
				break;

			case MissingDependency.MustReadRulesRole:
				guild.GetChannel(_options!.Value.ChannelIds.Welcome).Returns(welcomeChannel);
				guild.GetChannel(_options!.Value.ChannelIds.Rules).Returns(rulesChannel);
				guild.GetRole(_options!.Value.RoleIds.Noob).Returns(noobRole);
				guild.GetRole(_options!.Value.RoleIds.MustReadRules).Returns((IDiscordRole?) null);
				break;

			case MissingDependency.User:
				guild.GetChannel(_options!.Value.ChannelIds.Welcome).Returns(welcomeChannel);
				guild.GetChannel(_options!.Value.ChannelIds.Rules).Returns(rulesChannel);
				guild.GetRole(_options!.Value.RoleIds.Noob).Returns(noobRole);
				guild.GetRole(_options!.Value.RoleIds.MustReadRules).Returns(mustReadRulesRole);
				_discordClientMock!.GetUserAsync(member.Id).Returns(Task.FromResult<IDiscordUser>(null!));
				break;
			default:
				break;
		}

		IBotState botState = Substitute.For<IBotState>();
		botState.IgnoreEvents.Returns(false);
		_handler!.Register(_discordClientMock!, botState);

		// Act.
		await _handler!.HandleMemberAdded(_discordClientMock!, guild, member);

		// Assert.
		guild.Received().GetChannel(Arg.Any<ulong>());
		await member.DidNotReceive().GrantRoleAsync(Arg.Any<IDiscordRole>());
		_loggerMock!.Received(1).Log(
			LogLevel.Error,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains("not started: a required channel, role or the Discord user is missing")),
			null,
			Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task HandleMemberAdded_ShouldGrantRulesNotReadRole_WhenConditionsAreMet()
	{
		// Arrange.
		IDiscordChannel rulesChannel = Substitute.For<IDiscordChannel>();
		rulesChannel.Mention.Returns("#regels");

		IDiscordChannel welcomeChannel = Substitute.For<IDiscordChannel>();
		welcomeChannel.SendMessageAsync(Arg.Any<string>(), Arg.Any<IDiscordEmbed>()).Returns(Task.FromResult(Substitute.For<IDiscordMessage>()));

		IDiscordGuild guild = Substitute.For<IDiscordGuild>();
		guild.Id.Returns(_options!.Value.ServerId);
		guild.GetChannel(_options!.Value.ChannelIds.Rules).Returns(rulesChannel);
		guild.GetChannel(_options.Value.ChannelIds.Welcome).Returns(welcomeChannel);

		ulong noobRoleId = _options!.Value.RoleIds.Noob;
		IDiscordRole noobRole = Substitute.For<IDiscordRole>();
		noobRole.Id.Returns(noobRoleId);
		guild.GetRole(noobRoleId).Returns(noobRole);

		IDiscordMember member = Substitute.For<IDiscordMember>();
		member.DisplayName.Returns("Newbie");
		member.Username.Returns("Tester");
		member.Discriminator.Returns("1234");
		member.Id.Returns(1000UL);
		member.Mention.Returns("@Newbie");
		member.Roles.Returns([]);

		member.GrantRoleAsync(noobRole).Returns(Task.CompletedTask);
		member.SendMessageAsync(Arg.Any<string>()).Returns(Task.FromResult(Substitute.For<IDiscordMessage>()));
		member.RevokeRoleAsync(noobRole).Returns(Task.CompletedTask);

		IDiscordUser user = Substitute.For<IDiscordUser>();
		user.Mention.Returns("@Newbie");

		_channelServiceMock!.CleanChannelAsync(welcomeChannel, member).Returns(Task.CompletedTask);

		_discordClientMock!.GetUserAsync(member.Id).Returns(Task.FromResult(user));

		_messageServiceMock!.AskQuestion(welcomeChannel, user, Arg.Any<string>(), Arg.Any<TimeSpan>(), Arg.Any<MessageSeverity>())
			.Returns(Task.FromResult<string?>("WargamingUser"));

		_messageServiceMock.WaitForReply(welcomeChannel, user, Arg.Any<string>(), Arg.Any<IReadOnlyList<string>>())
			.Returns(Task.FromResult(0));

		_userServiceMock!.ChangeMemberNickname(member, Arg.Any<string>()).Returns(Task.FromResult(true));

		WotbAccountInfo accountInfo = new()
		{
			Nickname = "WargamingUser",
			AccountId = 12345
		};
		WotbAccountClanInfo accountClanInfo = new()
		{
			AccountId = accountInfo.AccountId,
			AccountName = accountInfo.Nickname,
			ClanId = Nlbe2ClanId,
			Clan = new WotbClanInfo
			{
				ClanId = Nlbe2ClanId,
				Tag = "NLBE2"
			}
		};

		_accountsRepository!.SearchByNameAsync(SearchType.StartsWith, accountInfo.Nickname)
			.Returns(Task.FromResult<IReadOnlyList<WotbAccountListItem>>([accountInfo]));
		_clansRepository!.GetAccountClanInfoAsync(accountInfo.AccountId).Returns(Task.FromResult<WotbAccountClanInfo?>(accountClanInfo));

		ulong mustReadRolesId = _options.Value.RoleIds.MustReadRules;
		IDiscordRole rulesNotReadRole = Substitute.For<IDiscordRole>();
		rulesNotReadRole.Id.Returns(mustReadRolesId);
		guild.GetRole(mustReadRolesId).Returns(rulesNotReadRole);

		IBotState botState = Substitute.For<IBotState>();
		botState.IgnoreEvents.Returns(false);
		_handler!.Register(_discordClientMock, botState);

		// Act.
		await _handler!.HandleMemberAdded(_discordClientMock, guild, member);

		// Assert.
		await member.Received().GrantRoleAsync(noobRole);
		await welcomeChannel.Received().SendMessageAsync(Arg.Any<string>(), EmbedArg.Contains(MessageSeverity.Information, "Welkom"));
		await _messageServiceMock.Received().AskQuestion(welcomeChannel, user, Arg.Any<string>(), Arg.Any<TimeSpan>(), Arg.Any<MessageSeverity>());
		await member.Received().SendMessageAsync(Arg.Is<string>(msg => msg!.Contains("regels")));
		await member.Received(1).SendMessageAsync(Arg.Any<string>()); // The bot asks for the clan role itself, not the member.
		await member.Received().GrantRoleAsync(rulesNotReadRole);
		await member.Received().RevokeRoleAsync(noobRole);
		await _userServiceMock.Received(1).ChangeMemberNickname(member, "[] WargamingUser"); // Without the clan tag, until an admin gives the clan role.
		_loggerMock!.Received(1).Log(
			LogLevel.Information,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains("Registration of Tester finished as WoTB player WargamingUser (12345)")),
			null,
			Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task HandleMemberAdded_FinishesRegistration_WhenPrivateMessagesCannotBeSent()
	{
		// Arrange.
		(IDiscordGuild guild, IDiscordChannel welcomeChannel, IDiscordMember member, IDiscordUser user, IDiscordRole mustReadRulesRole) = ArrangeRegistration();
		_messageServiceMock!.AskQuestion(welcomeChannel, user, Arg.Any<string>(), Arg.Any<TimeSpan>(), Arg.Any<MessageSeverity>()).Returns(Task.FromResult<string?>("Player"));
		WotbAccountListItem account = new()
		{
			Nickname = "Player",
			AccountId = 42
		};
		_accountsRepository!.SearchByNameAsync(SearchType.StartsWith, "Player").Returns(Task.FromResult<IReadOnlyList<WotbAccountListItem>>([account]));
		_clansRepository!.GetAccountClanInfoAsync(account.AccountId).Returns(Task.FromResult<WotbAccountClanInfo?>(new WotbAccountClanInfo
		{
			ClanId = NlbeClanId,
			Clan = new WotbClanInfo
			{
				ClanId = NlbeClanId,
				Tag = "NLBE"
			}
		}));
		InvalidOperationException exception = new("Cannot send messages to this user");
		member.SendMessageAsync(Arg.Any<string>()).Returns(Task.FromException<IDiscordMessage>(exception));

		// Act.
		await _handler!.HandleMemberAdded(_discordClientMock!, guild, member);

		// Assert.
		await member.Received(1).SendMessageAsync(Arg.Any<string>());
		await member.Received(1).GrantRoleAsync(mustReadRulesRole);
		await _channelServiceMock!.Received(1).CleanChannelAsync(welcomeChannel, member);
		_loggerMock!.Received(1).Log(
			LogLevel.Warning,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains("Could not send a private message to Tester")),
			exception,
			Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task HandleMemberAdded_ShouldRetryFindMatchingAccounts_WhenFirstAttemptFails()
	{
		// Arrange.
		IDiscordChannel rulesChannel = Substitute.For<IDiscordChannel>();
		rulesChannel.Mention.Returns("#regels");

		IDiscordChannel welcomeChannel = Substitute.For<IDiscordChannel>();
		welcomeChannel.SendMessageAsync(Arg.Any<string>(), Arg.Any<IDiscordEmbed>())
			.Returns(Task.FromResult(Substitute.For<IDiscordMessage>()));

		IDiscordGuild guild = Substitute.For<IDiscordGuild>();
		guild.Id.Returns(_options!.Value.ServerId);
		guild.GetChannel(_options.Value.ChannelIds.Rules).Returns(rulesChannel);
		guild.GetChannel(_options.Value.ChannelIds.Welcome).Returns(welcomeChannel);

		IDiscordRole noobRole = Substitute.For<IDiscordRole>();
		noobRole.Id.Returns(_options.Value.RoleIds.Noob);
		guild.GetRole(_options.Value.RoleIds.Noob).Returns(noobRole);

		IDiscordRole mustReadRulesRole = Substitute.For<IDiscordRole>();
		mustReadRulesRole.Id.Returns(_options.Value.RoleIds.MustReadRules);
		guild.GetRole(_options.Value.RoleIds.MustReadRules).Returns(mustReadRulesRole);

		IDiscordMember member = Substitute.For<IDiscordMember>();
		member.Id.Returns(1000UL);
		member.Mention.Returns("@Newbie");
		member.DisplayName.Returns("Newbie");
		member.Username.Returns("Tester");
		member.Discriminator.Returns("1234");
		member.Roles.Returns([]);
		member.GrantRoleAsync(Arg.Any<IDiscordRole>()).Returns(Task.CompletedTask);
		member.RevokeRoleAsync(Arg.Any<IDiscordRole>()).Returns(Task.CompletedTask);
		member.SendMessageAsync(Arg.Any<string>())
			.Returns(Task.FromResult(Substitute.For<IDiscordMessage>()));

		IDiscordUser user = Substitute.For<IDiscordUser>();
		user.Mention.Returns("@Newbie");
		_discordClientMock!.GetUserAsync(member.Id).Returns(Task.FromResult(user));

		// First attempt: no results
		_messageServiceMock!.AskQuestion(welcomeChannel, user, Arg.Any<string>(), Arg.Any<TimeSpan>(), Arg.Any<MessageSeverity>())
			.Returns(
				Task.FromResult<string?>("FirstTry"), // first loop iteration
				Task.FromResult<string?>("SecondTry") // second loop iteration
			);

		_accountsRepository!.SearchByNameAsync(SearchType.StartsWith, "FirstTry")
			.Returns(Task.FromResult<IReadOnlyList<WotbAccountListItem>>([]));

		// Second attempt: returns one account
		WotbAccountListItem accountInfo = new()
		{
			Nickname = "SecondTry",
			AccountId = 12345
		};
		_accountsRepository.SearchByNameAsync(SearchType.StartsWith, "SecondTry")
			.Returns(Task.FromResult<IReadOnlyList<WotbAccountListItem>>([accountInfo]));

		_accountsRepository.GetByIdAsync(accountInfo.AccountId)
			.Returns(Task.FromResult<WotbAccountInfo?>(new WotbAccountInfo
			{
				AccountId = accountInfo.AccountId,
				Nickname = accountInfo.Nickname
			}));

		_clansRepository!.GetAccountClanInfoAsync(accountInfo.AccountId)
			.Returns(Task.FromResult<WotbAccountClanInfo?>(null));

		_messageServiceMock.WaitForReply(welcomeChannel, user, Arg.Any<string>(), Arg.Any<IReadOnlyList<string>>())
			.Returns(Task.FromResult(0));

		_userServiceMock!.ChangeMemberNickname(member, Arg.Any<string>())
			.Returns(Task.FromResult(true));

		_channelServiceMock!.CleanChannelAsync(welcomeChannel, member).Returns(Task.CompletedTask);

		IBotState botState = Substitute.For<IBotState>();
		botState.IgnoreEvents.Returns(false);
		_handler!.Register(_discordClientMock, botState);

		// Act.
		await _handler.HandleMemberAdded(_discordClientMock, guild, member);

		// Assert.
		await _messageServiceMock.Received(2).AskQuestion(welcomeChannel, user, Arg.Any<string>(), Arg.Any<TimeSpan>(), Arg.Any<MessageSeverity>()); // Verify AskQuestion was called twice (first fail, then retry)
		await _userServiceMock.Received().ChangeMemberNickname(member, Arg.Is<string>(s => s!.Contains(accountInfo.Nickname))); // Verify that the nickname was updated after successful second attempt
		_loggerMock!.Received(1).Log(
			LogLevel.Debug,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains("No clan information for WoTB player SecondTry (12345); the nickname of Tester is set without a clan tag.")),
			null,
			Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task HandleMemberAdded_StopsRegistration_WhenNoPlayerNameIsGiven()
	{
		// Arrange.
		(IDiscordGuild guild, IDiscordChannel welcomeChannel, IDiscordMember member, IDiscordUser user, IDiscordRole mustReadRulesRole) = ArrangeRegistration();
		_messageServiceMock!.AskQuestion(welcomeChannel, user, Arg.Any<string>(), Arg.Any<TimeSpan>(), Arg.Any<MessageSeverity>()).Returns(Task.FromResult<string?>(string.Empty));

		// Act.
		await _handler!.HandleMemberAdded(_discordClientMock!, guild, member);

		// Assert.
		await _messageServiceMock.Received(1).AskQuestion(welcomeChannel, user, Arg.Any<string>(), Arg.Any<TimeSpan>(), Arg.Any<MessageSeverity>());
		await _accountsRepository!.DidNotReceive().SearchByNameAsync(Arg.Any<SearchType>(), Arg.Any<string>(), Arg.Any<int>());
		await member.DidNotReceive().GrantRoleAsync(mustReadRulesRole);
		await _channelServiceMock!.DidNotReceive().CleanChannelAsync(welcomeChannel, Arg.Any<IReadOnlyCollection<ulong>>());
	}

	[TestMethod]
	public async Task HandleMemberAdded_KicksTheMemberAndCleansTheChannel_WhenTheyDoNotAnswerInTime()
	{
		// Arrange.
		(IDiscordGuild guild, IDiscordChannel welcomeChannel, IDiscordMember member, IDiscordUser user, IDiscordRole mustReadRulesRole) = ArrangeUnansweredRegistration();

		// Act.
		await _handler!.HandleMemberAdded(_discordClientMock!, guild, member);

		// Assert.
		await _messageServiceMock!.Received(1).AskQuestion(welcomeChannel, user, Arg.Any<string>(), TimeSpan.FromDays(_options!.Value.NewPlayerWaitTimeInDays), Arg.Any<MessageSeverity>());
		await _messageServiceMock!.Received(1).SayNoResponse(welcomeChannel);
		await member.Received(1).RemoveAsync("[New member] No answer");
		await _channelServiceMock!.Received(1).CleanChannelAsync(welcomeChannel, Arg.Any<IReadOnlyCollection<ulong>>());
		await member.DidNotReceive().GrantRoleAsync(mustReadRulesRole);
		_loggerMock!.Received(1).Log(
			LogLevel.Information,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains("Kicked Tester for not answering.")),
			null,
			Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task HandleMemberAdded_CleansTheChannel_WhenTheUnresponsiveMemberAlreadyLeft()
	{
		// Arrange.
		(IDiscordGuild guild, IDiscordChannel welcomeChannel, IDiscordMember member, IDiscordUser user, _) = ArrangeUnansweredRegistration();
		guild.GetMemberAsync(user.Id).Returns((IDiscordMember?) null);

		// Act.
		await _handler!.HandleMemberAdded(_discordClientMock!, guild, member);

		// Assert.
		await member.DidNotReceiveWithAnyArgs().RemoveAsync(default!);
		await _channelServiceMock!.Received(1).CleanChannelAsync(welcomeChannel, Arg.Any<IReadOnlyCollection<ulong>>());
	}

	[TestMethod]
	public async Task HandleMemberAdded_LogsAnErrorAndCleansTheChannel_WhenKickingTheUnresponsiveMemberFails()
	{
		// Arrange.
		(IDiscordGuild guild, IDiscordChannel welcomeChannel, IDiscordMember member, _, _) = ArrangeUnansweredRegistration();
		member.RemoveAsync(Arg.Any<string>()).Returns(_ => throw new InvalidOperationException("kick failed"));

		// Act.
		await _handler!.HandleMemberAdded(_discordClientMock!, guild, member);

		// Assert.
		_loggerMock!.Received(1).Log(
			LogLevel.Error,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains("Could not kick Tester: check the Kick Members permission")),
			Arg.Is<Exception>(e => e!.Message == "kick failed"),
			Arg.Any<Func<object, Exception?, string>>());
		_botStateMock!.Received(1).SetWaitingForModerator(Arg.Any<ulong>(), true);
		await _channelServiceMock!.Received(1).CleanChannelAsync(welcomeChannel, Arg.Any<IReadOnlyCollection<ulong>>());
	}

	/// <summary>
	/// A registration in which the member does not answer the first question in time and is still on the server.
	/// </summary>
	private (IDiscordGuild Guild, IDiscordChannel WelcomeChannel, IDiscordMember Member, IDiscordUser User, IDiscordRole MustReadRulesRole) ArrangeUnansweredRegistration()
	{
		(IDiscordGuild guild, IDiscordChannel welcomeChannel, IDiscordMember member, IDiscordUser user, IDiscordRole mustReadRulesRole) = ArrangeRegistration();
		_messageServiceMock!.AskQuestion(welcomeChannel, user, Arg.Any<string>(), Arg.Any<TimeSpan>(), Arg.Any<MessageSeverity>()).Returns(Task.FromResult<string?>(null));
		guild.GetMemberAsync(user.Id).Returns(member);
		return (guild, welcomeChannel, member, user, mustReadRulesRole);
	}

	[TestMethod]
	public async Task HandleMemberAdded_StopsRegistration_AfterMaxAttemptsWithoutMatchingAccount()
	{
		// Arrange.
		(IDiscordGuild guild, IDiscordChannel welcomeChannel, IDiscordMember member, IDiscordUser user, IDiscordRole mustReadRulesRole) = ArrangeRegistration();
		_messageServiceMock!.AskQuestion(welcomeChannel, user, Arg.Any<string>(), Arg.Any<TimeSpan>(), Arg.Any<MessageSeverity>()).Returns(Task.FromResult<string?>("Unknown"));
		_accountsRepository!.SearchByNameAsync(SearchType.StartsWith, "Unknown").Returns(Task.FromResult<IReadOnlyList<WotbAccountListItem>>([]));

		// Act.
		await _handler!.HandleMemberAdded(_discordClientMock!, guild, member);

		// Assert.
		await _messageServiceMock.Received(1).AskQuestion(welcomeChannel, user, Arg.Any<string>(), Arg.Any<TimeSpan>(), MessageSeverity.Information);
		await _messageServiceMock.Received(GuildMemberEventHandler.MaxRegistrationAttempts - 1).AskQuestion(welcomeChannel, user, Arg.Any<string>(), Arg.Any<TimeSpan>(), MessageSeverity.Warning);
		await welcomeChannel.Received(1).SendMessageAsync(Arg.Any<string>(), EmbedArg.Contains(MessageSeverity.Warning, "Een moderator helpt je"));
		await member.DidNotReceive().GrantRoleAsync(mustReadRulesRole);
		_loggerMock!.Received(1).Log(
			LogLevel.Error,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains("Registration of Tester stopped after 5 attempts: no matching WoTB player name.")),
			null,
			Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task HandleMemberAdded_StopsRegistration_AfterMaxAttemptsWithoutValidChoice()
	{
		// Arrange.
		(IDiscordGuild guild, IDiscordChannel welcomeChannel, IDiscordMember member, IDiscordUser user, IDiscordRole mustReadRulesRole) = ArrangeRegistration();
		_messageServiceMock!.AskQuestion(welcomeChannel, user, Arg.Any<string>(), Arg.Any<TimeSpan>(), Arg.Any<MessageSeverity>()).Returns(Task.FromResult<string?>("Player"));
		_accountsRepository!.SearchByNameAsync(SearchType.StartsWith, "Player").Returns(Task.FromResult<IReadOnlyList<WotbAccountListItem>>(
			[new WotbAccountListItem { Nickname = "Player1", AccountId = 1 }, new WotbAccountListItem { Nickname = "Player2", AccountId = 2 }]));
		_messageServiceMock.WaitForReply(welcomeChannel, user, Arg.Any<string>(), Arg.Any<IReadOnlyList<string>>()).Returns(Task.FromResult(-1));

		// Act.
		await _handler!.HandleMemberAdded(_discordClientMock!, guild, member);

		// Assert.
		await _messageServiceMock.Received(GuildMemberEventHandler.MaxRegistrationAttempts).WaitForReply(welcomeChannel, user, Arg.Any<string>(), Arg.Any<IReadOnlyList<string>>());
		await welcomeChannel.Received(1).SendMessageAsync(Arg.Any<string>(), EmbedArg.Contains(MessageSeverity.Warning, "Een moderator helpt je"));
		await member.DidNotReceive().GrantRoleAsync(mustReadRulesRole);
	}

	private (IDiscordGuild Guild, IDiscordChannel WelcomeChannel, IDiscordMember Member, IDiscordUser User, IDiscordRole MustReadRulesRole) ArrangeRegistration()
	{
		IDiscordChannel rulesChannel = Substitute.For<IDiscordChannel>();
		IDiscordChannel welcomeChannel = Substitute.For<IDiscordChannel>();

		IDiscordGuild guild = Substitute.For<IDiscordGuild>();
		guild.Id.Returns(_options!.Value.ServerId);
		guild.GetChannel(_options.Value.ChannelIds.Rules).Returns(rulesChannel);
		guild.GetChannel(_options.Value.ChannelIds.Welcome).Returns(welcomeChannel);

		IDiscordRole noobRole = Substitute.For<IDiscordRole>();
		guild.GetRole(_options.Value.RoleIds.Noob).Returns(noobRole);
		IDiscordRole mustReadRulesRole = Substitute.For<IDiscordRole>();
		guild.GetRole(_options.Value.RoleIds.MustReadRules).Returns(mustReadRulesRole);

		IDiscordMember member = Substitute.For<IDiscordMember>();
		member.Id.Returns(1000UL);
		member.Username.Returns("Tester");

		IDiscordUser user = Substitute.For<IDiscordUser>();
		user.Username.Returns("Tester");
		_discordClientMock!.GetUserAsync(member.Id).Returns(Task.FromResult(user));

		_botStateMock = Substitute.For<IBotState>();
		_handler!.Register(_discordClientMock, _botStateMock);
		return (guild, welcomeChannel, member, user, mustReadRulesRole);
	}

	[TestMethod]
	public async Task HandleMemberAdded_ShouldPromptSelection_WhenMultipleAccountsFound()
	{
		// Arrange.
		IDiscordChannel rulesChannel = Substitute.For<IDiscordChannel>();
		rulesChannel.Mention.Returns("#regels");

		IDiscordChannel welcomeChannel = Substitute.For<IDiscordChannel>();
		welcomeChannel.SendMessageAsync(Arg.Any<string>(), Arg.Any<IDiscordEmbed>())
			.Returns(Task.FromResult(Substitute.For<IDiscordMessage>()));

		IDiscordGuild guild = Substitute.For<IDiscordGuild>();
		guild.Id.Returns(_options!.Value.ServerId);
		guild.GetChannel(_options.Value.ChannelIds.Rules).Returns(rulesChannel);
		guild.GetChannel(_options.Value.ChannelIds.Welcome).Returns(welcomeChannel);

		IDiscordRole noobRole = Substitute.For<IDiscordRole>();
		noobRole.Id.Returns(_options.Value.RoleIds.Noob);
		guild.GetRole(_options.Value.RoleIds.Noob).Returns(noobRole);

		IDiscordRole mustReadRulesRole = Substitute.For<IDiscordRole>();
		mustReadRulesRole.Id.Returns(_options.Value.RoleIds.MustReadRules);
		guild.GetRole(_options.Value.RoleIds.MustReadRules).Returns(mustReadRulesRole);

		IDiscordMember member = Substitute.For<IDiscordMember>();
		member.Id.Returns(2000UL);
		member.Mention.Returns("@MultiAcc");
		member.DisplayName.Returns("MultiAcc");
		member.Username.Returns("Tester");
		member.Discriminator.Returns("5678");
		member.Roles.Returns([]);
		member.GrantRoleAsync(Arg.Any<IDiscordRole>()).Returns(Task.CompletedTask);
		member.RevokeRoleAsync(Arg.Any<IDiscordRole>()).Returns(Task.CompletedTask);

		IDiscordUser user = Substitute.For<IDiscordUser>();
		user.Mention.Returns("@MultiAcc");
		_discordClientMock!.GetUserAsync(member.Id).Returns(Task.FromResult(user));

		// First AskQuestion returns a name that yields multiple accounts
		_messageServiceMock!.AskQuestion(welcomeChannel, user, Arg.Any<string>(), Arg.Any<TimeSpan>(), Arg.Any<MessageSeverity>())
			.Returns(Task.FromResult<string?>("MultiName"));

		WotbAccountListItem account1 = new()
		{
			Nickname = "MultiName1",
			AccountId = 111
		};
		WotbAccountListItem account2 = new()
		{
			Nickname = "MultiName2",
			AccountId = 222
		};

		_accountsRepository!.SearchByNameAsync(SearchType.StartsWith, "MultiName")
			.Returns(Task.FromResult<IReadOnlyList<WotbAccountListItem>>([account1, account2]));

		// Simulate user selecting the second account
		_messageServiceMock.WaitForReply(welcomeChannel, user, Arg.Any<string>(), Arg.Any<IReadOnlyList<string>>())
			.Returns(Task.FromResult(1)); // 0-based index in handler

		_accountsRepository.GetByIdAsync(account1.AccountId)
			.Returns(Task.FromResult<WotbAccountInfo?>(new WotbAccountInfo
			{
				AccountId = account1.AccountId,
				Nickname = account1.Nickname
			}));
		_clansRepository!.GetAccountClanInfoAsync(account1.AccountId).Returns(Task.FromResult<WotbAccountClanInfo?>(new WotbAccountClanInfo
		{
			Clan = new WotbClanInfo
			{
				Tag = "TAG123",
				Name = "Test Clan"
			}
		}));

		_accountsRepository.GetByIdAsync(account2.AccountId)
			.Returns(Task.FromResult<WotbAccountInfo?>(new WotbAccountInfo
			{
				AccountId = account2.AccountId,
				Nickname = account2.Nickname
			}));
		_clansRepository!.GetAccountClanInfoAsync(account2.AccountId).Returns(Task.FromResult<WotbAccountClanInfo?>(null));

		_userServiceMock!.ChangeMemberNickname(member, Arg.Any<string>())
			.Returns(Task.FromResult(true));

		_channelServiceMock!.CleanChannelAsync(welcomeChannel, member).Returns(Task.CompletedTask);

		IBotState botState = Substitute.For<IBotState>();
		botState.IgnoreEvents.Returns(false);
		_handler!.Register(_discordClientMock, botState);

		// Act.
		await _handler.HandleMemberAdded(_discordClientMock, guild, member);

		// Assert.		
		await _messageServiceMock.Received(1).WaitForReply(welcomeChannel, user, Arg.Any<string>(), Arg.Any<IReadOnlyList<string>>()); // Verify that WaitForReply was called to let the user choose		
		await _userServiceMock.Received().ChangeMemberNickname(member, Arg.Is<string>(s => s!.Contains(account2.Nickname))); // Verify nickname was set to the chosen account
	}

	[TestMethod]
	public async Task HandleMemberAdded_ShouldSetClanTag_WhenClanInfoHasTag()
	{
		// Arrange.
		IDiscordChannel rulesChannel = Substitute.For<IDiscordChannel>();
		rulesChannel.Mention.Returns("#regels");

		IDiscordChannel welcomeChannel = Substitute.For<IDiscordChannel>();
		welcomeChannel.SendMessageAsync(Arg.Any<string>(), Arg.Any<IDiscordEmbed>())
			.Returns(Task.FromResult(Substitute.For<IDiscordMessage>()));

		IDiscordGuild guild = Substitute.For<IDiscordGuild>();
		guild.Id.Returns(_options!.Value.ServerId);
		guild.GetChannel(_options.Value.ChannelIds.Rules).Returns(rulesChannel);
		guild.GetChannel(_options.Value.ChannelIds.Welcome).Returns(welcomeChannel);

		IDiscordRole noobRole = Substitute.For<IDiscordRole>();
		noobRole.Id.Returns(_options.Value.RoleIds.Noob);
		guild.GetRole(_options.Value.RoleIds.Noob).Returns(noobRole);

		IDiscordRole mustReadRulesRole = Substitute.For<IDiscordRole>();
		mustReadRulesRole.Id.Returns(_options.Value.RoleIds.MustReadRules);
		guild.GetRole(_options.Value.RoleIds.MustReadRules).Returns(mustReadRulesRole);

		IDiscordMember member = Substitute.For<IDiscordMember>();
		member.Id.Returns(3000UL);
		member.Mention.Returns("@ClanUser");
		member.DisplayName.Returns("ClanUser");
		member.Username.Returns("Tester");
		member.Discriminator.Returns("9999");
		member.Roles.Returns([]);
		member.GrantRoleAsync(Arg.Any<IDiscordRole>()).Returns(Task.CompletedTask);
		member.RevokeRoleAsync(Arg.Any<IDiscordRole>()).Returns(Task.CompletedTask);

		IDiscordUser user = Substitute.For<IDiscordUser>();
		user.Mention.Returns("@ClanUser");
		_discordClientMock!.GetUserAsync(member.Id).Returns(Task.FromResult(user));

		// AskQuestion returns a name that yields one account
		_messageServiceMock!.AskQuestion(welcomeChannel, user, Arg.Any<string>(), Arg.Any<TimeSpan>(), Arg.Any<MessageSeverity>())
			.Returns(Task.FromResult<string?>("ClanPlayer"));

		WotbAccountListItem account = new()
		{
			Nickname = "ClanPlayer",
			AccountId = 555
		};
		_accountsRepository!.SearchByNameAsync(SearchType.StartsWith, "ClanPlayer")
			.Returns(Task.FromResult<IReadOnlyList<WotbAccountListItem>>([account]));

		_accountsRepository.GetByIdAsync(account.AccountId)
			.Returns(Task.FromResult<WotbAccountInfo?>(new WotbAccountInfo
			{
				AccountId = account.AccountId,
				Nickname = account.Nickname
			}));

		// Clan info with a tag
		_clansRepository!.GetAccountClanInfoAsync(account.AccountId)
			.Returns(Task.FromResult<WotbAccountClanInfo?>(new WotbAccountClanInfo
			{
				Clan = new WotbClanInfo
				{
					Tag = "TAG123",
					Name = "Test Clan"
				}
			}));

		_messageServiceMock.WaitForReply(welcomeChannel, user, Arg.Any<string>(), Arg.Any<IReadOnlyList<string>>())
			.Returns(Task.FromResult(0));

		_userServiceMock!.ChangeMemberNickname(member, Arg.Any<string>())
			.Returns(Task.FromResult(true));

		_channelServiceMock!.CleanChannelAsync(welcomeChannel, member).Returns(Task.CompletedTask);

		IBotState botState = Substitute.For<IBotState>();
		botState.IgnoreEvents.Returns(false);
		_handler!.Register(_discordClientMock, botState);

		// Act.
		await _handler.HandleMemberAdded(_discordClientMock, guild, member);

		// Assert.
		await _userServiceMock.Received()
			.ChangeMemberNickname(member, Arg.Is<string>(s => s!.Contains("[TAG123]")));
	}


	[TestMethod]
	public async Task HandleMemberUpdated_ShouldRenameMember_IfEligible()
	{
		// Arrange.
		IDiscordGuild guild = Substitute.For<IDiscordGuild>();
		guild.Id.Returns(_options!.Value.ServerId);

		IDiscordRole nonNoobRole = Substitute.For<IDiscordRole>();
		nonNoobRole.Id.Returns(999ul);

		IDiscordMember member = Substitute.For<IDiscordMember>();
		member.Roles.Returns([nonNoobRole]);
		member.DisplayName.Returns("OldNickname");

		string nicknameAfter = "NewNickname";

		_userServiceMock!.GetNicknameMatchingClanRole(member).Returns("UpdatedNickname");

		IBotState botState = Substitute.For<IBotState>();
		botState.IgnoreEvents.Returns(false);
		_handler!.Register(_discordClientMock!, botState);

		// Act.
		await _handler.HandleMemberUpdated(guild, member, nicknameAfter);

		// Assert.
		await _userServiceMock.Received().ChangeMemberNickname(member, "UpdatedNickname");
	}

	[TestMethod]
	[DataRow(true, 1)]
	[DataRow(false, 0)]
	public async Task HandleMemberUpdated_ForgetsTheRefusedClanRole_WhenTheMemberHasAClanRole(bool hasClanRole, int expected)
	{
		// Arrange.
		IDiscordGuild guild = Substitute.For<IDiscordGuild>();
		guild.Id.Returns(_options!.Value.ServerId);
		_options.Value.RoleIds.Nlbe = 3331;
		IDiscordRole role = Substitute.For<IDiscordRole>();
		role.Id.Returns(hasClanRole ? 3331UL : 999UL);
		IDiscordMember member = Substitute.For<IDiscordMember>();
		member.Id.Returns(42UL);
		member.Roles.Returns([role]);
		IBotState botState = Substitute.For<IBotState>();
		_handler!.Register(_discordClientMock!, botState);

		// Act.
		await _handler.HandleMemberUpdated(guild, member, nickname: null); // Also without a server nickname.

		// Assert.
		botState.Received(expected).SetRefusedClanRole(42, null);
	}

	[TestMethod]
	public async Task HandleMemberUpdated_LogsAnError_WhenTheNicknameChangeIsNotAllowed()
	{
		// Arrange.
		IDiscordGuild guild = Substitute.For<IDiscordGuild>();
		guild.Id.Returns(_options!.Value.ServerId);

		IDiscordMember member = Substitute.For<IDiscordMember>();
		member.Roles.Returns([Substitute.For<IDiscordRole>()]);
		member.DisplayName.Returns("Player");
		member.Username.Returns("Owner");

		_userServiceMock!.GetNicknameMatchingClanRole(member).Returns("[] Player");
		UnauthorizedAccessException exception = new();
		_userServiceMock.ChangeMemberNickname(member, "[] Player").Returns<bool>(_ => throw exception);
		_handler!.Register(_discordClientMock!, Substitute.For<IBotState>());

		// Act.
		await _handler.HandleMemberUpdated(guild, member, "Player");

		// Assert.
		_loggerMock!.Received(1).Log(
			LogLevel.Error,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains("Not allowed to change the nickname of Owner to [] Player")),
			exception,
			Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task HandleMemberUpdated_ShouldSkip_WhenMemberIsNoob()
	{
		// Arrange.
		IDiscordGuild guild = Substitute.For<IDiscordGuild>();
		guild.Id.Returns(_options!.Value.ServerId);

		ulong noobRoleId = _options!.Value.RoleIds.Noob;
		IDiscordRole noobRole = Substitute.For<IDiscordRole>();
		noobRole.Id.Returns(noobRoleId);

		IDiscordMember member = Substitute.For<IDiscordMember>();
		member.Roles.Returns([noobRole]);

		string nicknameAfter = "Nickname";

		IBotState botState = Substitute.For<IBotState>();
		botState.IgnoreEvents.Returns(false);
		_handler!.Register(_discordClientMock!, botState);

		// Act.
		await _handler.HandleMemberUpdated(guild, member, nicknameAfter);

		// Assert.
		await _userServiceMock!.DidNotReceive().ChangeMemberNickname(Arg.Any<IDiscordMember>(), Arg.Any<string>());
	}

	[TestMethod]
	[DataRow(true, null)]
	[DataRow(true, "")]
	[DataRow(false, "[NLBE] Player")]
	public async Task HandleMemberUpdated_ShouldSkip_WhenNoServerNicknameOrNoRoles(bool hasRoles, string? nickname)
	{
		// Arrange.
		IDiscordGuild guild = Substitute.For<IDiscordGuild>();
		guild.Id.Returns(_options!.Value.ServerId);

		IDiscordMember member = Substitute.For<IDiscordMember>();
		member.Roles.Returns(hasRoles ? [Substitute.For<IDiscordRole>()] : []);
		member.DisplayName.Returns("Player");

		_handler!.Register(_discordClientMock!, Substitute.For<IBotState>());

		// Act.
		await _handler.HandleMemberUpdated(guild, member, nickname);

		// Assert.
		_userServiceMock!.DidNotReceiveWithAnyArgs().GetNicknameMatchingClanRole(default!);
		await _userServiceMock!.DidNotReceiveWithAnyArgs().ChangeMemberNickname(default!, default!);
	}

	[TestMethod]
	public async Task HandleMemberUpdated_ShouldNotRename_WhenNicknameAlreadyMatchesClanRole()
	{
		// Arrange.
		IDiscordGuild guild = Substitute.For<IDiscordGuild>();
		guild.Id.Returns(_options!.Value.ServerId);

		IDiscordMember member = Substitute.For<IDiscordMember>();
		member.Roles.Returns([Substitute.For<IDiscordRole>()]);
		member.DisplayName.Returns("[NLBE] Player");
		_userServiceMock!.GetNicknameMatchingClanRole(member).Returns("[NLBE] Player");

		_handler!.Register(_discordClientMock!, Substitute.For<IBotState>());

		// Act.
		await _handler.HandleMemberUpdated(guild, member, "[NLBE] Player");

		// Assert.
		await _userServiceMock.DidNotReceiveWithAnyArgs().ChangeMemberNickname(default!, default!);
		_loggerMock!.Received(1).Log(
			LogLevel.Debug,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o.ToString()!.Contains("already follows the server rules")),
			null,
			Arg.Any<Func<object, Exception?, string>>());
	}

	#region Removed clan tag

	private const ulong NlbeRoleId = 7001;
	private const ulong Nlbe2RoleId = 7002;
	private const ulong MembersRoleId = 7003;
	private const ulong BotNotificationsChannelId = 7004;
	private static readonly string[] ClanTagReportColumns = ["Lid", "Oude bijnaam", "Nieuwe bijnaam"];

	[TestMethod]
	[DataRow("[NLBE] Test_Player", "NLBE")]
	[DataRow("[NLBE2] Test_Player", "NLBE2")]
	[DataRow("[NLBE Test_Player", "NLBE")]
	public async Task HandleMemberUpdated_SetsTheRealClanTagAndExplainsIt_WhenAnNlbeTagIsRemoved(string nickname, string removedTag)
	{
		// Arrange.
		(IDiscordGuild guild, IDiscordMember member, IDiscordChannel botNotificationsChannel) = ArrangeClanTagMember(nickname);
		_userServiceMock!.GetExpectedNicknameAsync("Test_Player").Returns("[_TAG_] Test_Player");

		// Act.
		await _handler!.HandleMemberUpdated(guild, member, nickname);

		// Assert.
		await _userServiceMock.Received(1).ChangeMemberNickname(member, "[_TAG_] Test_Player");
		await _userServiceMock.ReceivedWithAnyArgs(1).ChangeMemberNickname(default!, default!);
		await member.Received(1).SendMessageAsync(
			"Hallo \\[\\_TAG\\_\\] Test\\_Player,\n\n" +
			$"De bot heeft de clantag **[{removedTag}]** uit je bijnaam gehaald. Volgens de regels is je bijnaam **\\[CLAN-NAAM\\] WOTB-NAAM**, met de clan waar je in zit, of **\\[\\] WOTB-NAAM** als je niet in een clan zit. " +
			$"De tag [{removedTag}] is alleen voor leden met de clanrol, en die heb je op dit moment niet. " +
			"Je bijnaam is nu **\\[\\_TAG\\_\\] Test\\_Player**.\n\n" +
			$"Hoor je bij **[{removedTag}]**? Vraag dan een moderator om je in het spel aan de clan toe te voegen en je de clanrol op Discord te geven. Daarna zet de bot de tag er vanzelf bij. Zo niet, dan hoef je niets te doen.\n" +
			"Voor meer informatie, zie het #regels kanaal.");
		EmbedOptions report = GetClanTagReport(botNotificationsChannel);
		Assert.AreEqual("Clantag verwijderd (1)", report.Title);
		Assert.AreEqual(MessageSeverity.Information, report.Severity);
		Assert.AreEqual($"Dit lid had de clantag [{removedTag}] in de bijnaam, maar niet de bijbehorende clanrol. De bot heeft de tag verwijderd: volgens de regels toont een bijnaam de clan waar iemand in zit. " +
			"Het lid kreeg een privébericht met uitleg. Hoort het lid wel bij de clan? Voeg de speler dan in het spel toe aan de clan en geef de clanrol op Discord.", report.Description);
		Assert.AreEqual("Clantagcontrole · 14-12-2026 08:00", report.Footer);
		CollectionAssert.AreEqual(ClanTagReportColumns, report.Fields.Select(field => field.Name).ToArray());
		CollectionAssert.AreEqual(new[] { "<@42>", MemberReport.Text(nickname), MemberReport.Text("[_TAG_] Test_Player") }, report.Fields.Select(field => field.Value).ToArray());
	}

	[TestMethod]
	public async Task HandleMemberUpdated_LeavesTheTagEmpty_WhenThePlayerIsInTheNlbeClanWithoutTheRole()
	{
		// Arrange.
		(IDiscordGuild guild, IDiscordMember member, IDiscordChannel botNotificationsChannel) = ArrangeClanTagMember("[NLBE] TestPlayer");
		_userServiceMock!.GetExpectedNicknameAsync("TestPlayer").Returns("[NLBE] TestPlayer");

		// Act.
		await _handler!.HandleMemberUpdated(guild, member, "[NLBE] TestPlayer");

		// Assert.
		await _userServiceMock.Received(1).ChangeMemberNickname(member, "[] TestPlayer");
		await member.Received(1).SendMessageAsync(Arg.Is<string>(text => text!.StartsWith("Hallo TestPlayer,") && text.Contains("Je bijnaam is nu **\\[\\] TestPlayer**.")));
		Assert.AreEqual(MemberReport.Text("[] TestPlayer"), GetClanTagReport(botNotificationsChannel).Fields[2].Value);
	}

	[TestMethod]
	[DataRow(false)]
	[DataRow(true)]
	public async Task HandleMemberUpdated_LeavesTheTagEmptyAndLogsWhy_WhenTheRealClanTagIsUnknown(bool lookupFails)
	{
		// Arrange.
		(IDiscordGuild guild, IDiscordMember member, IDiscordChannel botNotificationsChannel) = ArrangeClanTagMember("[NLBE] TestPlayer");
		InvalidOperationException exception = new("API error");
		_userServiceMock!.GetExpectedNicknameAsync("TestPlayer").Returns<string?>(_ => lookupFails ? throw exception : null);

		// Act.
		await _handler!.HandleMemberUpdated(guild, member, "[NLBE] TestPlayer");

		// Assert.
		await _userServiceMock.Received(1).ChangeMemberNickname(member, "[] TestPlayer");
		await member.ReceivedWithAnyArgs(1).SendMessageAsync(default!);
		Assert.AreEqual(MemberReport.Text("[] TestPlayer"), GetClanTagReport(botNotificationsChannel).Fields[2].Value);
		_loggerMock!.Received(1).Log(
			lookupFails ? LogLevel.Warning : LogLevel.Information,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o.ToString()!.Contains("without a clan tag")),
			lookupFails ? exception : null,
			Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task HandleMemberUpdated_LeavesTheTagEmptyWithoutALookup_WhenThereIsNoPlayerName()
	{
		// Arrange.
		(IDiscordGuild guild, IDiscordMember member, IDiscordChannel botNotificationsChannel) = ArrangeClanTagMember("[NLBE]");

		// Act.
		await _handler!.HandleMemberUpdated(guild, member, "[NLBE]");

		// Assert.
		await _userServiceMock!.DidNotReceiveWithAnyArgs().GetExpectedNicknameAsync(default!);
		await _userServiceMock!.Received(1).ChangeMemberNickname(member, "[]");
		Assert.AreEqual(MemberReport.Text("[]"), GetClanTagReport(botNotificationsChannel).Fields[2].Value);
	}

	[TestMethod]
	public async Task HandleMemberUpdated_ReportsAWarning_WhenThePrivateMessageCannotBeSent()
	{
		// Arrange.
		(IDiscordGuild guild, IDiscordMember member, IDiscordChannel botNotificationsChannel) = ArrangeClanTagMember("[NLBE] TestPlayer");
		InvalidOperationException exception = new("Blocked");
		member.SendMessageAsync(Arg.Any<string>()).Returns<IDiscordMessage>(_ => throw exception);

		// Act.
		await _handler!.HandleMemberUpdated(guild, member, "[NLBE] TestPlayer");

		// Assert.
		EmbedOptions report = GetClanTagReport(botNotificationsChannel);
		Assert.AreEqual(MessageSeverity.Warning, report.Severity);
		Assert.AreEqual("Dit lid had de clantag [NLBE] in de bijnaam, maar niet de bijbehorende clanrol. De bot heeft de tag verwijderd: volgens de regels toont een bijnaam de clan waar iemand in zit. " +
			"Het privébericht met uitleg kon niet verstuurd worden; leg het zelf uit. Hoort het lid wel bij de clan? Voeg de speler dan in het spel toe aan de clan en geef de clanrol op Discord.", report.Description);
		_loggerMock!.Received(1).Log(
			LogLevel.Warning,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o.ToString()!.Contains("Could not send a private message") && !o.ToString()!.Contains("registration")),
			exception,
			Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	[DataRow("[NLBE] TestPlayer", "[NLBE2] TestPlayer")]
	[DataRow("TestPlayer", "[NLBE2] TestPlayer")]
	public async Task HandleMemberUpdated_ExplainsNothing_WhenTheMemberHasAClanRole(string nickname, string expected)
	{
		// Arrange.
		(IDiscordGuild guild, IDiscordMember member, IDiscordChannel _) = ArrangeClanTagMember(nickname, Nlbe2RoleId);

		// Act.
		await _handler!.HandleMemberUpdated(guild, member, nickname);

		// Assert.
		await _userServiceMock!.Received(1).ChangeMemberNickname(member, expected);
		await _userServiceMock!.DidNotReceiveWithAnyArgs().GetExpectedNicknameAsync(default!);
		await AssertNothingExplained(member);
	}

	[TestMethod]
	public async Task HandleMemberUpdated_ExplainsNothing_WhenOnlyTrailingSpacesAreRemoved()
	{
		// Arrange.
		(IDiscordGuild guild, IDiscordMember member, IDiscordChannel _) = ArrangeClanTagMember("[TAG] TestPlayer ");

		// Act.
		await _handler!.HandleMemberUpdated(guild, member, "[TAG] TestPlayer ");

		// Assert.
		await _userServiceMock!.Received(1).ChangeMemberNickname(member, "[TAG] TestPlayer");
		await AssertNothingExplained(member);
	}

	[TestMethod]
	[DataRow(false)]
	[DataRow(true)]
	public async Task HandleMemberUpdated_ExplainsNothing_WhenTheTagCouldNotBeRemoved(bool notAllowed)
	{
		// Arrange.
		(IDiscordGuild guild, IDiscordMember member, IDiscordChannel _) = ArrangeClanTagMember("[NLBE] TestPlayer");
		UnauthorizedAccessException exception = new();
		_userServiceMock!.ChangeMemberNickname(member, Arg.Any<string>()).Returns(_ => notAllowed ? throw exception : false);

		// Act.
		await _handler!.HandleMemberUpdated(guild, member, "[NLBE] TestPlayer");

		// Assert.
		await _userServiceMock.Received(1).ChangeMemberNickname(member, "[] TestPlayer");
		await AssertNothingExplained(member);
		_loggerMock!.Received(notAllowed ? 1 : 0).Log(
			LogLevel.Error,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o.ToString()!.Contains("Not allowed to change the nickname")),
			exception,
			Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task HandleMemberUpdated_DoesNothingMore_WhenDiscordReportsTheBotsOwnChange()
	{
		// Arrange.
		(IDiscordGuild guild, IDiscordMember member, IDiscordChannel botNotificationsChannel) = ArrangeClanTagMember("[NLBE] TestPlayer");
		_userServiceMock!.GetExpectedNicknameAsync("TestPlayer").Returns("[TAG] TestPlayer");
		await _handler!.HandleMemberUpdated(guild, member, "[NLBE] TestPlayer");

		// Act.
		await _handler.HandleMemberUpdated(guild, member, "[TAG] TestPlayer");

		// Assert.
		await _userServiceMock.ReceivedWithAnyArgs(1).ChangeMemberNickname(default!, default!);
		await member.ReceivedWithAnyArgs(1).SendMessageAsync(default!);
		_ = GetClanTagReport(botNotificationsChannel); // Exactly one.
	}

	[TestMethod]
	public async Task HandleMemberUpdated_ExplainsOnce_WhenASecondUpdateArrivesDuringTheRemoval()
	{
		// Arrange.
		(IDiscordGuild guild, IDiscordMember member, IDiscordChannel botNotificationsChannel) = ArrangeClanTagMember("[NLBE] TestPlayer");
		TaskCompletionSource<string?> lookup = new();
		_userServiceMock!.GetExpectedNicknameAsync("TestPlayer").Returns(lookup.Task);
		Task first = _handler!.HandleMemberUpdated(guild, member, "[NLBE] TestPlayer");

		// Act.
		Task second = _handler.HandleMemberUpdated(guild, member, "[NLBE] TestPlayer");
		lookup.SetResult("[TAG] TestPlayer");
		await Task.WhenAll(first, second);

		// Assert.
		await _userServiceMock.ReceivedWithAnyArgs(1).ChangeMemberNickname(default!, default!);
		await member.ReceivedWithAnyArgs(1).SendMessageAsync(default!);
		_ = GetClanTagReport(botNotificationsChannel); // Exactly one.
	}

	/// <summary>
	/// A member with the Members role and the given clan roles. The clan role rule is the real one, and a changed nickname shows in
	/// the display name, as on Discord.
	/// </summary>
	private (IDiscordGuild Guild, IDiscordMember Member, IDiscordChannel BotNotificationsChannel) ArrangeClanTagMember(string nickname, params ulong[] clanRoleIds)
	{
		_options!.Value.ChannelIds.BotNotifications = BotNotificationsChannelId;
		_options.Value.RoleIds.Nlbe = NlbeRoleId;
		_options.Value.RoleIds.Nlbe2 = Nlbe2RoleId;
		UserService userService = new(Substitute.For<ILogger<UserService>>(), _messageServiceMock!, _accountsRepository!, _clansRepository!, _options, _timeProvider!);

		IDiscordMember member = CreateMember(42, "test_account", [MembersRoleId, .. clanRoleIds]);

		foreach (IDiscordRole role in member.Roles.ToList())
		{
			string roleName = role.Id == Nlbe2RoleId ? "NLBE2" : "Leden";
			role.Name.Returns(roleName);
		}

		string displayName = nickname;
		member.DisplayName.Returns(_ => displayName);
		member.Mention.Returns("<@42>");
		_userServiceMock!.GetNicknameMatchingClanRole(member).Returns(_ => userService.GetNicknameMatchingClanRole(member));
		_userServiceMock.ApplyClanRole(member, Arg.Any<string>()).Returns(call => userService.ApplyClanRole(member, call.ArgAt<string>(1)));
		_userServiceMock.GetExpectedNicknameAsync(Arg.Any<string>()).Returns((string?) null);
		_userServiceMock.ChangeMemberNickname(member, Arg.Any<string>()).Returns(call =>
		{
			displayName = call.ArgAt<string>(1);
			return true;
		});

		IDiscordChannel botNotificationsChannel = Substitute.For<IDiscordChannel>();
		IDiscordGuild guild = Substitute.For<IDiscordGuild>();
		guild.Id.Returns(_options.Value.ServerId);
		guild.GetChannel(BotNotificationsChannelId).Returns(botNotificationsChannel);
		_handler!.Register(_discordClientMock!, Substitute.For<IBotState>());
		return (guild, member, botNotificationsChannel);
	}

	private EmbedOptions GetClanTagReport(IDiscordChannel botNotificationsChannel)
	{
		object?[] arguments = _messageServiceMock!.ReceivedCalls().Single(call => call.GetMethodInfo().Name == nameof(IMessageService.CreateEmbed)).GetArguments();
		Assert.AreSame(botNotificationsChannel, arguments[0]);
		return (EmbedOptions) arguments[1]!;
	}

	private async Task AssertNothingExplained(IDiscordMember member)
	{
		await member.DidNotReceiveWithAnyArgs().SendMessageAsync(default!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().CreateEmbed(default!, default!);
	}

	#endregion

	[TestMethod]
	public async Task HandleMemberRemoved_ShouldNotLog_WhenEventIgnoredOrWrongServer()
	{
		// Arrange.
		IDiscordGuild guild = Substitute.For<IDiscordGuild>();
		guild.Id.Returns(123ul); // Doesn't match options.ServerId
		IDiscordMember member = Substitute.For<IDiscordMember>();

		IBotState botState = Substitute.For<IBotState>();
		botState.IgnoreEvents.Returns(false);
		_handler!.Register(_discordClientMock!, botState);

		// Act.
		await _handler!.HandleMemberRemoved(guild, member);

		// Assert.
		await _messageServiceMock!.DidNotReceive().CreateEmbed(Arg.Any<IDiscordChannel>(), Arg.Any<EmbedOptions>());
	}

	[TestMethod]
	public async Task HandleMemberRemoved_ShouldLogError_IfOldMembersChannelIsNull()
	{
		// Arrange.
		IDiscordGuild guild = Substitute.For<IDiscordGuild>();
		guild.Id.Returns(_options!.Value.ServerId);
		guild.GetChannel(_options!.Value.ChannelIds.OldMembers).Returns((IDiscordChannel?) null);

		IDiscordMember member = Substitute.For<IDiscordMember>();
		member.Username.Returns("Leaver");

		IBotState botState = Substitute.For<IBotState>();
		botState.IgnoreEvents.Returns(false);
		_handler!.Register(_discordClientMock!, botState);

		// Act.
		await _handler!.HandleMemberRemoved(guild, member);

		// Assert.
		_loggerMock!.Received().Log(
			LogLevel.Error,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains("Old Members channel is missing; the action is skipped. Check its configured ID.")),
			null,
			Arg.Any<Func<object, Exception?, string>>()
		);
		_loggerMock!.Received(1).Log(
			LogLevel.Information,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains("Member Leaver") && o.ToString()!.Contains("left the server")),
			null,
			Arg.Any<Func<object, Exception?, string>>()
		);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().CreateEmbed(default!, default!);
		botState.Received(1).ForgetMember(member.Id);
	}

	[TestMethod]
	public async Task HandleMemberRemoved_ShouldCleanWelkomChannel_IfMemberHasNoobRole()
	{
		// Arrange.		
		IDiscordChannel welcomeChannel = Substitute.For<IDiscordChannel>();
		welcomeChannel.SendMessageAsync(Arg.Any<string>(), Arg.Any<IDiscordEmbed>()).Returns(Task.FromResult(Substitute.For<IDiscordMessage>()));

		IDiscordGuild guild = Substitute.For<IDiscordGuild>();
		guild.Id.Returns(_options!.Value.ServerId);
		guild.GetChannel(_options.Value.ChannelIds.Welcome).Returns(welcomeChannel);

		IDiscordMember member = Substitute.For<IDiscordMember>();
		IDiscordRole role = Substitute.For<IDiscordRole>();
		ulong noobRoleId = _options!.Value.RoleIds.Noob;
		role.Id.Returns(noobRoleId);
		member.Roles.Returns([role]);
		guild.Roles.Returns(new Dictionary<ulong, IDiscordRole> { { noobRoleId, role } });

		IBotState botState = Substitute.For<IBotState>();
		botState.IgnoreEvents.Returns(false);
		_handler!.Register(_discordClientMock!, botState);

		// Act.
		await _handler!.HandleMemberRemoved(guild, member);

		// Assert.
		await _channelServiceMock!.Received(1).CleanChannelAsync(welcomeChannel, member);
	}

	[TestMethod]
	public async Task HandleMemberRemoved_ShouldSendEmbed_WhenAllDataPresent()
	{
		// Arrange.
		IDiscordChannel oldMembersChannel = Substitute.For<IDiscordChannel>();
		IDiscordGuild guild = Substitute.For<IDiscordGuild>();
		guild.Id.Returns(_options!.Value.ServerId);
		guild.GetChannel(_options!.Value.ChannelIds.OldMembers).Returns(oldMembersChannel);

		IDiscordMember member = Substitute.For<IDiscordMember>();
		member.Username.Returns("alex");
		member.Discriminator.Returns("1234");
		member.DisplayName.Returns("[TAG] Alex_1");
		member.Id.Returns(100ul);

		IDiscordRole role = Substitute.For<IDiscordRole>();
		role.Id.Returns(999ul);
		role.Name.Returns("Contributor");
		IDiscordRole role2 = Substitute.For<IDiscordRole>();
		role2.Id.Returns(888ul);
		role2.Name.Returns("Reader");

		guild.Roles.Returns(new Dictionary<ulong, IDiscordRole> { { 999ul, role }, { 888ul, role2 } });
		member.Roles.Returns([role, role2]);

		IBotState botState = Substitute.For<IBotState>();
		botState.IgnoreEvents.Returns(false);
		_handler!.Register(_discordClientMock!, botState);

		// Act.
		await _handler!.HandleMemberRemoved(guild, member);

		// Assert.
		await _messageServiceMock!.Received(1).CreateEmbed(oldMembersChannel, Arg.Is<EmbedOptions>(embed =>
			embed!.Title == @"\[TAG\] Alex\_1 heeft de server verlaten" &&
			embed.Fields.Any(f => f.Name == "Gebruiker:" && f.Value == "alex#1234") &&
			embed.Fields.Any(f => f.Name == "GebruikersID:" && f.Value == 100ul.ToString()) &&
			embed.Fields.Any(f => f.Name == "Bijnaam:" && f.Value == "[TAG] Alex_1") &&
			embed.Fields.Any(f => f.Name == "Rollen:" && f.Value == "Contributor, Reader")
		));
	}

	[TestMethod]
	public async Task HandleMemberRemoved_PostsNoDepartureMessage_WhenTheMemberIsABot()
	{
		// Arrange.
		(IDiscordGuild guild, IDiscordMember member) = ArrangeDeparture(out _);
		member.IsBot.Returns(true);

		// Act.
		await _handler!.HandleMemberRemoved(guild, member);

		// Assert.
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().CreateEmbed(default!, default!);
		_botStateMock!.Received(1).SetRegistrationStarted(member.Id, null);
	}

	[TestMethod]
	public async Task HandleMemberRemoved_LogsAnError_WhenTheBotHasNoAccessToTheOldMembersChannel()
	{
		// Arrange.
		(IDiscordGuild guild, IDiscordMember member) = ArrangeDeparture(out IDiscordChannel oldMembersChannel);
		_messageServiceMock!.CreateEmbed(oldMembersChannel, Arg.Any<EmbedOptions>()).Returns<Task<IDiscordMessage>>(_ => throw new UnauthorizedAccessException("403"));

		// Act.
		await _handler!.HandleMemberRemoved(guild, member);

		// Assert.
		_loggerMock!.Received(1).Log(
			LogLevel.Error,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains("Could not post the departure of alex in the OldMembers channel")),
			Arg.Is<Exception>(e => e!.Message == "403"),
			Arg.Any<Func<object, Exception?, string>>());
	}

	/// <summary>
	/// A member without roles leaving the server, with the OldMembers and welcome channels present.
	/// </summary>
	private (IDiscordGuild Guild, IDiscordMember Member) ArrangeDeparture(out IDiscordChannel oldMembersChannel)
	{
		oldMembersChannel = Substitute.For<IDiscordChannel>();
		IDiscordGuild guild = Substitute.For<IDiscordGuild>();
		guild.Id.Returns(_options!.Value.ServerId);
		guild.GetChannel(_options.Value.ChannelIds.OldMembers).Returns(oldMembersChannel);
		guild.GetChannel(_options.Value.ChannelIds.Welcome).Returns(Substitute.For<IDiscordChannel>());
		guild.Roles.Returns(new Dictionary<ulong, IDiscordRole>());

		IDiscordMember member = Substitute.For<IDiscordMember>();
		member.Username.Returns("alex");
		member.Id.Returns(100ul);
		member.Roles.Returns([]);

		_botStateMock = Substitute.For<IBotState>();
		_handler!.Register(_discordClientMock!, _botStateMock);
		return (guild, member);
	}

	[TestMethod]
	[DataRow(false, true, DisplayName = "Comes online")]
	[DataRow(true, true, DisplayName = "Changes status while online")]
	[DataRow(true, false, DisplayName = "Goes offline")]
	public async Task HandlePresenceUpdated_RecordsWhenTheMemberWasOnline(bool wasOnline, bool isOnline)
	{
		// Arrange.
		IDiscordGuild guild = Substitute.For<IDiscordGuild>();
		guild.Id.Returns(_options!.Value.ServerId);
		IBotState botState = Substitute.For<IBotState>();
		_handler!.Register(_discordClientMock!, botState);

		// Act.
		await _handler.HandlePresenceUpdated(guild, 42, isBot: false, wasOnline, isOnline);

		// Assert.
		botState.Received(1).SetLastOnline(42, Now);
	}

	[TestMethod]
	[DataRow(true, true, DisplayName = "A bot")]
	[DataRow(false, false, DisplayName = "Stays offline")]
	public async Task HandlePresenceUpdated_RecordsNothing_WhenItIsABotOrTheMemberStaysOffline(bool isBot, bool isOnline)
	{
		// Arrange.
		IDiscordGuild guild = Substitute.For<IDiscordGuild>();
		guild.Id.Returns(_options!.Value.ServerId);
		IBotState botState = Substitute.For<IBotState>();
		_handler!.Register(_discordClientMock!, botState);

		// Act.
		await _handler.HandlePresenceUpdated(guild, 42, isBot, wasOnline: false, isOnline);

		// Assert.
		botState.DidNotReceiveWithAnyArgs().SetLastOnline(default, default);
	}

	[TestMethod]
	public async Task HandlePresenceUpdated_RecordsNothing_ForAnotherServer()
	{
		// Arrange.
		IDiscordGuild guild = Substitute.For<IDiscordGuild>();
		guild.Id.Returns(999UL);
		IBotState botState = Substitute.For<IBotState>();
		_handler!.Register(_discordClientMock!, botState);

		// Act.
		await _handler.HandlePresenceUpdated(guild, 42, isBot: false, wasOnline: false, isOnline: true);

		// Assert.
		botState.DidNotReceiveWithAnyArgs().SetLastOnline(default, default);
	}

	#region CatchUpRegistrations

	private const ulong OtherRoleId = 777;

	[TestMethod]
	public async Task HandleMemberAdded_RemembersTheMemberWaitsForAModerator_WhenTheRegistrationStops()
	{
		// Arrange.
		(IDiscordGuild guild, IDiscordChannel welcomeChannel, IDiscordMember member, IDiscordUser user, _) = ArrangeRegistration();
		user.Id.Returns(1000UL);
		_messageServiceMock!.AskQuestion(welcomeChannel, user, Arg.Any<string>(), Arg.Any<TimeSpan>(), Arg.Any<MessageSeverity>()).Returns(Task.FromResult<string?>("Unknown"));
		_accountsRepository!.SearchByNameAsync(SearchType.StartsWith, "Unknown").Returns(Task.FromResult<IReadOnlyList<WotbAccountListItem>>([]));

		// Act.
		await _handler!.HandleMemberAdded(_discordClientMock!, guild, member);

		// Assert.
		_botStateMock!.Received(1).SetWaitingForModerator(1000UL, true);
	}

	[TestMethod]
	public async Task CatchUpRegistrations_WelcomesNewMembers_ResumesStartedRegistrationsSilently_AndListsMembersWhoWaitedTooLong()
	{
		// Arrange.
		(IDiscordGuild guild, IDiscordChannel welcomeChannel, IDiscordMember joinedWhileOffline, IDiscordUser user, _) = ArrangeRegistration();
		IDiscordChannel botNotificationsChannel = ArrangeBotNotificationsChannel(guild);
		joinedWhileOffline.Roles.Returns([]);
		joinedWhileOffline.JoinedAt.Returns(Now.AddHours(-1));

		IDiscordMember interrupted = CreateMember(1001, "Interrupted", _options!.Value.RoleIds.Noob);
		IDiscordUser interruptedUser = Substitute.For<IDiscordUser>();
		_discordClientMock!.GetUserAsync(interrupted.Id).Returns(Task.FromResult(interruptedUser));
		_botStateMock!.GetRegistrationStarted(interrupted.Id).Returns(Now.AddHours(-2));

		IDiscordMember old = CreateMember(1004, "Old", _options.Value.RoleIds.Noob);
		old.JoinedAt.Returns(new DateTimeOffset(2023, 1, 20, 20, 5, 50, TimeSpan.Zero));
		old.Mention.Returns("<@1004>");

		IDiscordMember member = CreateMember(1002, "Member", OtherRoleId);
		IDiscordMember bot = CreateMember(1003, "Bot", true);
		guild.GetAllMembersAsync().Returns([joinedWhileOffline, interrupted, old, member, bot]);
		_botStateMock.GetMembersWaitingForModerator().Returns([]);
		_botStateMock.GetMembersRegistering().Returns([]);
		welcomeChannel.GetMessagesAsync().Returns(Task.FromResult<IReadOnlyList<IDiscordMessage>>([]));
		_messageServiceMock!.AskQuestion(welcomeChannel, Arg.Any<IDiscordUser>(), Arg.Any<string>(), Arg.Any<TimeSpan>(), Arg.Any<MessageSeverity>()).Returns(Task.FromResult<string?>(string.Empty));
		_messageServiceMock.WaitForAnswer(welcomeChannel, Arg.Any<IDiscordUser>(), Arg.Any<TimeSpan>()).Returns(Task.FromResult<string?>(string.Empty));

		// Act.
		await _handler!.CatchUpRegistrations(_discordClientMock, guild);
		await _handler.ResumedRegistrations;

		// Assert.
		await _messageServiceMock.Received(1).AskQuestion(welcomeChannel, user, Arg.Any<string>(), TimeSpan.FromDays(1), Arg.Any<MessageSeverity>());
		await joinedWhileOffline.Received(1).GrantRoleAsync(Arg.Any<IDiscordRole>());
		_botStateMock.Received(1).SetRegistrationStarted(joinedWhileOffline.Id, Now);
		await welcomeChannel.Received(1).SendMessageAsync(Arg.Any<string>(), EmbedArg.Contains(MessageSeverity.Information, "Welkom op de NLBE Discord-server"));

		await _messageServiceMock.Received(1).WaitForAnswer(welcomeChannel, interruptedUser, TimeSpan.FromHours(22));
		await _messageServiceMock.DidNotReceive().AskQuestion(welcomeChannel, interruptedUser, Arg.Any<string>(), Arg.Any<TimeSpan>(), Arg.Any<MessageSeverity>());
		await interrupted.DidNotReceiveWithAnyArgs().GrantRoleAsync(default!);
		await welcomeChannel.DidNotReceive().SendMessageAsync(Arg.Any<string>(), EmbedArg.Contains(MessageSeverity.Warning, "Door een storing"));

		await _messageServiceMock.Received(1).CreateEmbed(botNotificationsChannel, Arg.Is<EmbedOptions>(embed => embed.Title == "Registratie niet afgerond (1)" &&
			embed.Description.Contains("overweeg ze van de server te verwijderen") &&
			embed.Severity == MessageSeverity.Warning &&
			embed.Fields.Select(field => field.Value).SequenceEqual(new[] { "<@1004>", "20-01-2023", "1423" })), null);
		_botStateMock.Received(1).SetWaitingForModerator(old.Id, true);
		await _channelServiceMock!.Received(1).CleanChannelAsync(welcomeChannel, Arg.Is<IReadOnlyCollection<ulong>>(ids => ids.SequenceEqual(OldWelcomeMessageIds)));
		await _messageServiceMock.DidNotReceive().AskQuestion(Arg.Any<IDiscordChannel>(), Arg.Is<IDiscordUser>(u => u.Id == old.Id), Arg.Any<string>(), Arg.Any<TimeSpan>(), Arg.Any<MessageSeverity>());
	}

	[TestMethod]
	public async Task CatchUpRegistrations_AsksAgain_WhenTheMemberPostedWhileTheRegistrationWasInterrupted()
	{
		// Arrange.
		(IDiscordGuild guild, IDiscordChannel welcomeChannel, IDiscordMember member, IDiscordUser user, _) = ArrangeRegistration();
		member.Roles.Returns([]);
		_botStateMock!.GetRegistrationStarted(member.Id).Returns(Now.AddHours(-2));
		_botStateMock.GetMembersWaitingForModerator().Returns([]);
		_botStateMock.GetMembersRegistering().Returns([1000UL]);
		guild.GetAllMembersAsync().Returns([member]);

		IDiscordUser author = Substitute.For<IDiscordUser>();
		author.Id.Returns(1000UL);
		IDiscordMessage answer = Substitute.For<IDiscordMessage>();
		answer.Author.Returns(author);
		answer.CreationTimestamp.Returns(Now.AddHours(-1));
		welcomeChannel.GetMessagesAsync().Returns(Task.FromResult<IReadOnlyList<IDiscordMessage>>([answer]));
		_messageServiceMock!.AskQuestion(welcomeChannel, user, Arg.Any<string>(), Arg.Any<TimeSpan>(), Arg.Any<MessageSeverity>()).Returns(Task.FromResult<string?>(string.Empty));

		// Act.
		await _handler!.CatchUpRegistrations(_discordClientMock!, guild);
		await _handler.ResumedRegistrations;

		// Assert.
		await welcomeChannel.Received(1).SendMessageAsync(Arg.Any<string>(), EmbedArg.Contains(MessageSeverity.Warning, "Door een storing van de bot is je antwoord niet verwerkt"));
		await _messageServiceMock.Received(1).AskQuestion(welcomeChannel, user, Arg.Any<string>(), TimeSpan.FromDays(1), Arg.Any<MessageSeverity>());
		await _messageServiceMock.DidNotReceiveWithAnyArgs().WaitForAnswer(default!, default!, default);
		await member.DidNotReceiveWithAnyArgs().GrantRoleAsync(default!);
	}

	[TestMethod]
	public async Task CatchUpRegistrations_RemovesTheMemberWithoutWaiting_WhenTheDeadlinePassedWhileTheBotWasOffline()
	{
		// Arrange.
		(IDiscordGuild guild, IDiscordChannel welcomeChannel, IDiscordMember member, IDiscordUser user, _) = ArrangeRegistration();
		member.Roles.Returns([]);
		user.Id.Returns(1000UL);
		_botStateMock!.GetRegistrationStarted(member.Id).Returns(Now.AddDays(-2));
		_botStateMock.GetMembersWaitingForModerator().Returns([]);
		_botStateMock.GetMembersRegistering().Returns([1000UL]);
		guild.GetAllMembersAsync().Returns([member]);
		guild.GetMemberAsync(user.Id).Returns(Task.FromResult<IDiscordMember?>(member));
		welcomeChannel.GetMessagesAsync().Returns(Task.FromResult<IReadOnlyList<IDiscordMessage>>([]));

		// Act.
		await _handler!.CatchUpRegistrations(_discordClientMock!, guild);
		await _handler.ResumedRegistrations;

		// Assert.
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().WaitForAnswer(default!, default!, default);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().AskQuestion(default!, default!, default!, default, default);
		await member.Received(1).RemoveAsync("[New member] No answer");
		await _channelServiceMock!.Received(1).CleanChannelAsync(welcomeChannel, Arg.Is<IReadOnlyCollection<ulong>>(ids => ids.SequenceEqual(NewWelcomeMessageIds)));
		_botStateMock.Received(1).SetRegistrationStarted(member.Id, null);
	}

	[TestMethod]
	public async Task HandleMemberAdded_AsksAModeratorToRemoveTheMember_WhenTheBotCannotRemoveThem()
	{
		// Arrange.
		(IDiscordGuild guild, IDiscordChannel welcomeChannel, IDiscordMember member, IDiscordUser user, _) = ArrangeRegistration();
		IDiscordChannel botNotificationsChannel = ArrangeBotNotificationsChannel(guild);
		member.DisplayName.Returns("New Member");
		member.JoinedAt.Returns(Now);
		user.Id.Returns(1000UL);
		_messageServiceMock!.AskQuestion(welcomeChannel, user, Arg.Any<string>(), Arg.Any<TimeSpan>(), Arg.Any<MessageSeverity>()).Returns(Task.FromResult<string?>(null));
		guild.GetMemberAsync(user.Id).Returns(Task.FromResult<IDiscordMember?>(member));
		member.RemoveAsync(Arg.Any<string>()).Returns(_ => throw new InvalidOperationException("kick failed"));

		// Act.
		await _handler!.HandleMemberAdded(_discordClientMock!, guild, member);

		// Assert.
		_botStateMock!.Received(1).SetWaitingForModerator(member.Id, true);
		_botStateMock!.Received(1).SetRegistrationStarted(member.Id, null);
		await botNotificationsChannel.Received(1).SendMessageAsync("<@&444444444>", EmbedArg.Contains(MessageSeverity.Warning, "**New Member** (lid sinds 14-12-2026)", "Verwijder dit lid handmatig"));
	}

	[TestMethod]
	public async Task CatchUpRegistrations_ForgetsStartedRegistrations_WhenTheMemberRegisteredOrLeft()
	{
		// Arrange.
		(IDiscordGuild guild, _, _, _, _) = ArrangeRegistration();
		IDiscordMember registered = CreateMember(1001, "Registered", OtherRoleId);
		guild.GetAllMembersAsync().Returns([registered]);
		_botStateMock!.GetMembersWaitingForModerator().Returns([]);
		_botStateMock.GetMembersRegistering().Returns([1001UL, 1002UL]);

		// Act.
		await _handler!.CatchUpRegistrations(_discordClientMock!, guild);

		// Assert.
		_botStateMock.Received(1).SetRegistrationStarted(1001UL, null);
		_botStateMock.Received(1).SetRegistrationStarted(1002UL, null);
	}

	private IDiscordChannel ArrangeBotNotificationsChannel(IDiscordGuild guild)
	{
		IDiscordChannel botNotificationsChannel = Substitute.For<IDiscordChannel>();
		guild.GetChannel(_options!.Value.ChannelIds.BotNotifications).Returns(botNotificationsChannel);
		return botNotificationsChannel;
	}

	[TestMethod]
	public async Task CatchUpRegistrations_DoesNotAskAgain_WhenTheMemberWaitsForAModerator()
	{
		// Arrange.
		(IDiscordGuild guild, IDiscordChannel welcomeChannel, _, _, _) = ArrangeRegistration();
		IDiscordMember waiting = CreateMember(1001, "Waiting", _options!.Value.RoleIds.Noob);
		guild.GetAllMembersAsync().Returns([waiting]);
		_botStateMock!.GetMembersWaitingForModerator().Returns([1001UL]);

		// Act.
		await _handler!.CatchUpRegistrations(_discordClientMock!, guild);
		await _handler.ResumedRegistrations;

		// Assert.
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().AskQuestion(default!, default!, default!, default, default);
		await welcomeChannel.DidNotReceiveWithAnyArgs().SendMessageAsync(default!, default!);
		_botStateMock.DidNotReceiveWithAnyArgs().SetWaitingForModerator(default, default);
	}

	[TestMethod]
	public async Task CatchUpRegistrations_ForgetsMembersWaitingForAModerator_WhenTheyWereHelpedOrLeft()
	{
		// Arrange.
		(IDiscordGuild guild, _, _, _, _) = ArrangeRegistration();
		IDiscordMember helped = CreateMember(1001, "Helped", OtherRoleId);
		guild.GetAllMembersAsync().Returns([helped]);
		_botStateMock!.GetMembersWaitingForModerator().Returns([1001UL, 1002UL]);

		// Act.
		await _handler!.CatchUpRegistrations(_discordClientMock!, guild);

		// Assert.
		_botStateMock.Received(1).SetWaitingForModerator(1001UL, false);
		_botStateMock.Received(1).SetWaitingForModerator(1002UL, false);
	}

	[TestMethod]
	public async Task HandleMemberAdded_DoesNotRegisterTwice_WhenTheRegistrationIsRunning()
	{
		// Arrange.
		(IDiscordGuild guild, IDiscordChannel welcomeChannel, IDiscordMember member, IDiscordUser user, _) = ArrangeRegistration();
		TaskCompletionSource<string?> answer = new();
		_messageServiceMock!.AskQuestion(welcomeChannel, user, Arg.Any<string>(), Arg.Any<TimeSpan>(), Arg.Any<MessageSeverity>()).Returns(answer.Task);
		Task running = _handler!.HandleMemberAdded(_discordClientMock!, guild, member);

		// Act.
		await _handler.HandleMemberAdded(_discordClientMock!, guild, member);
		answer.SetResult(string.Empty);
		await running;

		// Assert.
		await welcomeChannel.Received(1).SendMessageAsync(Arg.Any<string>(), Arg.Any<IDiscordEmbed>());
		_loggerMock!.Received(1).Log(
			LogLevel.Debug,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains("The registration of Tester is already running.")),
			null,
			Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task CatchUpRegistrations_DoesNotStartASecondRegistration_WhenOneIsRunning()
	{
		// Arrange.
		(IDiscordGuild guild, IDiscordChannel welcomeChannel, IDiscordMember member, IDiscordUser user, _) = ArrangeRegistration();
		IDiscordRole noobRole = Substitute.For<IDiscordRole>();
		noobRole.Id.Returns(_options!.Value.RoleIds.Noob);
		member.Roles.Returns([noobRole]);
		guild.GetAllMembersAsync().Returns([member]);
		_botStateMock!.GetMembersWaitingForModerator().Returns([]);
		TaskCompletionSource<string?> answer = new();
		_messageServiceMock!.AskQuestion(welcomeChannel, user, Arg.Any<string>(), Arg.Any<TimeSpan>(), Arg.Any<MessageSeverity>()).Returns(answer.Task);
		Task running = _handler!.HandleMemberAdded(_discordClientMock!, guild, member);

		// Act.
		await _handler.CatchUpRegistrations(_discordClientMock!, guild);
		answer.SetResult(string.Empty);
		await running;
		await _handler.ResumedRegistrations;

		// Assert.
		await _messageServiceMock.Received(1).AskQuestion(welcomeChannel, user, Arg.Any<string>(), Arg.Any<TimeSpan>(), Arg.Any<MessageSeverity>());
	}

	private static IDiscordMember CreateMember(ulong id, string username, params ulong[] roleIds)
	{
		return CreateMember(id, username, false, roleIds);
	}

	private static IDiscordMember CreateMember(ulong id, string username, bool isBot, params ulong[] roleIds)
	{
		// Built first: a substitute must not be configured while another one's Returns is being set up.
		List<IDiscordRole> roles = [];

		foreach (ulong roleId in roleIds)
		{
			IDiscordRole role = Substitute.For<IDiscordRole>();
			role.Id.Returns(roleId);
			roles.Add(role);
		}

		IDiscordMember member = Substitute.For<IDiscordMember>();
		member.Id.Returns(id);
		member.Username.Returns(username);
		member.IsBot.Returns(isBot);
		member.Roles.Returns(roles);
		return member;
	}

	#endregion

	[TestMethod]
	public void Constructor_ThrowsArgumentNullException_WhenAnyDependencyIsNull()
	{
		// Act & Assert.
		Assert.ThrowsExactly<ArgumentNullException>(() =>
			  new GuildMemberEventHandler(null!, _options!, _channelServiceMock!, _userServiceMock!, _messageServiceMock!, _accountsRepository!, _clansRepository!, _timeProvider!));
		Assert.ThrowsExactly<ArgumentNullException>(() =>
			  new GuildMemberEventHandler(_loggerMock!, null!, _channelServiceMock!, _userServiceMock!, _messageServiceMock!, _accountsRepository!, _clansRepository!, _timeProvider!));
		Assert.ThrowsExactly<ArgumentNullException>(() =>
			  new GuildMemberEventHandler(_loggerMock!, _options!, null!, _userServiceMock!, _messageServiceMock!, _accountsRepository!, _clansRepository!, _timeProvider!));
		Assert.ThrowsExactly<ArgumentNullException>(() =>
			  new GuildMemberEventHandler(_loggerMock!, _options!, _channelServiceMock!, null!, _messageServiceMock!, _accountsRepository!, _clansRepository!, _timeProvider!));
		Assert.ThrowsExactly<ArgumentNullException>(() =>
			  new GuildMemberEventHandler(_loggerMock!, _options!, _channelServiceMock!, _userServiceMock!, null!, _accountsRepository!, _clansRepository!, _timeProvider!));
		Assert.ThrowsExactly<ArgumentNullException>(() =>
			  new GuildMemberEventHandler(_loggerMock!, _options!, _channelServiceMock!, _userServiceMock!, _messageServiceMock!, null!, _clansRepository!, _timeProvider!));
		Assert.ThrowsExactly<ArgumentNullException>(() =>
				  new GuildMemberEventHandler(_loggerMock!, _options!, _channelServiceMock!, _userServiceMock!, _messageServiceMock!, _accountsRepository!, null!, _timeProvider!));
		Assert.ThrowsExactly<ArgumentNullException>(() =>
				  new GuildMemberEventHandler(_loggerMock!, _options!, _channelServiceMock!, _userServiceMock!, _messageServiceMock!, _accountsRepository!, _clansRepository!, null!));
	}
}
