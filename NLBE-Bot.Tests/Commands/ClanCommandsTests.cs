namespace NLBE_Bot.Tests.Commands;

using Microsoft.Extensions.Logging;
using NLBE_Bot.Commands;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Models;
using NSubstitute;
using WorldOfTanksBlitzApi.Models;

[TestClass]
public class ClanCommandsTests : CommandTestsBase
{
	private ClanCommands? _commands;

	[TestInitialize]
	public void Setup()
	{
		ILogger<ClanCommands> logger = Substitute.For<ILogger<ClanCommands>>();
		_loggerMock = logger;
		_commands = new ClanCommands(logger, CreateServices(), CreateLookups());
	}

	[TestMethod]
	public async Task HandleClan_ShowsClanInfo_WhenClanIsFound()
	{
		// Arrange.
		SetCommand("Clan");
		WotbClanListItem clan = new()
		{
			ClanId = 42,
			Tag = "NLBE"
		};
		WotbClanInfo clanInfo = new()
		{
			ClanId = 42,
			Tag = "NLBE"
		};
		_clanServiceMock!.SearchForClan(_channelMock!, _memberMock!, "TestGuild", "NLBE", false, Arg.Any<IDiscordUser>()).Returns(clan);
		_clansRepositoryMock!.GetByIdAsync(42).Returns(clanInfo);

		// Act.
		await _commands!.HandleClan(_ctxMock!, "NLBE");

		// Assert.
		await _clanServiceMock.Received(1).ShowClanInfo(_channelMock!, clanInfo);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().SayNoResults(default!, default!);
		await _messageServiceMock!.Received(1).ConfirmCommandExecuted(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandFailed(default!);
	}

	[TestMethod]
	public async Task HandleClan_SaysNoResults_WhenClanInfoCannotBeLoaded()
	{
		// Arrange.
		SetCommand("Clan");
		_clanServiceMock!.SearchForClan(_channelMock!, _memberMock!, "TestGuild", "NLBE", false, Arg.Any<IDiscordUser>()).Returns(new WotbClanListItem() { ClanId = 42 });
		_clansRepositoryMock!.GetByIdAsync(42).Returns((WotbClanInfo?) null);

		// Act.
		await _commands!.HandleClan(_ctxMock!, "NLBE");

		// Assert.
		await _clanServiceMock.DidNotReceiveWithAnyArgs().ShowClanInfo(default!, default!);
		await _messageServiceMock!.Received(1).SayNoResults(_channelMock!, "Geen clan gevonden met deze naam");
		VerifyLogged(LogLevel.Information, "Clan not shown: the details of clan  (42) could not be loaded.");
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandExecuted(default!);
	}

	[TestMethod]
	public async Task HandleClan_SaysNoResults_WhenNoClanIsFound()
	{
		// Arrange.
		SetCommand("Clan");
		_clanServiceMock!.SearchForClan(_channelMock!, _memberMock!, "TestGuild", "XYZ", false, Arg.Any<IDiscordUser>()).Returns((WotbClanListItem?) null);

		// Act.
		await _commands!.HandleClan(_ctxMock!, "XYZ");

		// Assert.
		await _messageServiceMock!.Received(1).SayNoResults(_channelMock!, "Geen clan gevonden met deze naam");
		VerifyLogged(LogLevel.Information, "Clan not shown: no clan found for XYZ.");
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandExecuted(default!);
	}

	[TestMethod]
	public async Task HandleClanMembers_ShowsMembersOfFoundClan()
	{
		// Arrange.
		SetCommand("Clanmembers");
		WotbClanListItem clan = new()
		{
			ClanId = 42,
			Tag = "NLBE",
			MembersCount = 2
		};
		WotbClanInfo clanInfo = new()
		{
			ClanId = 42,
			Members = [new WotbClanMember() { AccountName = "b" }, new WotbClanMember() { AccountName = "a" }]
		};
		_clanServiceMock!.SearchForClan(_channelMock!, _memberMock!, "TestGuild", "NLBE", true, Arg.Any<IDiscordUser>()).Returns(clan);
		_clansRepositoryMock!.GetByIdAsync(42, true).Returns(clanInfo);
		_userServiceMock!.ListInPlayerEmbed(3, Arg.Any<List<WotbClanMember>>(), Arg.Any<string>(), _guildMock!).Returns([]);

		// Act.
		await _commands!.HandleClanMembers(_ctxMock!, "NLBE");

		// Assert.
		await _userServiceMock!.Received(1).ListInPlayerEmbed(3, Arg.Is<List<WotbClanMember>>(l => l[0].AccountName == "a"), string.Empty, _guildMock!);
		await _messageServiceMock!.Received(1).CreateEmbed(_channelMock!, Arg.Is<EmbedOptions>(o => o.Title == "Clanmembers van [NLBE] (Gevonden: 2) (Gesorteerd: alfabetisch)"));
		await _messageServiceMock!.Received(1).ConfirmCommandExecuted(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandFailed(default!);
	}

	[TestMethod]
	public async Task HandleClanMembers_SaysNoResults_WhenClanIsNotFound()
	{
		// Arrange.
		SetCommand("Clanmembers");
		_clanServiceMock!.SearchForClan(_channelMock!, _memberMock!, "TestGuild", "XYZ", true, Arg.Any<IDiscordUser>()).Returns((WotbClanListItem?) null);

		// Act.
		await _commands!.HandleClanMembers(_ctxMock!, "XYZ");

		// Assert.
		await _messageServiceMock!.Received(1).SayNoResults(_channelMock!, "Geen clan gevonden met deze naam");
		VerifyLogged(LogLevel.Information, "Clan members not shown: no clan found for XYZ.");
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandExecuted(default!);
	}

	[TestMethod]
	public async Task HandleClanMembers_JoinsTheWordsAfterTheOption_WhenSeveralWordsAreGiven()
	{
		// Arrange.
		SetCommand("Clanmembers");
		_clanServiceMock!.SearchForClan(_channelMock!, _memberMock!, "TestGuild", "Some Clan", true, Arg.Any<IDiscordUser>()).Returns((WotbClanListItem?) null);

		// Act.
		await _commands!.HandleClanMembers(_ctxMock!, "-d", "Some", "Clan");

		// Assert.
		await _clanServiceMock.Received(1).SearchForClan(_channelMock!, _memberMock!, "TestGuild", "Some Clan", true, Arg.Any<IDiscordUser>());
	}

	[TestMethod]
	public async Task HandleClanMembers_JoinsAllWords_WhenNoOptionIsGiven()
	{
		// Arrange.
		SetCommand("Clanmembers");
		_clanServiceMock!.SearchForClan(_channelMock!, _memberMock!, "TestGuild", "Some Clan", true, Arg.Any<IDiscordUser>()).Returns((WotbClanListItem?) null);

		// Act.
		await _commands!.HandleClanMembers(_ctxMock!, "Some", "Clan");

		// Assert.
		await _clanServiceMock.Received(1).SearchForClan(_channelMock!, _memberMock!, "TestGuild", "Some Clan", true, Arg.Any<IDiscordUser>());
	}

	[TestMethod]
	public async Task HandleClanMembers_KeepsTheOrder_WhenSortedByLastActive()
	{
		// Arrange.
		SetCommand("Clanmembers");
		WotbClanInfo clanInfo = new()
		{
			ClanId = 42,
			Members = [new WotbClanMember() { AccountName = "b" }, new WotbClanMember() { AccountName = "a" }]
		};
		_clanServiceMock!.SearchForClan(_channelMock!, _memberMock!, "TestGuild", "NLBE", true, Arg.Any<IDiscordUser>()).Returns(new WotbClanListItem { ClanId = 42, Tag = "NLBE", MembersCount = 2 });
		_clansRepositoryMock!.GetByIdAsync(42, true).Returns(clanInfo);
		_userServiceMock!.ListInPlayerEmbed(3, Arg.Any<List<WotbClanMember>>(), Arg.Any<string>(), _guildMock!).Returns([]);

		// Act.
		await _commands!.HandleClanMembers(_ctxMock!, "-d", "NLBE");

		// Assert.
		await _userServiceMock.Received(1).ListInPlayerEmbed(3, Arg.Is<List<WotbClanMember>>(l => l[0].AccountName == "b"), "-d", _guildMock!);
		await _messageServiceMock!.Received(1).CreateEmbed(_channelMock!, Arg.Is<EmbedOptions>(o => o.Title == "Clanmembers van [NLBE] (Gevonden: 2) (Gesorteerd: laatst actief)"));
	}

	[TestMethod]
	public void Constructor_ThrowsArgumentNullException_WhenAnyDependencyIsNull()
	{
		// Arrange.
		ILogger<ClanCommands> logger = Substitute.For<ILogger<ClanCommands>>();

		// Act & Assert.
		Assert.ThrowsExactly<ArgumentNullException>(() => new ClanCommands(null!, CreateServices(), CreateLookups()));
		Assert.ThrowsExactly<ArgumentNullException>(() => new ClanCommands(logger, null!, CreateLookups()));
		Assert.ThrowsExactly<ArgumentNullException>(() => new ClanCommands(logger, CreateServices(), null!));
	}
}
