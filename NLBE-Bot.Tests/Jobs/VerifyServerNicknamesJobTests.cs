namespace NLBE_Bot.Tests.Jobs;

using DSharpPlus;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NLBE_Bot.Configuration;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Jobs;
using NLBE_Bot.Models;
using NSubstitute;
using System;

[TestClass]
public class VerifyServerNicknamesJobTests
{
	private IUserService? _userServiceMock;
	private IMessageService? _messageServcieMock;
	private IBotState? _botStateMock;
	private IOptions<BotOptions>? _optionsMock;
	private ILogger<VerifyServerNicknamesJob>? _loggerMock;
	private IDiscordGuild? _guildMock;
	private VerifyServerNicknamesJob? _job;

	[TestInitialize]
	public void Setup()
	{
		_optionsMock = Substitute.For<IOptions<BotOptions>>();
		_optionsMock.Value.Returns(new BotOptions()
		{
			ChannelIds = new()
			{
				Deputies = 1234
			},
			RoleIds = new()
			{
				Members = 1234567890
			}
		});
		_userServiceMock = Substitute.For<IUserService>();
		_userServiceMock.ApplyClanRole(Arg.Any<IDiscordMember>(), Arg.Any<string>()).Returns(call => call.ArgAt<string>(1)); // No clan role mismatch, unless a test sets one.
		_messageServcieMock = Substitute.For<IMessageService>();
		_botStateMock = Substitute.For<IBotState>();
		_loggerMock = Substitute.For<ILogger<VerifyServerNicknamesJob>>();
		_guildMock = Substitute.For<IDiscordGuild>();

		_job = new(_userServiceMock, _messageServcieMock, _optionsMock, _botStateMock, _loggerMock);
	}

	[TestMethod]
	public async Task Execute_WhenNotVerifiedToday()
	{
		// Arrange.
		DateTime now = DateTime.Now;
		DateTime yesterday = DateTime.Now.AddDays(-1);
		_botStateMock!.LasTimeServerNicknamesWereVerified.Returns(yesterday);

		// Act.
		await _job!.Execute(_guildMock!, now);

		// Assert.
		_guildMock!.Received(1).GetChannel(_optionsMock!.Value.ChannelIds.Deputies);
		Assert.AreEqual(_botStateMock!.LasTimeServerNicknamesWereVerified, now);
	}

	[TestMethod]
	public async Task Execute_HandlesException()
	{
		// Arrange.
		DateTime yesterday = DateTime.Now.AddDays(-1);
		DateTime now = DateTime.Now;
		Exception ex = new("fail");
		_botStateMock!.LasTimeServerNicknamesWereVerified.Returns(yesterday);
		_guildMock!.GetChannel(_optionsMock!.Value.ChannelIds.Deputies).Returns(x => throw ex);

		// Act.
		await _job!.Execute(_guildMock!, now);

		// Assert.
		_loggerMock!.Received().Log(
			LogLevel.Error,
			Arg.Any<EventId>(),
			Arg.Is<object>(v => v!.ToString()!.Contains("An error occurred while verifying all server nicknames; the check will be retried at")),
			ex,
			Arg.Any<Func<object, Exception?, string>>());
		Assert.AreEqual(_botStateMock!.LasTimeServerNicknamesWereVerified, yesterday);
		AssertFinishedNotLogged();
	}

	[TestMethod]
	public async Task Execute_WaitsForTheRetryDelay_AfterAFailure()
	{
		// Arrange.
		DateTime failedAt = new(2026, 12, 14, 10, 0, 0);
		_botStateMock!.LasTimeServerNicknamesWereVerified.Returns(failedAt.AddDays(-1));
		_guildMock!.GetChannel(_optionsMock!.Value.ChannelIds.Deputies).Returns(x => throw new InvalidOperationException("fail"));

		// Act.
		await _job!.Execute(_guildMock!, failedAt);
		await _job!.Execute(_guildMock!, failedAt + VerifyServerNicknamesJob.RetryDelay - TimeSpan.FromMinutes(1));
		int callsBeforeTheDelay = _guildMock!.ReceivedCalls().Count(c => c.GetMethodInfo().Name == nameof(IDiscordGuild.GetChannel));
		await _job!.Execute(_guildMock!, failedAt + VerifyServerNicknamesJob.RetryDelay);

		// Assert.
		Assert.AreEqual(1, callsBeforeTheDelay);
		_guildMock!.Received(2).GetChannel(_optionsMock!.Value.ChannelIds.Deputies);
	}

	[TestMethod]
	public async Task Execute_SkipsOnlyThatMember_WhenTheApiFailsForTheirNickname()
	{
		// Arrange.
		DateTime now = DateTime.Today;
		IDiscordChannel channelMock = Substitute.For<IDiscordChannel>();
		_guildMock!.GetChannel(_optionsMock!.Value.ChannelIds.Deputies).Returns(channelMock);

		IDiscordRole memberRole = Substitute.For<IDiscordRole>();
		_guildMock!.GetRole(Arg.Any<ulong>()).Returns(memberRole);

		IDiscordMember invalidMember = Substitute.For<IDiscordMember>();
		invalidMember.Roles.Returns([memberRole]);
		invalidMember.DisplayName.Returns("[NLBE] no such name");
		invalidMember.Username.Returns("invalid");

		IDiscordMember validMember = Substitute.For<IDiscordMember>();
		validMember.Roles.Returns([memberRole]);
		validMember.DisplayName.Returns("[NLBE] Player");
		validMember.Username.Returns("Player");
		_guildMock!.GetAllMembersAsync().Returns([invalidMember, validMember]);

		InvalidOperationException ex = new("API error 504: SOURCE_NOT_AVAILABLE");
		_userServiceMock!.GetWotbPlayerNameFromDisplayName("[NLBE] no such name").Returns(new WotbPlayerNameInfo("[NLBE]", "no such name"));
		_userServiceMock.GetWotbPlayerNameFromDisplayName("[NLBE] Player").Returns(new WotbPlayerNameInfo("[NLBE]", "Player"));
		_userServiceMock.GetExpectedNicknameAsync("no such name").Returns<string?>(x => throw ex);
		_userServiceMock.GetExpectedNicknameAsync("Player").Returns("[NLBE] Player");

		// Act.
		await _job!.Execute(_guildMock!, now);

		// Assert.
		await _userServiceMock.Received(1).GetExpectedNicknameAsync("Player");
		_loggerMock!.Received(1).Log(
			LogLevel.Warning,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains("Nickname [NLBE] no such name of invalid could not be checked and is skipped.")),
			ex,
			Arg.Any<Func<object, Exception?, string>>());
		_loggerMock!.Received(1).Log(
			LogLevel.Information,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains("no changes were necessary (1 skipped, 0 clan role mismatches)")),
			null,
			Arg.Any<Func<object, Exception?, string>>());
		_loggerMock!.DidNotReceive().Log(
			LogLevel.Error,
			Arg.Any<EventId>(),
			Arg.Any<object>(),
			Arg.Any<Exception?>(),
			Arg.Any<Func<object, Exception?, string>>());
		await _messageServcieMock!.DidNotReceive().SendPrivateMessage(invalidMember, Arg.Any<string>(), Arg.Any<string>());
		Assert.AreEqual(now, _botStateMock!.LasTimeServerNicknamesWereVerified);
	}

	private void AssertFinishedNotLogged()
	{
		_loggerMock!.DidNotReceive().Log(
			LogLevel.Information,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains("Daily nickname check finished")),
			Arg.Any<Exception?>(),
			Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task Execute_DoesNothing_WhenAlreadyVerifiedToday()
	{
		// Arrange.
		_botStateMock!.LasTimeServerNicknamesWereVerified.Returns(DateTime.Today);

		// Act.
		await _job!.Execute(_guildMock!, DateTime.Today);

		// Assert
		_botStateMock.DidNotReceive().LasTimeServerNicknamesWereVerified = Arg.Any<DateTime>();
	}

	[TestMethod]
	public async Task Execute_LogsWarning_WhenChannelIsNull()
	{
		// Arrange.
		_guildMock!.GetChannel(_optionsMock!.Value.ChannelIds.Deputies).Returns((IDiscordChannel?) null);

		// Act.
		await _job!.Execute(_guildMock!, DateTime.Today);

		// Assert.
		_loggerMock!.Received().Log(
			LogLevel.Warning,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains("Deputies channel is missing; the action is skipped. Check its configured ID.")),
			null,
			Arg.Any<Func<object, Exception?, string>>()
		);
		_loggerMock!.Received(1).Log(
			LogLevel.Warning,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains("Daily nickname check skipped until tomorrow: the Deputies channel 1234 or the Members role 1234567890 is missing.")),
			null,
			Arg.Any<Func<object, Exception?, string>>()
		);
		AssertFinishedNotLogged();
	}

	[TestMethod]
	public async Task Execute_LogsWarning_WhenDefaultMemberRoleIsNull()
	{
		// Arrange.
		IDiscordChannel testChannel = Substitute.For<IDiscordChannel>();
		_guildMock!.GetChannel(_optionsMock!.Value.ChannelIds.Deputies).Returns(testChannel);
		_guildMock!.GetRole(Arg.Any<ulong>()).Returns((IDiscordRole?) null);

		// Act.
		await _job!.Execute(_guildMock!, DateTime.UtcNow);

		// Assert.
		_loggerMock!.Received().Log(
			LogLevel.Warning,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains("Members role is missing; the action is skipped. Check its configured ID.")),
			null,
			Arg.Any<Func<object, Exception?, string>>()
		);
		await _guildMock.DidNotReceive().GetAllMembersAsync();
	}

	[TestMethod]
	[DataRow("[] Player", false)]
	[DataRow("[NLBE] Player", true)]
	public async Task Execute_FollowsTheClanRoleAndReportsIt_WhenTheInGameClanDiffers(string displayName, bool nicknameChanges)
	{
		// Arrange.
		IDiscordChannel channelMock = Substitute.For<IDiscordChannel>();
		_guildMock!.GetChannel(_optionsMock!.Value.ChannelIds.Deputies).Returns(channelMock);
		_guildMock.Name.Returns("NLBE");

		IDiscordRole memberRole = Substitute.For<IDiscordRole>();
		_guildMock!.GetRole(Arg.Any<ulong>()).Returns(memberRole);

		IDiscordMember member = Substitute.For<IDiscordMember>();
		member.Roles.Returns([memberRole]);
		member.DisplayName.Returns(displayName);
		member.Username.Returns("player");
		_guildMock!.GetAllMembersAsync().Returns([member]);

		_userServiceMock!.GetWotbPlayerNameFromDisplayName(displayName).Returns(new WotbPlayerNameInfo(string.Empty, "Player"));
		_userServiceMock.GetExpectedNicknameAsync("Player").Returns("[NLBE] Player"); // In the NLBE clan in the game,
		_userServiceMock.ApplyClanRole(member, "[NLBE] Player").Returns("[] Player"); // but without the clan role on Discord.
		_userServiceMock.ChangeMemberNickname(member, Arg.Any<string>()).Returns(true);

		// Act.
		await _job!.Execute(_guildMock!, DateTime.Today);

		// Assert.
		await _messageServcieMock!.Received(1).SendMessage(channelMock, null, "NLBE",
			Arg.Is<string>(s => s.Contains("**player**") && s.Contains("**[NLBE] Player**") && s.Contains("Geef de clanrol **NLBE**")));
		await _userServiceMock.DidNotReceive().ChangeMemberNickname(member, "[NLBE] Player");
		await _userServiceMock.Received(nicknameChanges ? 1 : 0).ChangeMemberNickname(member, "[] Player");
		_loggerMock!.Received(1).Log(
			LogLevel.Information,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains("Clan of player in the game ([NLBE] Player) does not match their clan role; the nickname follows the clan role ([] Player).")),
			null,
			Arg.Any<Func<object, Exception?, string>>());
		_loggerMock!.Received(1).Log(
			LogLevel.Information,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains("1 clan role mismatches")),
			null,
			Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	[DataRow("[] Player", "[NLBE] Player",
		"**player** heeft op Discord de clanrol **NLBE**, maar zit in het spel niet (meer) in een clan (**[] Player**). Neem de clanrol **NLBE** af, of voeg de speler in het spel toe aan clan **NLBE**. Tot die tijd houdt de bijnaam de clantag van de rol (**[NLBE] Player**).",
		DisplayName = "Clan role, no clan in the game")]
	[DataRow("[TAG] Player", "[NLBE] Player",
		"**player** heeft op Discord de clanrol **NLBE**, maar zit in het spel in clan **TAG** (**[TAG] Player**). Neem de clanrol **NLBE** af, of voeg de speler in het spel toe aan clan **NLBE**. Tot die tijd houdt de bijnaam de clantag van de rol (**[NLBE] Player**).",
		DisplayName = "Clan role, other clan in the game")]
	[DataRow("[NLBE2] Player", "[NLBE] Player",
		"**player** heeft op Discord de clanrol **NLBE**, maar zit in het spel in clan **NLBE2** (**[NLBE2] Player**). Vervang de clanrol **NLBE** door **NLBE2**, of voeg de speler in het spel toe aan clan **NLBE**. Tot die tijd houdt de bijnaam de clantag van de rol (**[NLBE] Player**).",
		DisplayName = "Clan role, other NLBE clan in the game")]
	[DataRow("[NLBE] Player", "[] Player",
		"**player** zit in het spel in clan **NLBE** (**[NLBE] Player**), maar heeft op Discord geen clanrol. Geef de clanrol **NLBE**. Tot die tijd heeft de bijnaam geen clantag (**[] Player**).",
		DisplayName = "No clan role, NLBE clan in the game")]
	public void DescribeClanRoleMismatch_SaysWhatIsWrongAndWhatToDo(string inGameNickname, string expectedNickname, string expected)
	{
		// Act.
		string message = VerifyServerNicknamesJob.DescribeClanRoleMismatch("player", inGameNickname, expectedNickname);

		// Assert.
		Assert.AreEqual(expected, message);
	}

	[TestMethod]
	public async Task Execute_OnlyLogs_WhenNoInvalidMatches()
	{
		// Arrange,
		IDiscordChannel channelMock = Substitute.For<IDiscordChannel>();
		_guildMock!.GetChannel(_optionsMock!.Value.ChannelIds.Deputies).Returns(channelMock);

		IDiscordRole memberRole = Substitute.For<IDiscordRole>();
		_guildMock!.GetRole(Arg.Any<ulong>()).Returns(memberRole);

		IDiscordMember member = Substitute.For<IDiscordMember>();
		member.IsBot.Returns(false);
		member.Roles.Returns([memberRole]);
		member.DisplayName.Returns("[NLBE] Player");
		member.Username.Returns("Player");
		_guildMock!.GetAllMembersAsync().Returns([member]);

		_userServiceMock!.GetWotbPlayerNameFromDisplayName(Arg.Any<string>()).Returns(new WotbPlayerNameInfo("[NLBE]", "Player"));
		_userServiceMock.GetExpectedNicknameAsync("Player").Returns("[NLBE] Player");

		// Act.
		await _job!.Execute(_guildMock!, DateTime.Today);

		// Assert.
		await channelMock.DidNotReceiveWithAnyArgs().SendMessageAsync(default(string)!);
		_loggerMock!.Received().Log(
			LogLevel.Information,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains("All nicknames have been reviewed; no changes were necessary")),
			null,
			Arg.Any<Func<object, Exception?, string>>()
		);
		_loggerMock!.Received(1).Log(
			LogLevel.Information,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains("Daily nickname check finished")),
			null,
			Arg.Any<Func<object, Exception?, string>>()
		);
	}

	[TestMethod]
	public async Task Execute_SendsMessages_ForMultipleInvalidPlayerClanMatches()
	{
		// Arrange.
		IDiscordChannel channelMock = Substitute.For<IDiscordChannel>();
		_guildMock!.GetChannel(_optionsMock!.Value.ChannelIds.Deputies).Returns(channelMock);

		IDiscordRole memberRole = Substitute.For<IDiscordRole>();
		_guildMock.GetRole(Arg.Any<ulong>()).Returns(memberRole);

		IDiscordMember member1 = Substitute.For<IDiscordMember>(); // Simulate missing clan tag.
		member1.IsBot.Returns(false);
		member1.Roles.Returns([memberRole]);
		member1.DisplayName.Returns("Player1");
		member1.Username.Returns("Player1");

		IDiscordMember member2 = Substitute.For<IDiscordMember>(); // Simulate wrong clan tag.
		member2.IsBot.Returns(false);
		member2.Roles.Returns([memberRole]);
		member2.DisplayName.Returns("[NLBE2] Player2");
		member2.Username.Returns("Player2");

		_guildMock.GetAllMembersAsync().Returns(Task.FromResult<IReadOnlyCollection<IDiscordMember>>(
			[member1, member2]
		));

		_userServiceMock!.GetWotbPlayerNameFromDisplayName(member1.DisplayName).Returns(new WotbPlayerNameInfo("", "Player1"));
		_userServiceMock!.GetWotbPlayerNameFromDisplayName(member2.DisplayName).Returns(new WotbPlayerNameInfo("[NLBE2]", "Player2"));

		_userServiceMock.GetExpectedNicknameAsync("Player1").Returns("[NLBE] Player1");
		_userServiceMock.GetExpectedNicknameAsync("Player2").Returns("[TAG] Player2");
		_userServiceMock!.ChangeMemberNickname(Arg.Any<IDiscordMember>(), Arg.Any<string>()).Returns(Task.FromResult(true));

		// Act.
		await _job!.Execute(_guildMock!, DateTime.Today);

		// Assert.
		await _userServiceMock.Received(1).ChangeMemberNickname(member1, "[NLBE] Player1");
		await _userServiceMock.Received(1).ChangeMemberNickname(member2, "[TAG] Player2");
		await _messageServcieMock!.Received(2).SendMessage(
			channelMock,
			null,
			_guildMock.Name,
			Arg.Is<string>(msg => msg!.Contains("is aangepast van"))
		);
		_loggerMock!.Received(1).Log(
			LogLevel.Information,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains("Nickname check summary: 2 changed, 0 failed, 0 not allowed")),
			null,
			Arg.Any<Func<object, Exception?, string>>()
		);
	}

	[TestMethod]
	public async Task Execute_SendsMessage_ForInvalidPlayerMatch()
	{
		// Arrange.
		IDiscordChannel channelMock = Substitute.For<IDiscordChannel>();
		_guildMock!.GetChannel(_optionsMock!.Value.ChannelIds.Deputies).Returns(channelMock);

		IDiscordRole memberRole = Substitute.For<IDiscordRole>();
		_guildMock.GetRole(Arg.Any<ulong>()).Returns(memberRole);

		IDiscordMember member = Substitute.For<IDiscordMember>();
		member.IsBot.Returns(false);
		member.Roles.Returns([memberRole]);
		member.DisplayName.Returns("[TAG] Player");
		member.Username.Returns("Player");

		_guildMock.GetAllMembersAsync().Returns(Task.FromResult<IReadOnlyCollection<IDiscordMember>>(
			[member]
		));

		_userServiceMock!.GetWotbPlayerNameFromDisplayName(member.DisplayName).Returns(new WotbPlayerNameInfo("[TAG]", "Player"));
		_userServiceMock.GetExpectedNicknameAsync("Player").Returns((string?) null);

		// Act.
		await _job!.Execute(_guildMock!, DateTime.Today);

		// Assert.
		await _messageServcieMock!.Received(1).SendPrivateMessage(
			member,
			_guildMock.Name,
			Arg.Is<string>(s => s!.Contains("Voor iedere gebruiker in de NLBE discord server wordt gecontroleerd of de ingestelde bijnaam overeenkomt met je WoTB spelersnaam.\nHelaas is dit voor jou niet het geval.\nWil je dit aanpassen?"))
		);
		await _messageServcieMock!.Received(1).SendMessage(
			channelMock,
			null,
			_guildMock.Name,
			Arg.Is<string>(msg => msg!.Contains("komt niet overeen met een WoTB-spelersnaam"))
		);
		_loggerMock!.Received(1).Log(
			LogLevel.Information,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains("does not match any WoTB player name; a private message asked them to correct it.")),
			null,
			Arg.Any<Func<object, Exception?, string>>()
		);
	}

	[TestMethod]
	public async Task Execute_SignsPrivateMessageWithBotNickname_WhenBotMemberIsKnown()
	{
		// Arrange.
		IDiscordMember botMember = Substitute.For<IDiscordMember>();
		botMember.DisplayName.Returns("[NLBE] NLBE-Bot");
		_guildMock!.CurrentMember.Returns(botMember);
		IDiscordMember member = ArrangeMemberWithoutMatchingPlayer();

		// Act.
		await _job!.Execute(_guildMock, DateTime.Today);

		// Assert.
		await _messageServcieMock!.Received(1).SendPrivateMessage(member, _guildMock.Name, Arg.Is<string>(s => s.EndsWith("\n- [NLBE] NLBE-Bot")));
	}

	[TestMethod]
	public async Task Execute_SignsPrivateMessageWithDefaultBotName_WhenBotMemberIsUnknown()
	{
		// Arrange.
		_guildMock!.CurrentMember.Returns((IDiscordMember?) null);
		IDiscordMember member = ArrangeMemberWithoutMatchingPlayer();

		// Act.
		await _job!.Execute(_guildMock, DateTime.Today);

		// Assert.
		await _messageServcieMock!.Received(1).SendPrivateMessage(member, _guildMock.Name, Arg.Is<string>(s => s.EndsWith("\n- " + VerifyServerNicknamesJob.DefaultBotName)));
	}

	private IDiscordMember ArrangeMemberWithoutMatchingPlayer()
	{
		_guildMock!.GetChannel(_optionsMock!.Value.ChannelIds.Deputies).Returns(Substitute.For<IDiscordChannel>());
		IDiscordRole memberRole = Substitute.For<IDiscordRole>();
		_guildMock.GetRole(Arg.Any<ulong>()).Returns(memberRole);

		IDiscordMember member = Substitute.For<IDiscordMember>();
		member.IsBot.Returns(false);
		member.Roles.Returns([memberRole]);
		member.DisplayName.Returns("[TAG] Unknown");
		_guildMock.GetAllMembersAsync().Returns([member]);

		_userServiceMock!.GetWotbPlayerNameFromDisplayName(member.DisplayName).Returns(new WotbPlayerNameInfo("[TAG]", "Unknown"));
		_userServiceMock.GetExpectedNicknameAsync("Unknown").Returns((string?) null);
		return member;
	}

	[TestMethod]
	public async Task Execute_Skips_Member_WhenIsBotOrNoRolesOrMissingRole()
	{
		// Arrange

		IDiscordChannel channelMock = Substitute.For<IDiscordChannel>();
		_guildMock!.GetChannel(_optionsMock!.Value.ChannelIds.Deputies).Returns(channelMock);

		IDiscordRole memberRole = Substitute.For<IDiscordRole>();
		_guildMock.GetRole(Arg.Any<ulong>()).Returns(memberRole);

		// 1. Member is a bot
		IDiscordMember botMember = Substitute.For<IDiscordMember>();
		botMember.IsBot.Returns(true);
		botMember.Roles.Returns([memberRole]);

		// 2. Member has null roles
		IDiscordMember nullRolesMember = Substitute.For<IDiscordMember>();
		nullRolesMember.IsBot.Returns(false);
		nullRolesMember.Roles.Returns((IEnumerable<IDiscordRole>?) null);

		// 3. Member does not have the required role
		IDiscordMember noRoleMember = Substitute.For<IDiscordMember>();
		noRoleMember.IsBot.Returns(false);
		noRoleMember.Roles.Returns([]);

		_guildMock.GetAllMembersAsync().Returns(Task.FromResult<IReadOnlyCollection<IDiscordMember>>(
			[botMember, nullRolesMember, noRoleMember]
		));

		// Act.
		await _job!.Execute(_guildMock!, DateTime.Today);

		// Assert.
		await _messageServcieMock!.DidNotReceiveWithAnyArgs().SendMessage(default!, default!, default!, default!);
		_loggerMock!.Received().Log(
			LogLevel.Information,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains("All nicknames have been reviewed; no changes were necessary")),
			null,
			Arg.Any<Func<object, Exception?, string>>()
		);
	}

	[TestMethod]
	public async Task Execute_SendsPrivateMessageAndHandlesError_OnUnauthorizedException()
	{
		// Arrange.
		IDiscordChannel channelMock = Substitute.For<IDiscordChannel>();
		_guildMock!.GetChannel(_optionsMock!.Value.ChannelIds.Deputies).Returns(channelMock);
		IDiscordRole memberRole = Substitute.For<IDiscordRole>();
		memberRole.Id.Returns(123UL);
		_guildMock.GetRole(Arg.Any<ulong>()).Returns(memberRole);

		IDiscordMember member = Substitute.For<IDiscordMember>();
		member.IsBot.Returns(false);
		member.Roles.Returns([memberRole]);
		member.DisplayName.Returns("Player");
		member.Username.Returns("Player");
		_guildMock.GetAllMembersAsync().Returns(Task.FromResult<IReadOnlyCollection<IDiscordMember>>([member]));

		_userServiceMock!.GetWotbPlayerNameFromDisplayName(Arg.Any<string>()).Returns(new WotbPlayerNameInfo("", "Player"));
		_userServiceMock.GetExpectedNicknameAsync("Player").Returns("[] Player");

		// Simulate UnauthorizedException when changing nickname.
		Exception ex = new UnauthorizedAccessException();
		_userServiceMock!
			.When(x => x.ChangeMemberNickname(Arg.Any<IDiscordMember>(), Arg.Any<string>()))
			.Do(_ => { throw ex; });

		// Act.
		await _job!.Execute(_guildMock!, DateTime.UtcNow);

		// Assert.
		await _messageServcieMock!.Received(1).SendPrivateMessage(member, _guildMock.Name, Arg.Any<string>());
		_loggerMock!.Received().Log(
			LogLevel.Warning,
			Arg.Any<EventId>(),
			Arg.Is<object>(v => v!.ToString()!.Contains("Not allowed to change the nickname of")),
			ex,
			Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public void Constructor_ThrowsArgumentNullException_WhenAnyDependencyIsNull()
	{
		// Act & Assert.
		Assert.ThrowsExactly<ArgumentNullException>(() =>
			new VerifyServerNicknamesJob(null!, _messageServcieMock!, _optionsMock!, _botStateMock!, _loggerMock!));
		Assert.ThrowsExactly<ArgumentNullException>(() =>
			new VerifyServerNicknamesJob(_userServiceMock!, null!, _optionsMock!, _botStateMock!, _loggerMock!));
		Assert.ThrowsExactly<ArgumentNullException>(() =>
			new VerifyServerNicknamesJob(_userServiceMock!, _messageServcieMock!, null!, _botStateMock!, _loggerMock!));
		Assert.ThrowsExactly<ArgumentNullException>(() =>
			new VerifyServerNicknamesJob(_userServiceMock!, _messageServcieMock!, _optionsMock!, null!, _loggerMock!));
		Assert.ThrowsExactly<ArgumentNullException>(() =>
			new VerifyServerNicknamesJob(_userServiceMock!, _messageServcieMock!, _optionsMock!, _botStateMock!, null!));
	}
}
