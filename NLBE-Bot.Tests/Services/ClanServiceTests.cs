namespace NLBE_Bot.Tests.Services;

using Microsoft.Extensions.Logging;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Models;
using NLBE_Bot.Services;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using WorldOfTanksBlitzApi;
using WorldOfTanksBlitzApi.Interfaces;
using WorldOfTanksBlitzApi.Models;

[TestClass]
public class ClanServiceTests
{
	private const string GuildName = "NLBE";

	private IMessageService? _messageServiceMock;
	private IClansRepository? _clansRepositoryMock;
	private ILogger<ClanService>? _loggerMock;
	private IDiscordChannel? _channelMock;
	private IDiscordMember? _memberMock;
	private IDiscordUser? _userMock;
	private ClanService? _clanService;

	[TestInitialize]
	public void Setup()
	{
		_messageServiceMock = Substitute.For<IMessageService>();
		_clansRepositoryMock = Substitute.For<IClansRepository>();
		_loggerMock = Substitute.For<ILogger<ClanService>>();
		_channelMock = Substitute.For<IDiscordChannel>();
		_memberMock = Substitute.For<IDiscordMember>();
		_userMock = Substitute.For<IDiscordUser>();
		_clanService = new ClanService(_messageServiceMock, _clansRepositoryMock, new FixedTimeProvider(DateTimeOffset.UnixEpoch), _loggerMock);
	}

	[TestMethod]
	public void Constructor_ThrowsArgumentNullException_WhenAnyDependencyIsNull()
	{
		// Act & Assert.
		Assert.ThrowsExactly<ArgumentNullException>(() => new ClanService(null!, _clansRepositoryMock!, TimeProvider.System, _loggerMock!));
		Assert.ThrowsExactly<ArgumentNullException>(() => new ClanService(_messageServiceMock!, null!, TimeProvider.System, _loggerMock!));
		Assert.ThrowsExactly<ArgumentNullException>(() => new ClanService(_messageServiceMock!, _clansRepositoryMock!, null!, _loggerMock!));
		Assert.ThrowsExactly<ArgumentNullException>(() => new ClanService(_messageServiceMock!, _clansRepositoryMock!, TimeProvider.System, null!));
	}

	#region ShowClanInfo

	[TestMethod]
	public async Task ShowClanInfo_CreatesEmbedWithAllFields_WhenCreatedAtIsSet()
	{
		// Arrange.
		WotbClanInfo clan = new()
		{
			Name = "Nederland_Belgie",
			MembersCount = 42,
			ClanId = 12345,
			Tag = "NL_BE",
			CreatedAt = new DateTime(2020, 3, 5, 22, 7, 9, DateTimeKind.Utc),
			Motto = "Visit https://nlbe.eu now",
			Description = "Line_one\nLine two"
		};
		EmbedOptions? captured = null;
		_ = _messageServiceMock!.CreateEmbed(_channelMock!, Arg.Do<EmbedOptions>(o => captured = o));

		// Act.
		await _clanService!.ShowClanInfo(_channelMock!, clan);

		// Assert.
		await _messageServiceMock.Received(1).CreateEmbed(_channelMock!, Arg.Any<EmbedOptions>());
		Assert.IsNotNull(captured);
		Assert.AreEqual("Info over Nederland\\_Belgie", captured.Title);
		Assert.HasCount(7, captured.Fields);
		AssertField(captured.Fields[0], "Clannaam", "Nederland\\_Belgie", true);
		AssertField(captured.Fields[1], "Aantal leden", "42", true);
		AssertField(captured.Fields[2], "ClanID", "12345", true);
		AssertField(captured.Fields[3], "ClanTag", "NL\\_BE", true);
		// In local time (UTC+2 in the tests). Day is not zero-padded, month is.
		AssertField(captured.Fields[4], "Gemaakt op", "6-03-2020 0:07:09", true);
		// AdaptLink turns URLs into markdown links and always appends a trailing new line.
		AssertField(captured.Fields[5], "Clan motto", "Visit [https://nlbe.eu](https://nlbe.eu) now" + Environment.NewLine, false);
		AssertField(captured.Fields[6], "Clan beschrijving", "Line\\_one" + Environment.NewLine + "Line two" + Environment.NewLine, false);
		Assert.AreEqual(string.Empty, captured.Description);
		Assert.AreEqual(string.Empty, captured.Thumbnail);
		Assert.AreEqual(string.Empty, captured.Footer);
	}

	[TestMethod]
	public async Task ShowClanInfo_OmitsCreatedAtField_WhenCreatedAtIsNull()
	{
		// Arrange.
		WotbClanInfo clan = new()
		{
			Name = "NLBE",
			MembersCount = 1,
			ClanId = 1,
			Tag = "NLBE",
			CreatedAt = null,
			Motto = string.Empty,
			Description = string.Empty
		};
		EmbedOptions? captured = null;
		_ = _messageServiceMock!.CreateEmbed(_channelMock!, Arg.Do<EmbedOptions>(o => captured = o));

		// Act.
		await _clanService!.ShowClanInfo(_channelMock!, clan);

		// Assert.
		Assert.IsNotNull(captured);
		string[] expectedFieldNames = ["Clannaam", "Aantal leden", "ClanID", "ClanTag", "Clan motto", "Clan beschrijving"];
		CollectionAssert.AreEqual(
			expectedFieldNames,
			captured.Fields.Select(f => f.Name).ToArray());
		Assert.AreEqual(string.Empty, captured.Fields[4].Value);
		Assert.AreEqual(string.Empty, captured.Fields[5].Value);
	}

	[TestMethod]
	public async Task ShowClanInfo_ShowsEmptyFields_WhenMottoAndDescriptionAreNull()
	{
		// Arrange.
		WotbClanInfo clan = new()
		{
			Name = "NLBE",
			Tag = "NLBE",
			Motto = null!,
			Description = null!
		};
		EmbedOptions? captured = null;
		_ = _messageServiceMock!.CreateEmbed(_channelMock!, Arg.Do<EmbedOptions>(o => captured = o));

		// Act.
		await _clanService!.ShowClanInfo(_channelMock!, clan);

		// Assert.
		Assert.IsNotNull(captured);
		Assert.AreEqual(string.Empty, captured.Fields.Single(f => f.Name == "Clan motto").Value);
		Assert.AreEqual(string.Empty, captured.Fields.Single(f => f.Name == "Clan beschrijving").Value);
	}

	#endregion

	#region SearchForClan

	[TestMethod]
	[DataRow(true)]
	[DataRow(false)]
	public async Task SearchForClan_SearchesRepositoryWithStartsWith_WhenCalled(bool loadMembers)
	{
		// Arrange.
		SetupSearchResult("NLBE", loadMembers, Clan("NLBE", 1));

		// Act.
		await _clanService!.SearchForClan(_channelMock!, _memberMock!, GuildName, "NLBE", loadMembers, _userMock!);

		// Assert.
		await _clansRepositoryMock!.Received(1).SearchByNameAsync(SearchType.StartsWith, "NLBE", loadMembers, 20);
	}

	[TestMethod]
	public async Task SearchForClan_ReturnsClan_WhenExactlyOneTagMatchesCaseInsensitive()
	{
		// Arrange.
		WotbClanListItem expected = Clan("NLBE", 2);
		SetupSearchResult("nlbe", false, Clan("NLBE2", 1), expected, Clan("NLBEX", 3));

		// Act.
		WotbClanListItem? result = await _clanService!.SearchForClan(_channelMock!, _memberMock!, GuildName, "nlbe", false, _userMock!);

		// Assert.
		Assert.AreSame(expected, result);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().SendMessage(default!, default!, default!, default!, default);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().WaitForReply(default!, default!, default!, default!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().SayBeMoreSpecific(default!);
	}

	[TestMethod]
	public async Task SearchForClan_SendsNotFoundMessageAndReturnsNull_WhenNoTagMatches()
	{
		// Arrange.
		SetupSearchResult("NLB", false, Clan("NLBE", 1), Clan("NLBE2", 2));

		// Act.
		WotbClanListItem? result = await _clanService!.SearchForClan(_channelMock!, _memberMock!, GuildName, "NLB", false, _userMock!);

		// Assert.
		Assert.IsNull(result);
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, GuildName, "**Clan(NLB) is niet gevonden! (In een lijst van 2 clans)**", MessageSeverity.Warning);
		VerifyLogged("Clan search for NLB found no clan with that tag among 2 result(s).");
	}

	[TestMethod]
	public async Task SearchForClan_SendsNotFoundMessageAndReturnsNull_WhenRepositoryReturnsNoClans()
	{
		// Arrange.
		SetupSearchResult("XYZ", false);

		// Act.
		WotbClanListItem? result = await _clanService!.SearchForClan(_channelMock!, _memberMock!, GuildName, "XYZ", false, _userMock!);

		// Assert.
		Assert.IsNull(result);
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, GuildName, "**Clan(XYZ) is niet gevonden! (In een lijst van 0 clans)**", MessageSeverity.Warning);
	}

	[TestMethod]
	public async Task SearchForClan_AsksUserToChooseFromNumberedListWithNamesAndMemberCounts_WhenMultipleTagsMatch()
	{
		// Arrange.
		WotbClanListItem first = Clan("NLBE", 1);
		first.MembersCount = 42;
		WotbClanListItem second = Clan("nlbe", 2, "Other clan");
		second.MembersCount = 7;
		SetupSearchResult("NLBE", false, first, Clan("NLBE2", 3), second);
		_messageServiceMock!.WaitForReply(_channelMock!, _userMock!, Arg.Any<string>(), Arg.Any<IReadOnlyList<string>>()).Returns(0);
		string expected = "1. **NLBE** - Clan 1 (42 leden)" + Environment.NewLine
						+ "2. **nlbe** - Other clan (7 leden)" + Environment.NewLine;

		// Act.
		await _clanService!.SearchForClan(_channelMock!, _memberMock!, GuildName, "NLBE", false, _userMock!);

		// Assert.
		await _messageServiceMock.Received(1).WaitForReply(_channelMock!, _userMock!, expected, Arg.Is<IReadOnlyList<string>>(names => names.Count == 2));
	}

	[TestMethod]
	[DataRow(0)]
	[DataRow(1)]
	public async Task SearchForClan_ReturnsChosenClan_WhenMultipleTagsMatchAndUserChoosesValidIndex(int index)
	{
		// Arrange.
		WotbClanListItem[] clans = [Clan("NLBE", 1), Clan("NLBE", 2)];
		SetupSearchResult("NLBE", false, clans);
		_messageServiceMock!.WaitForReply(_channelMock!, _userMock!, Arg.Any<string>(), Arg.Any<IReadOnlyList<string>>()).Returns(index);

		// Act.
		WotbClanListItem? result = await _clanService!.SearchForClan(_channelMock!, _memberMock!, GuildName, "NLBE", false, _userMock!);

		// Assert.
		Assert.AreSame(clans[index], result);
		await _messageServiceMock.DidNotReceiveWithAnyArgs().SendMessage(default!, default!, default!, default!, default);
	}

	[TestMethod]
	public async Task SearchForClan_ReturnsNull_WhenMultipleTagsMatchAndUserGivesNoValidChoice()
	{
		// Arrange.
		SetupSearchResult("NLBE", false, Clan("NLBE", 1), Clan("NLBE", 2));
		_messageServiceMock!.WaitForReply(_channelMock!, _userMock!, Arg.Any<string>(), Arg.Any<IReadOnlyList<string>>()).Returns(-1);

		// Act.
		WotbClanListItem? result = await _clanService!.SearchForClan(_channelMock!, _memberMock!, GuildName, "NLBE", false, _userMock!);

		// Assert.
		Assert.IsNull(result);
		await _messageServiceMock.DidNotReceiveWithAnyArgs().SendMessage(default!, default!, default!, default!, default);
		await _messageServiceMock.DidNotReceiveWithAnyArgs().SayBeMoreSpecific(default!);
		VerifyLogged("Clan search for NLBE ended without a clan: no clan was chosen from 2 matching tags.");
	}

	[TestMethod]
	public async Task SearchForClan_ThrowsArgumentOutOfRangeException_WhenReplyIndexIsTooHigh()
	{
		// Arrange.
		SetupSearchResult("NLBE", false, Clan("NLBE", 1), Clan("NLBE", 2));
		_messageServiceMock!.WaitForReply(_channelMock!, _userMock!, Arg.Any<string>(), Arg.Any<IReadOnlyList<string>>()).Returns(2);

		// Act & Assert.
		// The index is not range-checked; MessageService.WaitForReply guarantees -1 or 0..count-1.
		await Assert.ThrowsExactlyAsync<ArgumentOutOfRangeException>(() =>
			_clanService!.SearchForClan(_channelMock!, _memberMock!, GuildName, "NLBE", false, _userMock!));
	}

	[TestMethod]
	public async Task SearchForClan_SaysBeMoreSpecificAndReturnsNull_WhenChoiceListIsTooLong()
	{
		// Arrange.
		// Each list line is "n. **NLBE** - " (14) + name + " (0 leden)" (10) + new line; with a 90 character name,
		// 9 matches exceed 1024 characters.
		string longName = new('A', 90);
		WotbClanListItem[] clans = [.. Enumerable.Range(1, 9).Select(i => Clan("NLBE", i, longName))];
		SetupSearchResult("NLBE", false, clans);

		// Act.
		WotbClanListItem? result = await _clanService!.SearchForClan(_channelMock!, _memberMock!, GuildName, "NLBE", false, _userMock!);

		// Assert.
		Assert.IsNull(result);
		await _messageServiceMock!.Received(1).SayBeMoreSpecific(_channelMock!);
		VerifyLogged("Clan search for NLBE ended without a clan: 9 matching tags are too many to choose from.");
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().WaitForReply(default!, default!, default!, default!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().SendMessage(default!, default!, default!, default!, default);
	}

	[TestMethod]
	public async Task SearchForClan_AsksUserToChoose_WhenChoiceListIsJustBelowLimit()
	{
		// Arrange.
		// 8 lines of 14 + 90 + 10 characters + new line => below 1024 characters on any platform.
		string longName = new('A', 90);
		WotbClanListItem[] clans = [.. Enumerable.Range(1, 8).Select(i => Clan("NLBE", i, longName))];
		SetupSearchResult("NLBE", false, clans);
		_messageServiceMock!.WaitForReply(_channelMock!, _userMock!, Arg.Any<string>(), Arg.Any<IReadOnlyList<string>>()).Returns(-1);

		// Act.
		await _clanService!.SearchForClan(_channelMock!, _memberMock!, GuildName, "NLBE", false, _userMock!);

		// Assert.
		await _messageServiceMock.Received(1).WaitForReply(_channelMock!, _userMock!, Arg.Any<string>(), Arg.Is<IReadOnlyList<string>>(names => names.Count == 8));
		await _messageServiceMock.DidNotReceiveWithAnyArgs().SayBeMoreSpecific(default!);
	}

	[TestMethod]
	public async Task SearchForClan_PropagatesException_WhenRepositoryThrows()
	{
		// Arrange.
		_clansRepositoryMock!.SearchByNameAsync(Arg.Any<SearchType>(), Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<int>())
			.ThrowsAsync(new InvalidOperationException("API down"));

		// Act & Assert.
		await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
			_clanService!.SearchForClan(_channelMock!, _memberMock!, GuildName, "NLBE", false, _userMock!));
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().SendMessage(default!, default!, default!, default!, default);
	}

	#endregion

	private void VerifyLogged(string message)
	{
		_loggerMock!.Received(1).Log(LogLevel.Information, Arg.Any<EventId>(), Arg.Is<object>(o => o.ToString() == message), null, Arg.Any<Func<object, Exception?, string>>());
	}

	private void SetupSearchResult(string name, bool loadMembers, params WotbClanListItem[] clans)
	{
		_clansRepositoryMock!.SearchByNameAsync(SearchType.StartsWith, name, loadMembers, Arg.Any<int>())
			.Returns(Task.FromResult<IReadOnlyList<WotbClanListItem>>(clans));
	}

	private static WotbClanListItem Clan(string tag, long clanId, string? name = null)
	{
		return new WotbClanListItem()
		{
			Tag = tag,
			ClanId = clanId,
			Name = name ?? ("Clan " + clanId)
		};
	}

	private static void AssertField(EmbedField field, string expectedName, string expectedValue, bool expectedInline)
	{
		Assert.AreEqual(expectedName, field.Name);
		Assert.AreEqual(expectedValue, field.Value);
		Assert.AreEqual(expectedInline, field.Inline, $"Inline mismatch for field '{expectedName}'.");
	}
}
