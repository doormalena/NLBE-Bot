namespace NLBE_Bot.Tests.Services;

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
	private static readonly string[] AllAccountFieldNames = ["Gebruikersnaam", "Clan", "Rol", "Clan gejoined op", "SpelerID", "Rating (WR)", "Winrate", "Gem. damage", "Battles", "BlitzStars"];
	private static readonly string[] EscapedChoiceNames = ["Test_one", "TestTwo"];
	private static readonly string[] SixPlayerNames = ["Anna", "Bob", "Carl", "Dirk", "Eva", "Fred"];
	private static readonly string[] SixMemberNames = ["Anna#0001", "Bob#0002", "Carl#0003", "Dirk#0004", "Eva#0005", "Fred#0006"];
	private static readonly string[] FirstColumnMemberNames = ["Anna#0001", "Bob#0002"];
	private static readonly string[] PlayersByLastBattle = ["Bob", "Carl", "Anna"];
	private static readonly string[] LetterRangeLabels = ["A - B", "C - D", "E - F"];
	private static readonly string[] SingleLetterLabels = ["A", "B"];
	private static readonly string[] RecencyLabels = ["Recentst", "minder recent", "minst recent"];
	private static readonly string[] BasicAccountFieldNames = ["Gebruikersnaam", "SpelerID", "BlitzStars"];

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
									   Options.Create(new BotOptions { RoleIds = new() { Nlbe = 1001, Nlbe2 = 1002 } }),
									   new FixedTimeProvider(DateTimeOffset.UnixEpoch));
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
		WotbAccountClanInfo? clanInfo = clanTag == null ? null : new()
		{
			Clan = new WotbClanInfo { Tag = clanTag }
		};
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
	[DataRow(false, "[NLBE] Player", "[] Player")]
	[DataRow(false, "[MASS-] Player", "[MASS-] Player")]
	[DataRow(true, "[MASS-] Player", "[NLBE2] Player")]
	[DataRow(true, "[NLBE2] Player", "[NLBE2] Player")]
	public void ApplyClanRole_UsesTheGivenNicknameInsteadOfTheDisplayName(bool hasClanRole, string nickname, string expected)
	{
		// Arrange.
		_memberMock!.DisplayName.Returns("[OTHER] Someone else");
		IDiscordRole[] roles = hasClanRole ? [CreateRole(1, "Members"), CreateRole(1002, "NLBE2")] : [CreateRole(1, "Members")];
		_memberMock.Roles.Returns(roles);

		// Act.
		string result = _userService!.ApplyClanRole(_memberMock, nickname);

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
	public async Task ShowMemberInfo_ShowsUserNicknameIdAndRoles_WhenDiscordMemberProvided()
	{
		// Arrange.
		_memberMock!.Username.Returns("user_name");
		_memberMock.Discriminator.Returns("0001");
		_memberMock.DisplayName.Returns("[NLBE] Player");
		_memberMock.Id.Returns(42UL);
		IDiscordRole nlbe = Substitute.For<IDiscordRole>();
		nlbe.Name.Returns("NLBE");
		IDiscordRole members = Substitute.For<IDiscordRole>();
		members.Name.Returns("Leden_NLBE");
		_memberMock.Roles.Returns([nlbe, members]);
		EmbedOptions? embed = null;
		await _messageServiceMock!.CreateEmbed(_channelMock!, Arg.Do<EmbedOptions>(o => embed = o));

		// Act.
		await _userService!.ShowMemberInfo(_channelMock!, _memberMock);

		// Assert.
		Assert.IsNotNull(embed);
		Dictionary<string, string> fields = embed.Fields!.ToDictionary(f => f.Name, f => f.Value);
		Assert.AreEqual(@"user\_name#0001", fields["Gebruikersnaam"]);
		Assert.AreEqual("[NLBE] Player", fields["Bijnaam"]);
		Assert.AreEqual("42", fields["GebruikersID"]);
		Assert.AreEqual("NLBE, Leden▁NLBE", fields["Rollen"]);
	}

	[TestMethod]
	public async Task ShowMemberInfo_ShowsUserInfo_WhenDiscordUserWhoIsNotAMemberIsProvided()
	{
		// Arrange.
		IDiscordUser user = Substitute.For<IDiscordUser>();
		user.Username.Returns("some_user");
		user.Discriminator.Returns("0007");
		user.Id.Returns(42UL);
		user.IsBot.Returns(false);
		user.CreationTimestamp.Returns(new DateTimeOffset(2020, 5, 17, 0, 0, 0, TimeSpan.Zero));
		user.Flags.Returns(DSharpPlus.UserFlags.HouseBravery);
		user.Presence.Returns((DSharpPlus.Entities.DiscordPresence?) null);
		EmbedOptions? embed = null;
		await _messageServiceMock!.CreateEmbed(_channelMock!, Arg.Do<EmbedOptions>(o => embed = o));

		// Act.
		await _userService!.ShowMemberInfo(_channelMock!, user);

		// Assert.
		Assert.IsNotNull(embed);
		Assert.AreEqual(@"Info over some\_user#0007", embed.Title);
		Dictionary<string, string> fields = embed.Fields!.ToDictionary(f => f.Name, f => f.Value);
		Assert.AreEqual(@"some\_user#0007", fields["Gebruikersnaam"]);
		Assert.AreEqual("42", fields["GebruikersID"]);
		Assert.AreEqual("HouseBravery", fields["Discord Medailles"]);
		Assert.AreEqual("17-05-2020 2:00:00", fields["Gecreëerd op"]); // In local time (UTC+2 in the tests).
	}

	[TestMethod]
	public async Task ShowMemberInfo_StartsBothCardsTheSame_WhenItIsTheSamePerson()
	{
		// Arrange.
		(IDiscordMember member, IDiscordUser user) = CreateSamePerson("some_user", "0");

		// Act.
		EmbedOptions memberCard = await ShowCard(member);
		EmbedOptions generalCard = await ShowCard(user);

		// Assert.
		string[] expected = [@"Gebruikersnaam: some\_user", "GebruikersID: 42", "Gecreëerd op: 17-05-2020 2:00:00"]; // In local time (UTC+2 in the tests).
		CollectionAssert.AreEqual(expected, memberCard.Fields!.Take(3).Select(field => $"{field.Name}: {field.Value}").ToArray());
		CollectionAssert.AreEqual(expected, generalCard.Fields!.Take(3).Select(field => $"{field.Name}: {field.Value}").ToArray());
		Assert.AreEqual("some_user", memberCard.Author.Name); // Discord shows no markdown here, so it is not escaped.
		Assert.AreEqual("some_user", generalCard.Author.Name);
		Assert.AreEqual("https://example.com/avatar.png", memberCard.Author.IconUrl);
		Assert.AreEqual("https://example.com/avatar.png", generalCard.Author.IconUrl);
	}

	[TestMethod]
	public async Task ShowMemberInfo_ShowsTheServerFieldsOnlyOnTheCardOfAMember()
	{
		// Arrange.
		(IDiscordMember member, IDiscordUser user) = CreateSamePerson("some_user", "0");

		// Act.
		EmbedOptions memberCard = await ShowCard(member);
		EmbedOptions generalCard = await ShowCard(user);

		// Assert.
		string[] memberFields = ["Gebruikersnaam", "GebruikersID", "Gecreëerd op", "Bijnaam", "Rol", "Gejoined op", "Niet bevestigd!"];
		string[] generalFields = ["Gebruikersnaam", "GebruikersID", "Gecreëerd op", "Discord Medailles"];
		CollectionAssert.AreEqual(memberFields, memberCard.Fields!.Select(field => field.Name).ToArray());
		CollectionAssert.AreEqual(generalFields, generalCard.Fields!.Select(field => field.Name).ToArray());
	}

	[TestMethod]
	[DataRow("0", "Some-Bot")]
	[DataRow("0000", "Some-Bot")]
	[DataRow("", "Some-Bot")]
	[DataRow("4459", "Some-Bot#4459")]
	public async Task ShowMemberInfo_ShowsOnlyARealDiscriminator(string discriminator, string expected)
	{
		// Arrange.
		(IDiscordMember member, IDiscordUser user) = CreateSamePerson("Some-Bot", discriminator);

		// Act.
		EmbedOptions memberCard = await ShowCard(member);
		EmbedOptions generalCard = await ShowCard(user);

		// Assert.
		Assert.AreEqual(expected, memberCard.Fields!.Single(field => field.Name == "Gebruikersnaam").Value);
		Assert.AreEqual(expected, generalCard.Fields!.Single(field => field.Name == "Gebruikersnaam").Value);
		Assert.AreEqual("Info over " + expected, generalCard.Title);
		Assert.AreEqual("Info over [NLBE] Player", memberCard.Title);
	}

	private static (IDiscordMember Member, IDiscordUser User) CreateSamePerson(string username, string discriminator)
	{
		DateTimeOffset created = new(2020, 5, 17, 0, 0, 0, TimeSpan.Zero);
		IDiscordMember member = Substitute.For<IDiscordMember>();
		member.Id.Returns(42UL);
		member.Username.Returns(username);
		member.Discriminator.Returns(discriminator);
		member.DisplayName.Returns("[NLBE] Player");
		member.AvatarUrl.Returns("https://example.com/avatar.png");
		member.CreationTimestamp.Returns(created);
		member.Roles.Returns([]);
		member.Presence.Returns(null as DSharpPlus.Entities.DiscordPresence);
		member.Verified.Returns(false);

		IDiscordUser user = Substitute.For<IDiscordUser>();
		user.Id.Returns(42UL);
		user.Username.Returns(username);
		user.Discriminator.Returns(discriminator);
		user.AvatarUrl.Returns("https://example.com/avatar.png");
		user.CreationTimestamp.Returns(created);
		user.Flags.Returns(DSharpPlus.UserFlags.HouseBravery);
		user.Presence.Returns(null as DSharpPlus.Entities.DiscordPresence);
		return (member, user);
	}

	private async Task<EmbedOptions> ShowCard(object person)
	{
		EmbedOptions? embed = null;
		await _messageServiceMock!.CreateEmbed(_channelMock!, Arg.Do<EmbedOptions>(options => embed = options));
		await _userService!.ShowMemberInfo(_channelMock!, person);
		Assert.IsNotNull(embed);
		return embed;
	}

	[TestMethod]
	public async Task ShowMemberInfo_MarksBotsAndLeavesOutMissingBadges()
	{
		// Arrange.
		IDiscordUser user = Substitute.For<IDiscordUser>();
		user.Username.Returns("NLBE-Bot");
		user.Discriminator.Returns("0001");
		user.IsBot.Returns(true);
		user.Flags.Returns(DSharpPlus.UserFlags.None);
		user.Presence.Returns((DSharpPlus.Entities.DiscordPresence?) null);
		EmbedOptions? embed = null;
		await _messageServiceMock!.CreateEmbed(_channelMock!, Arg.Do<EmbedOptions>(o => embed = o));

		// Act.
		await _userService!.ShowMemberInfo(_channelMock!, user);

		// Assert.
		Assert.AreEqual("Info over NLBE-Bot#0001 [BOT]", embed!.Title);
		Assert.IsFalse(embed.Fields!.Any(f => f.Name == "Discord Medailles"));
	}

	[TestMethod]
	public async Task ShowMemberInfo_LogsWarning_WhenTheTypeIsNotSupported()
	{
		// Act.
		await _userService!.ShowMemberInfo(_channelMock!, "not a user");

		// Assert.
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().CreateEmbed(default!, default!);
		_loggerMock!.Received(1).Log(LogLevel.Warning, Arg.Any<EventId>(), Arg.Is<object>(o => o.ToString() == "Cannot show info about a String."), null, Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	[DataRow(0, 0, 0, "Nog geen battles gespeeld", "0")]
	[DataRow(10, 0, 5000, "0", "500")]
	[DataRow(8, 4, 8000, "50", "1000")]
	[DataRow(3, 1, 3000, "33.33", "1000")]
	public async Task ShowMemberInfo_ShowsAccountStatistics_AlsoWithoutBattlesOrWins(int battles, int wins, int damage, string expectedWinRate, string expectedDamage)
	{
		// Arrange.
		WotbAccountInfo account = new()
		{
			AccountId = 1,
			Nickname = "Player",
			Statistics = new()
			{
				All = new()
				{
					Battles = battles,
					Wins = wins,
					DamageDealt = damage
				},
				Rating = new()
				{
					Battles = 0
				}
			}
		};
		EmbedOptions? embed = null;
		await _messageServiceMock!.CreateEmbed(_channelMock!, Arg.Do<EmbedOptions>(o => embed = o));

		// Act.
		await _userService!.ShowMemberInfo(_channelMock!, account);

		// Assert.
		Dictionary<string, string> fields = embed!.Fields!.ToDictionary(f => f.Name, f => f.Value);
		Assert.AreEqual(expectedWinRate, fields["Winrate"].Replace(',', '.'));
		Assert.AreEqual(expectedDamage, fields["Gem. damage"]);
		Assert.AreEqual(battles.ToString(), fields["Battles"]);
		Assert.AreEqual("Nog geen rating gespeeld", fields["Rating (WR)"]);
		Assert.IsTrue(embed.Fields!.All(f => f.Value.Length > 0), "Discord rejects an embed field with an empty value.");
	}

	[TestMethod]
	public async Task ShowMemberInfo_SaysMemberHadNoRole_WhenMemberHasNoRoles()
	{
		// Arrange.
		_memberMock!.Username.Returns("user");
		_memberMock.Discriminator.Returns("0001");
		_memberMock.DisplayName.Returns("user");
		_memberMock.Roles.Returns([]);
		EmbedOptions? embed = null;
		await _messageServiceMock!.CreateEmbed(_channelMock!, Arg.Do<EmbedOptions>(o => embed = o));

		// Act.
		await _userService!.ShowMemberInfo(_channelMock!, _memberMock);

		// Assert.
		Assert.AreEqual("`Had geen rol`", embed!.Fields!.Single(f => f.Name == "Rol").Value);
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
	public async Task ShowMemberInfo_ShowsTheDatesOfThePlayerInLocalTime()
	{
		// Arrange. The Wargaming API returns UTC; the local time zone of the tests is UTC+2, whatever the time zone of this computer is.
		WotbAccountInfo accountInfo = new()
		{
			AccountId = 12345,
			Nickname = "TestPlayer",
			CreatedAt = new DateTime(2015, 12, 31, 22, 30, 0, DateTimeKind.Utc),
			LastBattleTime = new DateTime(2026, 7, 8, 9, 40, 45, DateTimeKind.Utc)
		};
		_clansRepositoryMock!.GetAccountClanInfoAsync(12345).Returns(new WotbAccountClanInfo
		{
			Clan = new WotbClanInfo { Tag = "NLBE" },
			Role = "private",
			JoinedAt = new DateTime(2024, 6, 7, 8, 9, 10, DateTimeKind.Utc)
		});
		EmbedOptions? embed = null;
		await _messageServiceMock!.CreateEmbed(_channelMock!, Arg.Do<EmbedOptions>(o => embed = o));

		// Act.
		await _userService!.ShowMemberInfo(_channelMock!, accountInfo);

		// Assert.
		Assert.IsNotNull(embed);
		Dictionary<string, string> fields = embed.Fields!.ToDictionary(f => f.Name, f => f.Value);
		Assert.AreEqual("1-01-2016 0:30:00", fields["Gestart op"]);
		Assert.AreEqual("8-07-2026 11:40:45", fields["Laatst actief"]);
		Assert.AreEqual("7-06-2024 10:09:10", fields["Clan gejoined op"]);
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
			options.Fields.Any(field => field.Name == "Gejoined op" && field.Value == "2-01-2025 5:04:05") &&
			options.Fields.Any(field => field.Name == "Niet bevestigd!")));
	}

	[TestMethod]
	public async Task ShowMemberInfo_ShowsWhenTheAccountWasCreated_WhenMemberIsProvided()
	{
		// Arrange.
		_memberMock!.Roles.Returns([]);
		_memberMock.Presence.Returns(null as DSharpPlus.Entities.DiscordPresence);
		_memberMock.JoinedAt.Returns(new DateTimeOffset(2025, 1, 2, 3, 4, 5, TimeSpan.Zero));
		_memberMock.CreationTimestamp.Returns(new DateTimeOffset(2020, 5, 17, 0, 0, 0, TimeSpan.Zero));
		EmbedOptions? embed = null;
		await _messageServiceMock!.CreateEmbed(_channelMock!, Arg.Do<EmbedOptions>(o => embed = o));

		// Act.
		await _userService!.ShowMemberInfo(_channelMock!, _memberMock);

		// Assert.
		Assert.IsNotNull(embed);
		Assert.AreEqual("17-05-2020 2:00:00", embed.Fields!.SingleOrDefault(field => field.Name == "Gecreëerd op")?.Value); // In local time (UTC+2 in the tests).
		Assert.AreEqual("2-01-2025 5:04:05", embed.Fields!.Single(field => field.Name == "Gejoined op").Value);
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
			options.Fields.Any(field => field.Name == "Battles" && field.Value == "100") &&
			options.Fields.Any(field => field.Name == "BlitzStars" && field.Value == "https://www.blitzstars.com/player/eu/Test_Player") &&
			options.ImageUrl == "https://www.blitzstars.com/sigs/12345"));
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
	public async Task ListInPlayerEmbed_ReturnsEmptyList_WhenNoMembersProvided()
	{
		// Act.
		List<EmbedField> result = await _userService!.ListInPlayerEmbed(2, [], "search", _guildMock!);

		// Assert.
		Assert.IsEmpty(result);
	}

	[TestMethod]
	public async Task ListInPlayerEmbed_ListsEveryClanMemberOnce_SpreadOverColumns()
	{
		// Arrange.
		List<WotbClanMember> clanMembers = ClanMembers("Anna", "Bob", "Carl", "Dirk", "Eva", "Fred");

		// Act.
		List<EmbedField> result = await _userService!.ListInPlayerEmbed(3, clanMembers, string.Empty, _guildMock!);

		// Assert.
		CollectionAssert.AreEqual(SixPlayerNames, ListedNames(result));
		CollectionAssert.AreEqual(LetterRangeLabels, result.Select(def => def.Name).ToArray());
		Assert.IsTrue(result.All(def => def.Inline));
	}

	[TestMethod]
	public async Task ListInPlayerEmbed_MarksMembersNotOnTheServerInBold_WhenOptionSIsGiven()
	{
		// Arrange.
		IDiscordMember onServer = Substitute.For<IDiscordMember>();
		onServer.DisplayName.Returns("[NLBE] Anna");
		_guildMock!.GetAllMembersAsync().Returns([onServer]);

		// Act.
		List<EmbedField> result = await _userService!.ListInPlayerEmbed(1, ClanMembers("Anna", "Bob"), "s", _guildMock);

		// Assert.
		Assert.AreEqual("`Anna`" + Environment.NewLine + "**Bob**" + Environment.NewLine, result[0].Value);
	}

	[TestMethod]
	public async Task ListInPlayerEmbed_SortsByLastBattle_MostRecentFirst_WhenOptionDIsGiven()
	{
		// Arrange.
		List<WotbClanMember> clanMembers = ClanMembers("Anna", "Bob", "Carl");
		long[] accountIds = [1, 2, 3];
		_accountsRepositoryMock!.GetByIdsAsync(Arg.Is<IEnumerable<long>>(ids => ids.SequenceEqual(accountIds))).Returns(
		[
			new WotbAccountInfo { AccountId = 1, Nickname = "Anna", LastBattleTime = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc) },
			new WotbAccountInfo { AccountId = 2, Nickname = "Bob", LastBattleTime = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc) },
			new WotbAccountInfo { AccountId = 3, Nickname = "Carl", LastBattleTime = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc) }
		]);

		// Act.
		List<EmbedField> result = await _userService!.ListInPlayerEmbed(3, clanMembers, "d", _guildMock!);

		// Assert.
		CollectionAssert.AreEqual(PlayersByLastBattle, ListedNames(result));
		CollectionAssert.AreEqual(RecencyLabels, result.Select(def => def.Name).ToArray());
	}

	#endregion

	#region ListInMemberEmbed Tests

	[TestMethod]
	public void ListInMemberEmbed_ReturnsEmptyList_WhenNoMembersProvided()
	{
		// Act.
		List<EmbedField> result = _userService!.ListInMemberEmbed(2, [], "search");

		// Assert.
		Assert.IsEmpty(result);
	}

	[TestMethod]
	public void ListInMemberEmbed_ListsEveryMemberOnceAsUsernameAndDiscriminator_SpreadOverColumns()
	{
		// Arrange.
		List<IDiscordMember> members = ServerMembers("Anna", "Bob", "Carl", "Dirk", "Eva", "Fred");

		// Act.
		List<EmbedField> result = _userService!.ListInMemberEmbed(3, members, "ud");

		// Assert.
		CollectionAssert.AreEqual(SixMemberNames, ListedNames(result));
		CollectionAssert.AreEqual(LetterRangeLabels, result.Select(def => def.Name).ToArray());
		CollectionAssert.AreEqual(FirstColumnMemberNames, ListedNames([result[0]]));
		Assert.IsTrue(result.All(def => def.Inline));
	}

	[TestMethod]
	public void ListInMemberEmbed_ListsNicknames_WhenOptionBIsGiven()
	{
		// Arrange.
		List<IDiscordMember> members = ServerMembers("Anna");
		members[0].DisplayName.Returns("[NLBE] anna_the_great");

		// Act.
		List<EmbedField> result = _userService!.ListInMemberEmbed(1, members, "b");

		// Assert.
		Assert.AreEqual(@"[NLBE] anna\_the\_great" + Environment.NewLine, result.Single().Value);
	}

	[TestMethod]
	public void ListInMemberEmbed_LabelsColumnsByRecency_WhenSortedByDate()
	{
		// Arrange.
		List<IDiscordMember> members = ServerMembers("Anna", "Bob", "Carl", "Dirk", "Eva", "Fred");

		// Act.
		List<EmbedField> result = _userService!.ListInMemberEmbed(3, members, "o");

		// Assert.
		CollectionAssert.AreEqual(RecencyLabels, result.Select(def => def.Name).ToArray());
	}

	[TestMethod]
	public void ListInMemberEmbed_UsesMoreColumns_WhenAColumnWouldExceedTheEmbedFieldLimit()
	{
		// Arrange.
		string[] names = [.. Enumerable.Range(1, 150).Select(i => $"Player_with_a_long_name_{i:000}")];
		List<IDiscordMember> members = ServerMembers(names);

		// Act.
		List<EmbedField> result = _userService!.ListInMemberEmbed(3, members, "ud");

		// Assert.
		Assert.IsGreaterThan(3, result.Count);
		Assert.IsTrue(result.All(def => def.Value.Length <= 1024), "Discord rejects embed fields over 1024 characters.");
		Assert.HasCount(150, ListedNames(result));
	}

	[TestMethod]
	[DataRow(6, 3, new[] { 2, 2, 2 })]
	[DataRow(7, 3, new[] { 3, 2, 2 })]
	[DataRow(8, 3, new[] { 3, 3, 2 })]
	[DataRow(2, 3, new[] { 1, 1 })]
	[DataRow(0, 3, new int[0])]
	public void SplitIntoColumns_SpreadsLinesEvenly_KeepingTheirOrder(int lineCount, int columns, int[] expectedSizes)
	{
		// Arrange.
		string[] lines = [.. Enumerable.Range(1, lineCount).Select(i => i.ToString())];

		// Act.
		List<List<string>> result = UserService.SplitIntoColumns(lines, columns);

		// Assert.
		CollectionAssert.AreEqual(expectedSizes, result.Select(column => column.Count).ToArray());
		CollectionAssert.AreEqual(lines, result.SelectMany(column => column).ToArray());
	}

	[TestMethod]
	public void ListInMemberEmbed_DoesNotChangeTheGivenList()
	{
		// Arrange.
		List<IDiscordMember> members = ServerMembers("Anna", "Bob");

		// Act.
		_userService!.ListInMemberEmbed(3, members, "ud");

		// Assert.
		Assert.HasCount(2, members);
	}

	[TestMethod]
	public void ListInMemberEmbed_NamesSingleEntryColumnByItsFirstLetter()
	{
		// Act.
		List<EmbedField> result = _userService!.ListInMemberEmbed(3, ServerMembers("anna", "Bob"), "ud");

		// Assert.
		CollectionAssert.AreEqual(SingleLetterLabels, result.Select(def => def.Name).ToArray());
	}

	private static List<WotbClanMember> ClanMembers(params string[] names)
	{
		return [.. names.Select((name, i) => new WotbClanMember { AccountId = i + 1, AccountName = name })];
	}

	private static List<IDiscordMember> ServerMembers(params string[] usernames)
	{
		return [.. usernames.Select((name, i) =>
		{
			IDiscordMember member = Substitute.For<IDiscordMember>();
			member.Username.Returns(name);
			member.Discriminator.Returns($"{i + 1:0000}");
			member.DisplayName.Returns(name);
			return member;
		})];
	}

	/// <summary>
	/// The names in the embed fields, column by column, with chat escaping and markup removed.
	/// </summary>
	private static string[] ListedNames(List<EmbedField> fields)
	{
		return [.. fields.SelectMany(def => def.Value.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries))
			.Select(line => line.Trim('`', '*').Replace(@"\_", "_", StringComparison.Ordinal))];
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
		_loggerMock!.Received(1).Log(LogLevel.Information, Arg.Any<EventId>(), Arg.Is<object>(o => o.ToString() == "Player search for NonExistentPlayer ended without a player: 0 result(s), chosen index 0."), null, Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task SearchPlayer_SaysNotFoundAndLogs_WhenTheSearchReturnsNothing()
	{
		// Arrange.
		IDiscordUser user = Substitute.For<IDiscordUser>();
		_accountsRepositoryMock!.SearchByNameAsync(SearchType.StartsWith, "Test", 20)
			.Returns(Task.FromResult<IReadOnlyList<WotbAccountListItem>>(null!));

		// Act.
		WotbAccountInfo? result = await _userService!.SearchPlayer(_channelMock!, _memberMock!, user, "Guild", "Test");

		// Assert.
		Assert.IsNull(result);
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock, "Guild", "**Gebruiker (**`Test`**) kon niet gevonden worden!**", MessageSeverity.Warning);
		_loggerMock!.Received(1).Log(LogLevel.Information, Arg.Any<EventId>(), Arg.Is<object>(o => o.ToString() == "Player search for Test ended without a player: the search returned nothing."), null, Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task SearchPlayer_LogsWarning_WhenTheAccountOfTheFoundPlayerCannotBeLoaded()
	{
		// Arrange.
		IDiscordUser user = Substitute.For<IDiscordUser>();
		_accountsRepositoryMock!.SearchByNameAsync(SearchType.StartsWith, "Test", 20).Returns(
		[
			new WotbAccountListItem { AccountId = 1, Nickname = "TestOne" }
		]);
		_accountsRepositoryMock.GetByIdAsync(1).Returns((WotbAccountInfo?) null);

		// Act.
		WotbAccountInfo? result = await _userService!.SearchPlayer(_channelMock!, _memberMock!, user, "Guild", "Test");

		// Assert.
		Assert.IsNull(result);
		_loggerMock!.Received(1).Log(LogLevel.Warning, Arg.Any<EventId>(), Arg.Is<object>(o => o.ToString() == "Player TestOne (1) was found by name, but their account details could not be loaded."), null, Arg.Any<Func<object, Exception?, string>>());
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

	[TestMethod]
	public async Task SearchPlayer_ShowsChosenAccount_WhenSeveralPlayersMatch()
	{
		// Arrange.
		IDiscordUser user = Substitute.For<IDiscordUser>();
		_accountsRepositoryMock!.SearchByNameAsync(SearchType.StartsWith, "Test", 20).Returns(
		[
			new WotbAccountListItem { AccountId = 1, Nickname = "Test_one" },
			new WotbAccountListItem { AccountId = 2, Nickname = "TestTwo" }
		]);
		_messageServiceMock!.WaitForReply(_channelMock!, user, Arg.Any<string>(), Arg.Is<IReadOnlyList<string>>(names => names.Count == 2)).Returns(1);
		WotbAccountInfo chosen = new()
		{
			AccountId = 2,
			Nickname = "TestTwo",
			Statistics = new()
			{
				All = new()
				{
					Battles = 10,
					Wins = 6,
					DamageDealt = 12000
				}
			}
		};
		_accountsRepositoryMock.GetByIdAsync(2).Returns(chosen);

		// Act.
		WotbAccountInfo? result = await _userService!.SearchPlayer(_channelMock!, _memberMock!, user, "Guild", "Test");

		// Assert.
		Assert.AreSame(chosen, result);
		await _messageServiceMock.Received(1).WaitForReply(_channelMock!, user, "1. Test\\_one" + Environment.NewLine + "2. TestTwo" + Environment.NewLine, Arg.Is<IReadOnlyList<string>>(names => names.SequenceEqual(EscapedChoiceNames)));
		await _messageServiceMock.Received(1).CreateEmbed(_channelMock!, Arg.Any<EmbedOptions>());
	}

	[TestMethod]
	public async Task SearchPlayer_SaysNotFound_WhenNoChoiceIsMade()
	{
		// Arrange.
		IDiscordUser user = Substitute.For<IDiscordUser>();
		_accountsRepositoryMock!.SearchByNameAsync(SearchType.StartsWith, "Test", 20).Returns(
		[
			new WotbAccountListItem { AccountId = 1, Nickname = "TestOne" },
			new WotbAccountListItem { AccountId = 2, Nickname = "TestTwo" }
		]);
		_messageServiceMock!.WaitForReply(_channelMock!, user, Arg.Any<string>(), Arg.Is<IReadOnlyList<string>>(names => names.Count == 2)).Returns(-1);

		// Act.
		WotbAccountInfo? result = await _userService!.SearchPlayer(_channelMock!, _memberMock!, user, "Guild", "Test");

		// Assert.
		Assert.IsNull(result);
		await _messageServiceMock.Received(1).SendMessage(_channelMock!, _memberMock, "Guild", "**Gebruiker (**`Test`**) kon niet gevonden worden!**", MessageSeverity.Warning);
		await _accountsRepositoryMock.DidNotReceiveWithAnyArgs().GetByIdAsync(default);
		_loggerMock!.Received(1).Log(LogLevel.Information, Arg.Any<EventId>(), Arg.Is<object>(o => o.ToString() == "Player search for Test ended without a player: 2 result(s), chosen index -1."), null, Arg.Any<Func<object, Exception?, string>>());
	}

	#endregion
}
