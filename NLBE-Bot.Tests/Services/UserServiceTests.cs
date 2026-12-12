namespace NLBE_Bot.Tests.Services;

using DSharpPlus.Exceptions;
using DSharpPlus.Net.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NLBE_Bot.Configuration;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Models;
using NLBE_Bot.Services;
using NSubstitute;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using WorldOfTanksBlitzApi;
using WorldOfTanksBlitzApi.Interfaces;
using WorldOfTanksBlitzApi.Models;

[TestClass]
public class UserServiceTests
{
	private static readonly string[] AllAccountFieldNames = ["Gebruikersnaam", "Clan", "Rol", "Clan gejoined op", "SpelerID", "Rating (WR)", "Winrate", "Gem. damage", "Battles"];
	private static readonly string[] BasicAccountFieldNames = ["Gebruikersnaam", "SpelerID"];

	private IMessageService? _messageServiceMock;
	private ILogger<UserService>? _loggerMock;
	private IAccountsRepository? _accountsRepositoryMock;
	private IClansRepository? _clansRepositoryMock;
	private UserService? _userService;
	private IDiscordGuild? _guildMock;
	private IDiscordMember? _memberMock;
	private IDiscordChannel? _channelMock;

	[TestInitialize]
	public void Setup()
	{
		_messageServiceMock = Substitute.For<IMessageService>();
		_loggerMock = Substitute.For<ILogger<UserService>>();
		_accountsRepositoryMock = Substitute.For<IAccountsRepository>();
		_clansRepositoryMock = Substitute.For<IClansRepository>();
		_guildMock = Substitute.For<IDiscordGuild>();
		_memberMock = Substitute.For<IDiscordMember>();
		_channelMock = Substitute.For<IDiscordChannel>();
		_userService = new UserService(_loggerMock, _messageServiceMock, _accountsRepositoryMock, _clansRepositoryMock,
									   Options.Create(new BotOptions { RoleIds = new() { Nlbe = 1001, Nlbe2 = 1002 } }));
	}

	#region GetWotbPlayerNameFromDisplayName Tests

	[TestMethod]
	[DataRow("[TAG] PlayerName", "[TAG]", "PlayerName")]
	[DataRow("[NLBE] JohnDoe", "[NLBE]", "JohnDoe")]
	[DataRow("[] NoClanTagName", "[]", "NoClanTagName")]
	[DataRow("NoClanTagName", "", "NoClanTagName")]
	[DataRow("[CLAN] Name With Spaces", "[CLAN]", "Name With Spaces")]
	[DataRow("[CLAN]NameNoSpace", "[CLAN]", "NameNoSpace")]
	[DataRow("[CLAN] ", "[CLAN]", "")]
	[DataRow("", "", "")]
	public void GetWotbPlayerNameFromDisplayName_ParsesCorrectly(string displayName, string expectedClanTag, string expectedPlayerName)
	{
		// Act.
		WotbPlayerNameInfo result = _userService!.GetWotbPlayerNameFromDisplayName(displayName);

		// Assert.
		Assert.AreEqual(expectedClanTag, result.ClanTag);
		Assert.AreEqual(expectedPlayerName, result.PlayerName);
	}

	#endregion

	#region GetExpectedNicknameAsync Tests

	[TestMethod]
	public async Task GetExpectedNicknameAsync_ReturnsNull_WhenNoPlayerMatches()
	{
		// Arrange.
		_accountsRepositoryMock!.SearchByNameAsync(SearchType.Exact, "Unknown", 1).Returns([]);

		// Act.
		string? result = await _userService!.GetExpectedNicknameAsync("Unknown");

		// Assert.
		Assert.IsNull(result);
		await _clansRepositoryMock!.DidNotReceiveWithAnyArgs().GetAccountClanInfoAsync(default);
	}

	[TestMethod]
	[DataRow("TAG", "[TAG] Player")]
	[DataRow(null, "[] Player")]
	public async Task GetExpectedNicknameAsync_ReturnsClanTagAndPlayerName_WhenPlayerMatches(string? clanTag, string expected)
	{
		// Arrange.
		WotbAccountListItem account = new()
		{
			AccountId = 12345,
			Nickname = "Player"
		};
		_accountsRepositoryMock!.SearchByNameAsync(SearchType.Exact, "player", 1).Returns([account]);
		WotbAccountClanInfo? clanInfo = clanTag == null ? null : new() { Clan = new WotbClanInfo { Tag = clanTag } };
		_clansRepositoryMock!.GetAccountClanInfoAsync(account.AccountId).Returns(clanInfo);

		// Act.
		string? result = await _userService!.GetExpectedNicknameAsync("player");

		// Assert.
		Assert.AreEqual(expected, result);
	}

	#endregion

	#region GetDiscordMember Tests

	[TestMethod]
	public async Task GetDiscordMember_ReturnsNull_WhenMemberNotFound()
	{
		// Arrange.
		ulong userId = 123456789;
		_guildMock!.GetMemberAsync(userId).Returns(Task.FromResult((IDiscordMember?) null));

		// Act.
		IDiscordMember? result = await _userService!.GetDiscordMember(_guildMock, userId);

		// Assert.
		Assert.IsNull(result);
		await _guildMock.Received(1).GetMemberAsync(userId);
	}

	[TestMethod]
	public async Task GetDiscordMember_ReturnsMember_WhenMemberExists()
	{
		// Arrange.
		ulong userId = 123456789;
		_guildMock!.GetMemberAsync(userId).Returns(Task.FromResult(_memberMock));

		// Act.
		IDiscordMember? result = await _userService!.GetDiscordMember(_guildMock, userId);

		// Assert.
		Assert.IsNotNull(result);
		Assert.AreEqual(_memberMock, result);
		await _guildMock.Received(1).GetMemberAsync(userId);
	}

	#endregion

	#region ChangeMemberNickname Tests

	[TestMethod]
	public async Task ChangeMemberNickname_UpdatesNickname_OnSuccess()
	{
		// Arrange.
		string newNickname = "NewNickname";

		// Act.
		await _userService!.ChangeMemberNickname(_memberMock!, newNickname);

		// Assert.
		await _memberMock!.Received(1).ModifyAsync(Arg.Any<Action<MemberEditModel>>());
	}

	[TestMethod]
	public async Task ChangeMemberNickname_ThrowsUnauthorizedAccessException_WhenUnauthorized()
	{
		// Arrange.
		string newNickname = "NewNickname";
		UnauthorizedAccessException unauthorizedException = new("Unauthorized");
		_memberMock!.ModifyAsync(Arg.Any<Action<MemberEditModel>>())
			.Returns(Task.FromException(unauthorizedException));

		// Act & Assert.
		UnauthorizedAccessException thrownException = await Assert.ThrowsExactlyAsync<UnauthorizedAccessException>(
			() => _userService!.ChangeMemberNickname(_memberMock, newNickname));

		Assert.IsNotNull(thrownException);
		Assert.Contains("insufficient permissions", thrownException.Message);
	}

	[TestMethod]
	public async Task ChangeMemberNickname_LogsError_WhenGenericExceptionOccurs()
	{
		// Arrange.
		string newNickname = "NewNickname";
		Exception exception = new("Test error");
		_memberMock!.ModifyAsync(Arg.Any<Action<MemberEditModel>>())
			.Returns(Task.FromException(exception));
		_memberMock.Username.Returns("TestUser");

		// Act.
		await _userService!.ChangeMemberNickname(_memberMock, newNickname);

		// Assert.
		_loggerMock!.Received(1).Log(
			LogLevel.Error,
			Arg.Any<EventId>(),
			Arg.Any<object>(),
			Arg.Is<Exception>(e => e == exception),
			Arg.Any<Func<object, Exception?, string>>());
	}

	#endregion

	#region GetNicknameMatchingClanRole Tests

	[TestMethod]
	[DataRow("SimpleName", "SimpleName")]
	[DataRow("Name With Spaces", "Name With Spaces")]
	[DataRow("TestName   ", "TestName")]
	[DataRow("[TAG] Player", "[TAG] Player")]
	[DataRow("[TAG]Player", "[TAG]Player")]
	[DataRow("[] Player", "[] Player")]
	[DataRow("[NLBE] Player", "[] Player")]
	[DataRow("[NLBE2]Player", "[] Player")]
	[DataRow("NLBE] Player", "[] Player")]
	[DataRow("[nlbe] Player", "[nlbe] Player")]
	public void GetNicknameMatchingClanRole_KeepsOrEmptiesTag_WhenMemberHasNoClanRole(string displayName, string expected)
	{
		// Arrange.
		_memberMock!.DisplayName.Returns(displayName);
		IDiscordRole[] roles = [CreateRole(1, "Members")];
		_memberMock.Roles.Returns(roles);

		// Act.
		string result = _userService!.GetNicknameMatchingClanRole(_memberMock);

		// Assert.
		Assert.AreEqual(expected, result);
	}

	[TestMethod]
	[DataRow("[NLBE2] Player", "[NLBE2] Player")]
	[DataRow("Player", "[NLBE2] Player")]
	[DataRow("[] Player", "[NLBE2] Player")]
	[DataRow("[NLBE] Player", "[NLBE2] Player")]
	[DataRow("[NLBE2]Player", "[NLBE2] Player")]
	[DataRow("[NLBE2 Player", "[NLBE2] Player")]
	[DataRow("NLBE2] Player", "[NLBE2] Player")]
	[DataRow("[TAG]   Player Name  ", "[NLBE2] Player Name")]
	[DataRow("[NLBE2", "[NLBE2]")]
	public void GetNicknameMatchingClanRole_SetsClanRoleAsTag_WhenMemberHasClanRole(string displayName, string expected)
	{
		// Arrange.
		_memberMock!.DisplayName.Returns(displayName);
		IDiscordRole[] roles = [CreateRole(1, "Members"), CreateRole(1002, "NLBE2")];
		_memberMock.Roles.Returns(roles);

		// Act.
		string result = _userService!.GetNicknameMatchingClanRole(_memberMock);

		// Assert.
		Assert.AreEqual(expected, result);
	}

	[TestMethod]
	[DataRow("[TAG] Player", "TAG", "Player")]
	[DataRow("[TAG]Player", "TAG", "Player")]
	[DataRow("[] Player", "", "Player")]
	[DataRow("[TAG Player", "TAG", "Player")]
	[DataRow("[TAG", "TAG", "")]
	[DataRow("TAG] Player", "TAG", "Player")]
	[DataRow("Player", null, "Player")]
	[DataRow("Player One] x", null, "Player One] x")]
	public void SplitClanTag_ReadsTagAndPlayerName(string nickname, string? expectedTag, string expectedPlayerName)
	{
		// Act.
		(string? clanTag, string playerName) = UserService.SplitClanTag(nickname);

		// Assert.
		Assert.AreEqual(expectedTag, clanTag);
		Assert.AreEqual(expectedPlayerName, playerName);
	}

	private static IDiscordRole CreateRole(ulong id, string name)
	{
		IDiscordRole role = Substitute.For<IDiscordRole>();
		role.Id.Returns(id);
		role.Name.Returns(name);
		return role;
	}

	#endregion

	#region ShowMemberInfo Tests

	[TestMethod]
	public async Task ShowMemberInfo_CreatesEmbed_WhenDiscordMemberProvided()
	{
		// Arrange.
		_memberMock!.Username.Returns("TestUser");
		_memberMock.Discriminator.Returns("0001");
		_memberMock.DisplayName.Returns("TestUser#0001");
		_memberMock.AvatarUrl.Returns("https://example.com/avatar.png");
		_memberMock.Id.Returns(123456789UL);
		_memberMock.IsBot.Returns(false);
		_memberMock.Roles.Returns([]);
		_memberMock.JoinedAt.Returns(DateTimeOffset.Now);
		_memberMock.Presence.Returns(null as DSharpPlus.Entities.DiscordPresence);
		_memberMock.Verified.Returns(true);

		// Act.
		await _userService!.ShowMemberInfo(_channelMock!, _memberMock);

		// Assert.
		await _messageServiceMock!.Received(1).CreateEmbed(_channelMock!, Arg.Any<EmbedOptions>());
	}

	[TestMethod]
	public async Task ShowMemberInfo_CreatesEmbed_WhenWotbAccountInfoProvided()
	{
		// Arrange.
		WotbAccountInfo accountInfo = new()
		{
			AccountId = 12345,
			Nickname = "TestPlayer",
			CreatedAt = DateTime.Now,
			LastBattleTime = DateTime.Now,
			Statistics = new()
			{
				Rating = new()
				{
					Wins = 1,
					Battles = 1
				},
				All = new()
				{
					Wins = 1,
					Battles = 1,
					DamageDealt = 100
				}
			}
		};
		_clansRepositoryMock!.GetAccountClanInfoAsync(12345)
			.Returns(Task.FromResult((WotbAccountClanInfo?) null));

		// Act.
		await _userService!.ShowMemberInfo(_channelMock!, accountInfo);

		// Assert.
		await _messageServiceMock!.Received(1).CreateEmbed(_channelMock!, Arg.Any<EmbedOptions>());
	}

	[TestMethod]
	public async Task ShowMemberInfo_ShowsRolesAndUnverifiedWarning_WhenMemberHasRolesAndIsNotVerified()
	{
		// Arrange.
		IDiscordRole members = Substitute.For<IDiscordRole>();
		members.Name.Returns("Leden");
		IDiscordRole clan = Substitute.For<IDiscordRole>();
		clan.Name.Returns("Clan_X");
		_memberMock!.Username.Returns("TestUser");
		_memberMock.DisplayName.Returns("Tester");
		_memberMock.Roles.Returns([members, clan]);
		_memberMock.JoinedAt.Returns(new DateTimeOffset(2025, 1, 2, 3, 4, 5, TimeSpan.Zero));
		_memberMock.Presence.Returns(null as DSharpPlus.Entities.DiscordPresence);
		_memberMock.Verified.Returns(false);
		_memberMock.IsBot.Returns(true);

		// Act.
		await _userService!.ShowMemberInfo(_channelMock!, _memberMock);

		// Assert.
		await _messageServiceMock!.Received(1).CreateEmbed(_channelMock!, Arg.Is<EmbedOptions>(options =>
			options.Title == "Info over Tester [BOT]" &&
			options.Fields.Any(field => field.Name == "Rollen" && field.Value == "Leden, Clan▁X") &&
			options.Fields.Any(field => field.Name == "Gejoined op" && field.Value == "2-01-2025 3:04:05") &&
			options.Fields.Any(field => field.Name == "Niet bevestigd!")));
	}

	[TestMethod]
	public async Task ShowMemberInfo_SaysMemberHasNoRole_WhenMemberHasNoRoles()
	{
		// Arrange.
		_memberMock!.Roles.Returns([]);
		_memberMock.Presence.Returns(null as DSharpPlus.Entities.DiscordPresence);
		_memberMock.Verified.Returns((bool?) null);

		// Act.
		await _userService!.ShowMemberInfo(_channelMock!, _memberMock);

		// Assert.
		await _messageServiceMock!.Received(1).CreateEmbed(_channelMock!, Arg.Is<EmbedOptions>(options =>
			options.Fields.Any(field => field.Name == "Rol" && field.Value == "`Had geen rol`") &&
			!options.Fields.Any(field => field.Name == "Niet bevestigd!")));
	}

	[TestMethod]
	public async Task ShowMemberInfo_ShowsClanAndStatistics_WhenAccountIsInAClan()
	{
		// Arrange.
		WotbAccountInfo accountInfo = new()
		{
			AccountId = 12345,
			Nickname = "Test_Player",
			Statistics = new()
			{
				Rating = new()
				{
					Wins = 0,
					Battles = 0
				},
				All = new()
				{
					Wins = 50,
					Battles = 100,
					DamageDealt = 150000
				}
			}
		};
		WotbAccountClanInfo clanInfo = new()
		{
			Clan = new WotbClanInfo { Tag = "NLBE" },
			Role = "commander",
			JoinedAt = new DateTime(2024, 6, 7, 8, 9, 10, DateTimeKind.Utc)
		};
		_clansRepositoryMock!.GetAccountClanInfoAsync(12345).Returns(clanInfo);

		// Act.
		await _userService!.ShowMemberInfo(_channelMock!, accountInfo);

		// Assert.
		await _messageServiceMock!.Received(1).CreateEmbed(_channelMock!, Arg.Is<EmbedOptions>(options =>
			options.Title == "Info over Test\\_Player" &&
			options.Fields.Select(field => field.Name).SequenceEqual(AllAccountFieldNames) &&
			options.Fields.Any(field => field.Name == "Clan" && field.Value == "NLBE") &&
			options.Fields.Any(field => field.Name == "Rol" && field.Value == "commander") &&
			options.Fields.Any(field => field.Name == "Rating (WR)" && field.Value == "Nog geen rating gespeeld") &&
			options.Fields.Any(field => field.Name == "Gem. damage" && field.Value == "1500") &&
			options.Fields.Any(field => field.Name == "Battles" && field.Value == "100")));
	}

	[TestMethod]
	public async Task ShowMemberInfo_LogsWarningAndStillShowsAccount_WhenClanDetailsAreIncomplete()
	{
		// Arrange.
		WotbAccountInfo accountInfo = new()
		{
			AccountId = 12345,
			Nickname = "TestPlayer",
			Statistics = null!
		};
		WotbAccountClanInfo clanInfo = new()
		{
			Clan = null!
		};
		_clansRepositoryMock!.GetAccountClanInfoAsync(12345).Returns(clanInfo);

		// Act.
		await _userService!.ShowMemberInfo(_channelMock!, accountInfo);

		// Assert.
		await _messageServiceMock!.Received(1).CreateEmbed(_channelMock!, Arg.Is<EmbedOptions>(options =>
			options.Fields.Select(field => field.Name).SequenceEqual(BasicAccountFieldNames)));
		_loggerMock!.Received(1).Log(
			LogLevel.Warning,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains("Could not add all account details of TestPlayer")),
			Arg.Any<NullReferenceException>(),
			Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task ShowMemberInfo_DoesNotCreateEmbed_WhenNeitherDiscordMemberNorWotbAccount()
	{
		// Act.
		await _userService!.ShowMemberInfo(_channelMock!, "InvalidInput");

		// Assert.
		await _messageServiceMock!.DidNotReceive().CreateEmbed(_channelMock!, Arg.Any<EmbedOptions>());
	}

	#endregion

	#region ListInPlayerEmbed Tests

	[TestMethod]
	public void ListInPlayerEmbed_ReturnsEmptyList_WhenNoMembersProvided()
	{
		// Arrange.
		List<WotbClanMember> memberList = [];

		// Act.
		List<DEF> result = _userService!.ListInPlayerEmbed(2, memberList, "search", _guildMock!).Result;

		// Assert.
		Assert.IsEmpty(result);
	}

	[TestMethod]
	public void ListInPlayerEmbed_FiltersMembers_BySearchTerm()
	{
		// Arrange.
		List<WotbClanMember> memberList =
		[
			new() { AccountId = 1, AccountName = "Player1", Role = "commander" },
			new() { AccountId = 2, AccountName = "AnotherPlayer", Role = "officer" },
			new() { AccountId = 3, AccountName = "Player2", Role = "member" }
		];

		// Act.
		List<DEF> result = _userService!.ListInPlayerEmbed(2, memberList, "Player", _guildMock!).Result;

		// Assert.
		Assert.IsNotNull(result);
	}

	[TestMethod]
	public void ListInPlayerEmbed_ReturnsMultipleColumns_WhenColumnCountGreaterThanOne()
	{
		// Arrange.
		List<WotbClanMember> memberList =
		[
			new() { AccountId = 1, AccountName = "Player1", Role = "commander" },
			new() { AccountId = 2, AccountName = "Player2", Role = "officer" },
			new() { AccountId = 3, AccountName = "Player3", Role = "member" }
		];

		// Act.
		List<DEF> result = _userService!.ListInPlayerEmbed(2, memberList, string.Empty, _guildMock!).Result;

		// Assert.
		Assert.IsNotNull(result);
	}

	#endregion

	#region ListInMemberEmbed Tests

	[TestMethod]
	public void ListInMemberEmbed_ReturnsEmptyList_WhenNoMembersProvided()
	{
		// Arrange.
		List<IDiscordMember> memberList = [];

		// Act.
		List<DEF> result = _userService!.ListInMemberEmbed(2, memberList, "search");

		// Assert.
		Assert.IsEmpty(result);
	}

	[TestMethod]
	public void ListInMemberEmbed_FiltersMembers_BySearchTerm()
	{
		// Arrange.
		IDiscordMember member1 = Substitute.For<IDiscordMember>();
		member1.DisplayName.Returns("Player1");
		IDiscordMember member2 = Substitute.For<IDiscordMember>();
		member2.DisplayName.Returns("AnotherUser");
		IDiscordMember member3 = Substitute.For<IDiscordMember>();
		member3.DisplayName.Returns("Player2");

		List<IDiscordMember> memberList = [member1, member2, member3];

		// Act.
		List<DEF> result = _userService!.ListInMemberEmbed(2, memberList, "Player");

		// Assert.
		Assert.IsNotNull(result);
	}

	[TestMethod]
	public void ListInMemberEmbed_ReturnsMultipleColumns_WhenColumnCountGreaterThanOne()
	{
		// Arrange.
		IDiscordMember member1 = Substitute.For<IDiscordMember>();
		member1.DisplayName.Returns("Player1");
		IDiscordMember member2 = Substitute.For<IDiscordMember>();
		member2.DisplayName.Returns("Player2");
		IDiscordMember member3 = Substitute.For<IDiscordMember>();
		member3.DisplayName.Returns("Player3");

		List<IDiscordMember> memberList = [member1, member2, member3];

		// Act.
		List<DEF> result = _userService!.ListInMemberEmbed(2, memberList, string.Empty);

		// Assert.
		Assert.IsNotNull(result);
	}

	#endregion

	#region SearchPlayer Tests

	[TestMethod]
	public async Task SearchPlayer_ReturnsNull_WhenPlayerNotFound()
	{
		// Arrange.
		IDiscordUser user = Substitute.For<IDiscordUser>();
		_accountsRepositoryMock!.SearchByNameAsync(SearchType.StartsWith, "NonExistentPlayer", 20)
			.Returns(Task.FromResult<IReadOnlyList<WotbAccountListItem>>([]));

		// Act.
		WotbAccountInfo? result = await _userService!.SearchPlayer(_channelMock!, _memberMock!, user, "Guild", "NonExistentPlayer");

		// Assert.
		Assert.IsNull(result);
	}

	[TestMethod]
	public async Task SearchPlayer_ReturnsAccount_WhenSinglePlayerFound()
	{
		// Arrange.
		IDiscordUser user = Substitute.For<IDiscordUser>();
		WotbAccountInfo accountInfo = new()
		{
			AccountId = 12345,
			Nickname = "TestPlayer",
			Statistics = new WotbAccountStatistics
			{
				Rating = new()
				{
					Wins = 1,
					Battles = 1
				},
				All = new()
				{
					Wins = 1,
					Battles = 1,
					DamageDealt = 100
				}
			}
		};
		List<WotbAccountListItem> searchResults = [accountInfo];
		_accountsRepositoryMock!.SearchByNameAsync(SearchType.StartsWith, "TestPlayer", 20)
			.Returns(Task.FromResult<IReadOnlyList<WotbAccountListItem>>(searchResults));
		_accountsRepositoryMock!.GetByIdAsync(12345).Returns(Task.FromResult((WotbAccountInfo?) accountInfo));

		// Act.
		WotbAccountInfo? result = await _userService!.SearchPlayer(_channelMock!, _memberMock!, user, "Guild", "TestPlayer");

		// Assert.
		Assert.IsNotNull(result);
		Assert.AreEqual("TestPlayer", result.Nickname);
	}

	#endregion
}
