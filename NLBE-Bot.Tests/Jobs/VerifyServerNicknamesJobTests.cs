namespace NLBE_Bot.Tests.Jobs;

using DSharpPlus;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NLBE_Bot.Configuration;
using NLBE_Bot.Helpers;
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
				BotNotifications = 1234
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
		_guildMock!.Received(1).GetChannel(_optionsMock!.Value.ChannelIds.BotNotifications);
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
		_guildMock!.GetChannel(_optionsMock!.Value.ChannelIds.BotNotifications).Returns(x => throw ex);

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
		_guildMock!.GetChannel(_optionsMock!.Value.ChannelIds.BotNotifications).Returns(x => throw new InvalidOperationException("fail"));

		// Act.
		await _job!.Execute(_guildMock!, failedAt);
		await _job!.Execute(_guildMock!, failedAt + VerifyServerNicknamesJob.RetryDelay - TimeSpan.FromMinutes(1));
		int callsBeforeTheDelay = _guildMock!.ReceivedCalls().Count(c => c.GetMethodInfo().Name == nameof(IDiscordGuild.GetChannel));
		await _job!.Execute(_guildMock!, failedAt + VerifyServerNicknamesJob.RetryDelay);

		// Assert.
		Assert.AreEqual(1, callsBeforeTheDelay);
		_guildMock!.Received(2).GetChannel(_optionsMock!.Value.ChannelIds.BotNotifications);
	}

	[TestMethod]
	public async Task Execute_SkipsOnlyThatMember_WhenTheApiFailsForTheirNickname()
	{
		// Arrange.
		DateTime now = DateTime.Today;
		IDiscordChannel channelMock = Substitute.For<IDiscordChannel>();
		_guildMock!.GetChannel(_optionsMock!.Value.ChannelIds.BotNotifications).Returns(channelMock);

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
		_guildMock!.GetChannel(_optionsMock!.Value.ChannelIds.BotNotifications).Returns((IDiscordChannel?) null);

		// Act.
		await _job!.Execute(_guildMock!, DateTime.Today);

		// Assert.
		_loggerMock!.Received().Log(
			LogLevel.Error,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains("Bot Notifications channel is missing; the action is skipped. Check its configured ID.")),
			null,
			Arg.Any<Func<object, Exception?, string>>()
		);
		_loggerMock!.Received(1).Log(
			LogLevel.Error,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains("Daily nickname check skipped until tomorrow: the Bot Notifications channel 1234 or the Members role 1234567890 is missing.")),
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
		_guildMock!.GetChannel(_optionsMock!.Value.ChannelIds.BotNotifications).Returns(testChannel);
		_guildMock!.GetRole(Arg.Any<ulong>()).Returns((IDiscordRole?) null);

		// Act.
		await _job!.Execute(_guildMock!, DateTime.UtcNow);

		// Assert.
		_loggerMock!.Received().Log(
			LogLevel.Error,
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
		_guildMock!.GetChannel(_optionsMock!.Value.ChannelIds.BotNotifications).Returns(channelMock);
		_guildMock.Name.Returns("NLBE");

		IDiscordRole memberRole = Substitute.For<IDiscordRole>();
		_guildMock!.GetRole(Arg.Any<ulong>()).Returns(memberRole);

		IDiscordMember member = Substitute.For<IDiscordMember>();
		member.Roles.Returns([memberRole]);
		member.DisplayName.Returns(displayName);
		member.Username.Returns("player");
		member.Mention.Returns("<@1>");
		_guildMock!.GetAllMembersAsync().Returns([member]);

		_userServiceMock!.GetWotbPlayerNameFromDisplayName(displayName).Returns(new WotbPlayerNameInfo(string.Empty, "Player"));
		_userServiceMock.GetExpectedNicknameAsync("Player").Returns("[NLBE] Player"); // In the NLBE clan in the game,
		_userServiceMock.ApplyClanRole(member, "[NLBE] Player").Returns("[] Player"); // but without the clan role on Discord.
		_userServiceMock.ChangeMemberNickname(member, Arg.Any<string>()).Returns(true);

		// Act.
		await _job!.Execute(_guildMock!, DateTime.Today);

		// Assert.
		await _messageServcieMock!.Received(1).CreateEmbed(channelMock, Arg.Is<EmbedOptions>(embed => embed.Title == "Clanrol wijkt af (1)" &&
			embed.Severity == MessageSeverity.Warning &&
			embed.Fields.Select(field => field.Value).SequenceEqual(new[] { "<@1>", "NLBE / geen", "rol NLBE geven" })), null);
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
	[DataRow("NLBE", "[NLBE] Player", "[] Player", "geweigerd door deputy", DisplayName = "Refused")]
	[DataRow("NLBE", "[NLBE2] Player", "[] Player", "rol NLBE2 geven", DisplayName = "Refused, but the player is in the other clan now")]
	[DataRow("NLBE", "[NLBE2] Player", "[NLBE] Player", "rol NLBE vervangen door NLBE2", DisplayName = "Refused, but the member has a clan role now")]
	[DataRow("NLBE", "[NLBE] Player", "[NLBE] Player", null, DisplayName = "Refused, but the member has the clan role now")]
	[DataRow("NLBE", "[TAG] Player", "[TAG] Player", null, DisplayName = "Refused, but the player is in another clan now")]
	[DataRow(null, "[NLBE] Player", "[] Player", "rol NLBE geven", DisplayName = "Not refused")]
	public async Task Execute_ReportsARefusedClanRole_UntilTheRoleOrTheClanChanges(string? refused, string inGameNickname, string expectedNickname, string? expectedAction)
	{
		// Arrange.
		IDiscordChannel channelMock = Substitute.For<IDiscordChannel>();
		_guildMock!.GetChannel(_optionsMock!.Value.ChannelIds.BotNotifications).Returns(channelMock);
		IDiscordRole memberRole = Substitute.For<IDiscordRole>();
		_guildMock.GetRole(Arg.Any<ulong>()).Returns(memberRole);
		IDiscordMember member = Substitute.For<IDiscordMember>();
		member.Id.Returns(1UL);
		member.Roles.Returns([memberRole]);
		member.DisplayName.Returns(expectedNickname);
		_guildMock.GetAllMembersAsync().Returns([member]);
		_userServiceMock!.GetWotbPlayerNameFromDisplayName(expectedNickname).Returns(new WotbPlayerNameInfo(string.Empty, "Player"));
		_userServiceMock.GetExpectedNicknameAsync("Player").Returns(inGameNickname);
		_userServiceMock.ApplyClanRole(member, inGameNickname).Returns(expectedNickname);
		_botStateMock!.GetRefusedClanRole(1).Returns(refused);
		bool isRefused = expectedAction == "geweigerd door deputy";

		// Act.
		await _job!.Execute(_guildMock, DateTime.Today);

		// Assert.
		await _messageServcieMock!.Received(expectedAction == null ? 0 : 1).CreateEmbed(channelMock, Arg.Is<EmbedOptions>(embed => embed.Title == "Clanrol wijkt af (1)" &&
			embed.Fields.Last().Value == expectedAction && embed.Description.Contains("is niets te doen") == isRefused), null);
		_botStateMock.Received(refused == null || isRefused ? 0 : 1).SetRefusedClanRole(1, null);
	}

	[TestMethod]
	[DataRow(null, "NLBE", "rol NLBE afnemen", DisplayName = "Clan role, no clan in the game")]
	[DataRow("TAG", "NLBE", "rol NLBE afnemen", DisplayName = "Clan role, other clan in the game")]
	[DataRow("NLBE2", "NLBE", "rol NLBE vervangen door NLBE2", DisplayName = "Clan role, other NLBE clan in the game")]
	[DataRow("NLBE", null, "rol NLBE geven", DisplayName = "No clan role, NLBE clan in the game")]
	public void DescribeClanRoleAction_SaysWhatToDoWithTheClanRole(string? gameTag, string? roleTag, string expected)
	{
		// Act.
		string action = VerifyServerNicknamesJob.DescribeClanRoleAction(gameTag, roleTag);

		// Assert.
		Assert.AreEqual(expected, action);
	}

	[TestMethod]
	public async Task Execute_OnlyLogs_WhenNoInvalidMatches()
	{
		// Arrange,
		IDiscordChannel channelMock = Substitute.For<IDiscordChannel>();
		_guildMock!.GetChannel(_optionsMock!.Value.ChannelIds.BotNotifications).Returns(channelMock);

		IDiscordRole memberRole = Substitute.For<IDiscordRole>();
		_guildMock!.GetRole(Arg.Any<ulong>()).Returns(memberRole);

		IDiscordMember member = Substitute.For<IDiscordMember>();
		member.IsBot.Returns(false);
		member.Roles.Returns([memberRole]);
		member.DisplayName.Returns("[NLBE] Player");
		member.Username.Returns("discord_user");
		_guildMock!.GetAllMembersAsync().Returns([member]);

		_userServiceMock!.GetWotbPlayerNameFromDisplayName(Arg.Any<string>()).Returns(new WotbPlayerNameInfo("[NLBE]", "Player"));
		_userServiceMock.GetExpectedNicknameAsync("Player").Returns("[NLBE] Player");

		// Act.
		await _job!.Execute(_guildMock!, DateTime.Today);

		// Assert.
		await _messageServcieMock!.DidNotReceiveWithAnyArgs().CreateEmbed(default!, default!, default);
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
		_guildMock!.GetChannel(_optionsMock!.Value.ChannelIds.BotNotifications).Returns(channelMock);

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
		await _messageServcieMock!.Received(1).CreateEmbed(channelMock, Arg.Is<EmbedOptions>(embed => embed.Title == "Bijnamen aangepast (2)" &&
			embed.Severity == MessageSeverity.Information &&
			embed.Fields[1].Value == $"{MemberReport.Text("Player1")}\n{MemberReport.Text("[NLBE2] Player2")}" &&
			embed.Fields[2].Value == $"{MemberReport.Text("[NLBE] Player1")}\n{MemberReport.Text("[TAG] Player2")}"), null);
		await _messageServcieMock!.Received(1).CreateEmbed(Arg.Any<IDiscordChannel>(), Arg.Any<EmbedOptions>(), Arg.Any<IDiscordMessage?>());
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
		_guildMock!.GetChannel(_optionsMock!.Value.ChannelIds.BotNotifications).Returns(channelMock);

		IDiscordRole memberRole = Substitute.For<IDiscordRole>();
		_guildMock.GetRole(Arg.Any<ulong>()).Returns(memberRole);

		IDiscordMember member = Substitute.For<IDiscordMember>();
		member.IsBot.Returns(false);
		member.Roles.Returns([memberRole]);
		member.DisplayName.Returns("[TAG] Player");
		member.Username.Returns("discord_user");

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
			Arg.Is<string>(s => s!.StartsWith("Hallo \\[TAG\\] Player,\n\n") && s.Contains("Voor iedere gebruiker in de NLBE discord server wordt gecontroleerd of de ingestelde bijnaam overeenkomt met je WoTB spelersnaam.\nHelaas is dit voor jou niet het geval.\nWil je dit aanpassen?"))
		);
		await _messageServcieMock!.Received(1).CreateEmbed(channelMock, Arg.Is<EmbedOptions>(embed => embed.Title == "Bijnamen zonder WoTB-speler (1)" &&
			embed.Description.Contains("komen niet overeen met een WoTB-spelersnaam") &&
			embed.Fields[1].Value == MemberReport.Text("[TAG] Player") &&
			embed.Fields[2].Value.StartsWith("1/5 · ")), null);
		_loggerMock!.Received(1).Log(
			LogLevel.Information,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains("does not match any WoTB player name (day 1 of 5); a private message asked them to correct it.")),
			null,
			Arg.Any<Func<object, Exception?, string>>()
		);
	}

	[TestMethod]
	public async Task Execute_SendsThePrivateMessageWithoutASignature_WhenTheNicknameMatchesNoPlayer()
	{
		// Arrange.
		IDiscordMember member = ArrangeMemberWithoutMatchingPlayer();

		// Act.
		await _job!.Execute(_guildMock!, DateTime.Today);

		// Assert.
		await _messageServcieMock!.Received(1).SendPrivateMessage(member, _guildMock!.Name, Arg.Is<string>(s => s.EndsWith("\n\nAlvast bedankt!")));
	}

	private static readonly DateTime CheckTime = new(2026, 12, 20, 0, 5, 0);

	[TestMethod]
	[DataRow(false, false, "niet gezien", DisplayName = "Not seen")]
	[DataRow(false, true, "18-12-2026", DisplayName = "Seen before")]
	[DataRow(true, true, "nu", DisplayName = "Online now")]
	public async Task Execute_CountsTheFirstDay_AndShowsLastOnlineAndJoined(bool isOnline, bool seenBefore, string expectedLastOnline)
	{
		// Arrange.
		(IDiscordChannel channel, IDiscordMember member) = ArrangeReportedMemberWithoutPlayer();
		member.IsOnline.Returns(isOnline);
		_botStateMock!.GetLastOnline(7).Returns(seenBefore ? new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero) : null);
		_botStateMock.LastOnlineRecordedSince.Returns(new DateTimeOffset(2026, 12, 15, 12, 0, 0, TimeSpan.Zero));

		// Act.
		await _job!.Execute(_guildMock!, CheckTime);

		// Assert.
		_botStateMock.Received(1).SetNicknameProblem(7, Arg.Is<NicknameProblem>(p => p.Days == 1 && p.Since == CheckTime.Date && p.LastCounted == CheckTime.Date));
		await _messageServcieMock!.Received(1).CreateEmbed(channel, Arg.Is<EmbedOptions>(embed => embed.Title == "Bijnamen zonder WoTB-speler (1)" &&
			embed.Description.Contains("Na 5 dagen op rij stelt de bot voor ze te verwijderen.") &&
			embed.Description.Contains("Laatst online wordt bijgehouden sinds 15-12-2026.") &&
			embed.Fields[2].Name == "Dag · laatst online · lid sinds" &&
			embed.Fields[2].Value == $"1/5 · {expectedLastOnline} · 12-03-2024"), null);
	}

	[TestMethod]
	public async Task Execute_SaysLastOnlineIsNotRecordedYet_WhenNobodyWasSeen()
	{
		// Arrange.
		(IDiscordChannel channel, _) = ArrangeReportedMemberWithoutPlayer();
		_botStateMock!.LastOnlineRecordedSince.Returns((DateTimeOffset?) null);

		// Act.
		await _job!.Execute(_guildMock!, CheckTime);

		// Assert.
		await _messageServcieMock!.Received(1).CreateEmbed(channel, Arg.Is<EmbedOptions>(embed => embed.Description.EndsWith("Laatst online wordt nog niet bijgehouden.")), null);
	}

	[TestMethod]
	[DataRow(19, 3, DisplayName = "Counted yesterday: one day more")]
	[DataRow(20, 2, DisplayName = "Counted today already: not again")]
	public async Task Execute_CountsTheDaysInARow(int lastCountedDay, int expectedDays)
	{
		// Arrange.
		(IDiscordChannel channel, _) = ArrangeReportedMemberWithoutPlayer();
		_botStateMock!.GetNicknameProblem(7).Returns(new NicknameProblem { Since = new DateTime(2026, 12, 18), Days = 2, LastCounted = new DateTime(2026, 12, lastCountedDay) });

		// Act.
		await _job!.Execute(_guildMock!, CheckTime);

		// Assert.
		_botStateMock.Received(expectedDays == 3 ? 1 : 0).SetNicknameProblem(7, Arg.Is<NicknameProblem>(p => p.Days == 3 && p.Since == new DateTime(2026, 12, 18)));
		await _messageServcieMock!.Received(1).CreateEmbed(channel, Arg.Is<EmbedOptions>(embed => embed.Fields[2].Value.StartsWith($"{expectedDays}/5 · ")), null);
	}

	[TestMethod]
	[DataRow(4, 5, DisplayName = "The first day of the proposal")]
	[DataRow(6, 7, DisplayName = "A later day: proposed again")]
	public async Task Execute_ProposesRemovalEveryDay_FromTheLastDay_WithoutAskingAgain(int previousDays, int expectedDays)
	{
		// Arrange.
		(IDiscordChannel channel, _) = ArrangeReportedMemberWithoutPlayer();
		_botStateMock!.GetNicknameProblem(7).Returns(new NicknameProblem { Since = new DateTime(2026, 12, 13), Days = previousDays, LastCounted = new DateTime(2026, 12, 19) });

		// Act.
		await _job!.Execute(_guildMock!, CheckTime);

		// Assert.
		_botStateMock.Received(1).SetNicknameProblem(7, Arg.Is<NicknameProblem>(p => p.Days == expectedDays));
		await _messageServcieMock!.DidNotReceiveWithAnyArgs().SendPrivateMessage(default!, default!, default!);
		await _messageServcieMock!.Received(1).CreateEmbed(channel, Arg.Is<EmbedOptions>(embed => embed.Title == "Voorstel: leden verwijderen (1)" &&
			embed.Description.StartsWith("De bijnaam van deze leden komt al 5 of meer dagelijkse controles op rij niet overeen") &&
			embed.Description.Contains("De bot stuurt ze geen privébericht meer, en meldt ze hier elke dag") &&
			embed.Fields[0].Value == "<@7>" &&
			embed.Fields[2].Name == "Dag · laatst online · lid sinds" &&
			embed.Fields[2].Value == $"{expectedDays} · niet gezien · 12-03-2024"), null);
		await _messageServcieMock!.Received(1).CreateEmbed(Arg.Any<IDiscordChannel>(), Arg.Any<EmbedOptions>(), Arg.Any<IDiscordMessage?>());
		_loggerMock!.Received(1).Log(
			LogLevel.Information,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains($"has matched no WoTB player for {expectedDays} checks in a row since 2026-12-13; proposed to remove the member, without a private message.")),
			null,
			Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task Execute_ReportsSeparately_WhenThePrivateMessageCouldNotBeSent()
	{
		// Arrange.
		(IDiscordChannel channel, IDiscordMember member) = ArrangeReportedMemberWithoutPlayer();
		_messageServcieMock!.SendPrivateMessage(member, Arg.Any<string>(), Arg.Any<string>()).Returns((IDiscordMessage?) null);

		// Act.
		await _job!.Execute(_guildMock!, CheckTime);

		// Assert.
		await _messageServcieMock!.Received(1).CreateEmbed(channel, Arg.Is<EmbedOptions>(embed => embed.Title == "Bijnamen zonder WoTB-speler, privébericht niet verstuurd (1)" &&
			embed.Description.Contains("Vraag het ze zelf.")), null);
		await _messageServcieMock!.Received(1).CreateEmbed(Arg.Any<IDiscordChannel>(), Arg.Any<EmbedOptions>(), Arg.Any<IDiscordMessage?>());
	}

	[TestMethod]
	public async Task Execute_ResetsTheCount_WhenTheNicknameMatchesAgain_ButNotForASkippedMember()
	{
		// Arrange.
		(_, IDiscordMember member) = ArrangeReportedMemberWithoutPlayer();
		IDiscordRole memberRole = member.Roles.First();
		IDiscordMember skipped = Substitute.For<IDiscordMember>();
		skipped.Id.Returns(9UL);
		skipped.Roles.Returns([memberRole]);
		skipped.DisplayName.Returns("Skipped");
		_guildMock!.GetAllMembersAsync().Returns([member, skipped]);
		_userServiceMock!.GetWotbPlayerNameFromDisplayName("Skipped").Returns(new WotbPlayerNameInfo(string.Empty, "Skipped"));
		_userServiceMock.GetExpectedNicknameAsync("Skipped").Returns<string?>(_ => throw new InvalidOperationException("API error"));
		_botStateMock!.GetMembersWithNicknameProblem().Returns([7UL, 8UL, 9UL]);

		// Act.
		await _job!.Execute(_guildMock, CheckTime);

		// Assert.
		_botStateMock.Received(1).SetNicknameProblem(8, null);
		_botStateMock.DidNotReceive().SetNicknameProblem(7, null);
		_botStateMock.DidNotReceive().SetNicknameProblem(9, Arg.Any<NicknameProblem?>());
	}

	private (IDiscordChannel Channel, IDiscordMember Member) ArrangeReportedMemberWithoutPlayer()
	{
		IDiscordChannel channel = Substitute.For<IDiscordChannel>();
		_guildMock!.GetChannel(_optionsMock!.Value.ChannelIds.BotNotifications).Returns(channel);
		IDiscordRole memberRole = Substitute.For<IDiscordRole>();
		_guildMock.GetRole(Arg.Any<ulong>()).Returns(memberRole);

		IDiscordMember member = Substitute.For<IDiscordMember>();
		member.Id.Returns(7UL);
		member.Mention.Returns("<@7>");
		member.Roles.Returns([memberRole]);
		member.DisplayName.Returns("[TAG] Unknown");
		member.JoinedAt.Returns(new DateTimeOffset(2024, 3, 12, 12, 0, 0, TimeSpan.Zero));
		_guildMock.GetAllMembersAsync().Returns([member]);

		_userServiceMock!.GetWotbPlayerNameFromDisplayName(member.DisplayName).Returns(new WotbPlayerNameInfo("[TAG]", "Unknown"));
		_userServiceMock.GetExpectedNicknameAsync("Unknown").Returns((string?) null);
		_botStateMock!.GetMembersWithNicknameProblem().Returns([]);
		return (channel, member);
	}

	private IDiscordMember ArrangeMemberWithoutMatchingPlayer()
	{
		_guildMock!.GetChannel(_optionsMock!.Value.ChannelIds.BotNotifications).Returns(Substitute.For<IDiscordChannel>());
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
		_guildMock!.GetChannel(_optionsMock!.Value.ChannelIds.BotNotifications).Returns(channelMock);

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
		await _messageServcieMock!.DidNotReceiveWithAnyArgs().CreateEmbed(default!, default!, default);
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
		_guildMock!.GetChannel(_optionsMock!.Value.ChannelIds.BotNotifications).Returns(channelMock);
		IDiscordRole memberRole = Substitute.For<IDiscordRole>();
		memberRole.Id.Returns(123UL);
		_guildMock.GetRole(Arg.Any<ulong>()).Returns(memberRole);

		IDiscordMember member = Substitute.For<IDiscordMember>();
		member.IsBot.Returns(false);
		member.Roles.Returns([memberRole]);
		member.DisplayName.Returns("Player");
		member.Username.Returns("discord_user");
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
		await _messageServcieMock!.Received(1).CreateEmbed(channelMock, Arg.Is<EmbedOptions>(embed => embed.Title == "Bijnamen niet aan te passen (1)" &&
			embed.Fields[2].Value == MemberReport.Text("[] Player")), null);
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
