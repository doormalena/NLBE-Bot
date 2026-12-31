namespace NLBE_Bot.Tests.Services;

using DSharpPlus;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NLBE_Bot.Configuration;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Services;
using NSubstitute;
using System;

[TestClass]
public class PermissionCheckServiceTests
{
	private const Permissions AllNeeded = Permissions.AccessChannels | Permissions.SendMessages | Permissions.EmbedLinks | Permissions.AddReactions
		| Permissions.ReadMessageHistory | Permissions.ManageMessages | Permissions.MentionEveryone;

	private BotOptions _options = null!;
	private AlertsOptions _alertsOptions = null!;
	private ILogger<PermissionCheckService> _loggerMock = null!;
	private IDiscordGuild _guildMock = null!;
	private IDiscordMember _botMock = null!;
	private PermissionCheckService _service = null!;

	[TestInitialize]
	public void Setup()
	{
		_options = new BotOptions()
		{
			ChannelIds = new()
			{
				BotNotifications = 1,
				General = 2,
				OldMembers = 3,
				Welcome = 4,
				Rules = 5,
				ReplayResults = 6,
				MasteryReplays = 7,
				HallOfFame = 8,
				Deputies = 9,
				DeputiesPolls = 10,
				TournamentLog = 11
			},
			RoleIds = new()
			{
				Administrator = 101,
				Deputy = 102,
				DiscordAdmin = 103,
				Members = 104,
				MustReadRules = 105,
				Nlbe = 106,
				Nlbe2 = 107,
				Noob = 108
			}
		};

		_loggerMock = Substitute.For<ILogger<PermissionCheckService>>();
		_guildMock = Substitute.For<IDiscordGuild>();
		_botMock = Substitute.For<IDiscordMember>();
		_botMock.Permissions.Returns(Permissions.ManageRoles | Permissions.ManageNicknames | Permissions.KickMembers);
		_botMock.Hierarchy.Returns(50);
		_guildMock.CurrentMember.Returns(_botMock);

		for (ulong id = 1; id <= 11; id++)
		{
			SetupChannel(id, AllNeeded);
		}

		for (ulong id = 101; id <= 108; id++)
		{
			SetupRole(id, 10);
		}

		IOptions<BotOptions> options = Substitute.For<IOptions<BotOptions>>();
		options.Value.Returns(_options);
		_alertsOptions = new AlertsOptions();
		_service = new PermissionCheckService(options, Options.Create(_alertsOptions), _loggerMock);
	}

	[TestMethod]
	public void Check_ReportsMissingPermissionsInTheAlertsChannel_WhenAlertsHaveTheirOwnChannel()
	{
		// Arrange.
		_alertsOptions.ChannelId = 20;
		SetupChannel(20, Permissions.AccessChannels | Permissions.SendMessages);

		// Act.
		int problems = _service.Check(_guildMock);

		// Assert.
		Assert.AreEqual(1, problems);
		VerifyLogged(LogLevel.Error, "EmbedLinks in channel channel-20 (20) of setting Alerts:ChannelId");
	}

	[TestMethod]
	public void Check_ReportsAMissingAlertsChannel_WhenAlertsHaveTheirOwnChannel()
	{
		// Arrange.
		_alertsOptions.ChannelId = 20;
		_guildMock.GetChannel(20).Returns((IDiscordChannel?) null);

		// Act.
		int problems = _service.Check(_guildMock);

		// Assert.
		Assert.AreEqual(1, problems);
		VerifyLogged(LogLevel.Error, "Channel 20 of setting Alerts:ChannelId does not exist");
	}

	[TestMethod]
	[DataRow(true, 0ul, DisplayName = "No channel of their own: the Bot Notifications channel is used")]
	[DataRow(false, 20ul, DisplayName = "Alerts are switched off")]
	public void Check_SkipsTheAlertsChannel_WhenAlertsUseBotNotificationsOrAreDisabled(bool enabled, ulong channelId)
	{
		// Arrange.
		_alertsOptions.Enabled = enabled;
		_alertsOptions.ChannelId = channelId;

		// Act.
		int problems = _service.Check(_guildMock);

		// Assert.
		Assert.AreEqual(0, problems);
		_guildMock.DidNotReceive().GetChannel(20);
	}

	[TestMethod]
	public void Check_ReturnsZeroAndLogsInformation_WhenEverythingIsInPlace()
	{
		// Act.
		int problems = _service.Check(_guildMock);

		// Assert.
		Assert.AreEqual(0, problems);
		VerifyLogged(LogLevel.Information, "Permission check passed");
		VerifyNotLogged(LogLevel.Error);
	}

	[TestMethod]
	public void Check_SkipsChannelsOfDisabledFeatures()
	{
		// Arrange.
		_guildMock.GetChannel(10).Returns((IDiscordChannel?) null);
		_guildMock.GetChannel(11).Returns((IDiscordChannel?) null);

		// Act.
		int problems = _service.Check(_guildMock);

		// Assert.
		Assert.AreEqual(0, problems);
	}

	[TestMethod]
	public void Check_ReportsAMissingChannel_OfAnEnabledFeature()
	{
		// Arrange.
		_options.Features.Polls = true;
		_guildMock.GetChannel(10).Returns((IDiscordChannel?) null);

		// Act.
		int problems = _service.Check(_guildMock);

		// Assert.
		Assert.AreEqual(1, problems);
		VerifyLogged(LogLevel.Error, "ChannelIds:DeputiesPolls does not exist");
		VerifyLogged(LogLevel.Error, "found 1 problem(s)");
	}

	[TestMethod]
	public void Check_IgnoresTheDeputiesChannel_WhenItIsNotConfiguredAndPollsAreDisabled()
	{
		// Arrange.
		_options.ChannelIds.Deputies = 0;
		_guildMock.GetChannel(0).Returns((IDiscordChannel?) null);

		// Act.
		int problems = _service.Check(_guildMock);

		// Assert.
		Assert.AreEqual(0, problems);
	}

	[TestMethod]
	[DataRow(false)]
	[DataRow(true)]
	public void Check_ReportsMissingPermissionsInTheDeputiesChannel(bool polls)
	{
		// Arrange.
		_options.Features.Polls = polls;
		SetupChannel(9, Permissions.AccessChannels | Permissions.SendMessages | Permissions.EmbedLinks);

		// Act.
		int problems = _service.Check(_guildMock);

		// Assert.
		Assert.AreEqual(1, problems);
		VerifyLogged(LogLevel.Error, "AddReactions, ManageMessages, ReadMessageHistory, MentionEveryone in channel channel-9 (9) of setting ChannelIds:Deputies");
	}

	[TestMethod]
	public void Check_ReportsTheChannelId_WhenDiscordHidesTheChannelName()
	{
		// Arrange.
		SetupChannel(8, Permissions.None);
		_guildMock.GetChannel(8)!.Name.Returns("___hidden___");

		// Act.
		int problems = _service.Check(_guildMock);

		// Assert.
		Assert.AreEqual(1, problems);
		VerifyLogged(LogLevel.Error, "The bot cannot see channel 8 of setting ChannelIds:HallOfFame, so Discord hides its name. Give the bot's role AccessChannels, SendMessages");
	}

	[TestMethod]
	public void Check_ReportsMissingChannelPermissions()
	{
		// Arrange.
		SetupChannel(8, Permissions.AccessChannels | Permissions.SendMessages);

		// Act.
		int problems = _service.Check(_guildMock);

		// Assert.
		Assert.AreEqual(1, problems);
		VerifyLogged(LogLevel.Error, "ManageMessages, EmbedLinks, ReadMessageHistory in channel channel-8 (8) of setting ChannelIds:HallOfFame");
	}

	[TestMethod]
	public void Check_AcceptsAnyChannel_WhenTheBotIsAdministrator()
	{
		// Arrange.
		SetupChannel(8, Permissions.Administrator);

		// Act.
		int problems = _service.Check(_guildMock);

		// Assert.
		Assert.AreEqual(0, problems);
	}

	[TestMethod]
	public void Check_ReportsMissingServerPermissions()
	{
		// Arrange.
		_botMock.Permissions.Returns(Permissions.ManageRoles);

		// Act.
		int problems = _service.Check(_guildMock);

		// Assert.
		Assert.AreEqual(1, problems);
		VerifyLogged(LogLevel.Error, "server permission(s) KickMembers, ManageNicknames");
	}

	[TestMethod]
	public void Check_ReportsAMissingRole()
	{
		// Arrange.
		_guildMock.GetRole(102).Returns((IDiscordRole?) null);

		// Act.
		int problems = _service.Check(_guildMock);

		// Assert.
		Assert.AreEqual(1, problems);
		VerifyLogged(LogLevel.Error, "Role 102 of setting RoleIds:Deputy does not exist");
	}

	[TestMethod]
	public void Check_ReportsARoleAboveTheBot_OnlyWhenTheBotManagesIt()
	{
		// Arrange.
		SetupRole(101, 60); // Administrator: not managed by the bot.
		SetupRole(108, 50); // Noob: must be below the bot.

		// Act.
		int problems = _service.Check(_guildMock);

		// Assert.
		Assert.AreEqual(1, problems);
		VerifyLogged(LogLevel.Error, "Role role-108 (RoleIds:Noob) is not below the bot's highest role");
	}

	[TestMethod]
	public void Check_ReturnsOne_WhenTheBotIsNotAMember()
	{
		// Arrange.
		_guildMock.CurrentMember.Returns((IDiscordMember?) null);

		// Act.
		int problems = _service.Check(_guildMock);

		// Assert.
		Assert.AreEqual(1, problems);
		VerifyLogged(LogLevel.Error, "Permission check skipped");
	}

	[TestMethod]
	public void Check_ThrowsArgumentNullException_WhenGuildIsNull()
	{
		// Act & Assert.
		Assert.ThrowsExactly<ArgumentNullException>(() => _service.Check(null!));
	}

	[TestMethod]
	public void Constructor_ThrowsArgumentNullException_WhenAnyDependencyIsNull()
	{
		// Act & Assert.
		Assert.ThrowsExactly<ArgumentNullException>(() => new PermissionCheckService(null!, Options.Create(_alertsOptions), _loggerMock));
		Assert.ThrowsExactly<ArgumentNullException>(() => new PermissionCheckService(Options.Create(_options), null!, _loggerMock));
		Assert.ThrowsExactly<ArgumentNullException>(() => new PermissionCheckService(Options.Create(_options), Options.Create(_alertsOptions), null!));
	}

	private void SetupChannel(ulong id, Permissions permissions)
	{
		IDiscordChannel channel = Substitute.For<IDiscordChannel>();
		channel.Name.Returns($"channel-{id}");
		channel.PermissionsFor(_botMock).Returns(permissions);
		_guildMock.GetChannel(id).Returns(channel);
	}

	private void SetupRole(ulong id, int position)
	{
		IDiscordRole role = Substitute.For<IDiscordRole>();
		role.Name.Returns($"role-{id}");
		role.Position.Returns(position);
		_guildMock.GetRole(id).Returns(role);
	}

	private void VerifyLogged(LogLevel level, string text)
	{
		_loggerMock.Received().Log(level, Arg.Any<EventId>(), Arg.Is<object>(v => v.ToString()!.Contains(text)), null, Arg.Any<Func<object, Exception?, string>>());
	}

	private void VerifyNotLogged(LogLevel level)
	{
		_loggerMock.DidNotReceive().Log(level, Arg.Any<EventId>(), Arg.Any<object>(), Arg.Any<Exception?>(), Arg.Any<Func<object, Exception?, string>>());
	}
}
