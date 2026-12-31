namespace NLBE_Bot.Tests.Services;

using DSharpPlus;
using DSharpPlus.Entities;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NLBE_Bot.Configuration;
using NLBE_Bot.Helpers;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Models;
using NLBE_Bot.Services;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using WorldOfTanksBlitzApi.Interfaces;
using WorldOfTanksBlitzApi.Models;

/// <summary>
/// Tests for the Hall of Fame (HOF). The HOF lives in a Discord channel as one embed message per tier. Every embed field
/// is a tank, and every line in a field is an entry: <c>1. [player](replay link) `damage dmg`</c>.
/// </summary>
[TestClass]
public class HallOfFameServiceTests
{
	private static readonly string[] CarolAlice = ["Carol", "Alice"];
	private static readonly string[] AliceCarolBob = ["Alice", "Carol", "Bob"];
	private static readonly int[] DamageDescending = [5000, 4500, 4000];
	private const ulong HallOfFameChannelId = 100;
	private const ulong OtherBotUserId = 999;
	private const ulong MasteryReplaysChannelId = 200;
	private const ulong BotNotificationsChannelId = 300;
	private const ulong NlbeRoleId = 401;
	private const ulong Nlbe2RoleId = 402;
	private const ulong UploaderId = 555;
	private static readonly DateTimeOffset BotJoinedAt = new(2026, 8, 1, 0, 0, 0, TimeSpan.Zero);
	private const int VehicleId = 4242;
	private const long NlbeClanId = 865;
	private const long ProtagonistAccountId = 581820416;
	private const long Nlbe2ClanId = 48814;
	private const string ReplayBaseUrl = "https://replays.wotinspector.com/en/view/";
	private const string LionReplayId = "8805d257c4ffd620ce789068752ddb8c";
	private const string LinkWithoutQuery = "https://replays.wotinspector.com/en/blitz/view/" + LionReplayId + "/";
	private const string LinkWithQuery = "https://replays.wotinspector.com/en/blitz/view/" + LionReplayId + "/?battle_type=0&game_mode=1&map_id=2";
	private const string EscapedLinkWithQuery = "https://replays.wotinspector.com/en/blitz/view/" + LionReplayId + "/?battle\\_type=0&game\\_mode=1&map\\_id=2";

	private DiscordClient _realDiscordClient = null!;
	private DiscordMessageUtils _discordMessageUtils = null!;
	private ILogger<HallOfFameService> _loggerMock = null!;
	private IOptions<BotOptions> _options = null!;
	private IMessageService _messageServiceMock = null!;
	private IReplayService _replayServiceMock = null!;
	private IVehiclesRepository _vehiclesRepositoryMock = null!;
	private IHofBackupStore _backupStoreMock = null!;
	private IDiscordGuild _guildMock = null!;
	private IDiscordChannel _hallOfFameChannelMock = null!;
	private IDiscordChannel _masteryReplaysChannelMock = null!;
	private IDiscordChannel _botNotificationsChannelMock = null!;
	private IDiscordMember _memberMock = null!;
	private IDiscordMessage _uploadMessageMock = null!;
	private IDiscordAttachment _attachmentMock = null!;
	private IDiscordMessage _replyMessageMock = null!;
	private HallOfFameService _service = null!;

	[TestInitialize]
	public void Setup()
	{
		// A real (never connected) client is used so emoji names such as ":one:" resolve exactly as in production.
		_realDiscordClient = new(new DiscordConfiguration { Token = "dummy", TokenType = TokenType.Bot });
		IDiscordClient discordClientMock = Substitute.For<IDiscordClient>();
		discordClientMock.Inner.Returns(_realDiscordClient);
		_discordMessageUtils = new DiscordMessageUtils(discordClientMock);

		_options = Options.Create(new BotOptions
		{
			ClanIds = [NlbeClanId, Nlbe2ClanId],
			ChannelIds = new()
			{
				HallOfFame = HallOfFameChannelId,
				MasteryReplays = MasteryReplaysChannelId,
				BotNotifications = BotNotificationsChannelId
			},
			RoleIds = new()
			{
				Nlbe = NlbeRoleId,
				Nlbe2 = Nlbe2RoleId
			}
		});

		_loggerMock = Substitute.For<ILogger<HallOfFameService>>();
		_messageServiceMock = Substitute.For<IMessageService>();
		_replayServiceMock = Substitute.For<IReplayService>();
		_vehiclesRepositoryMock = Substitute.For<IVehiclesRepository>();

		_backupStoreMock = Substitute.For<IHofBackupStore>();
		_backupStoreMock.SaveAsync(Arg.Any<HofBackup>()).Returns(true);

		_hallOfFameChannelMock = CreateChannel(HallOfFameChannelId);
		_masteryReplaysChannelMock = CreateChannel(MasteryReplaysChannelId);
		_botNotificationsChannelMock = CreateChannel(BotNotificationsChannelId);

		_guildMock = Substitute.For<IDiscordGuild>();
		_guildMock.Name.Returns("NLBE");
		_guildMock.GetChannel(HallOfFameChannelId).Returns(_hallOfFameChannelMock);
		_guildMock.GetChannel(MasteryReplaysChannelId).Returns(_masteryReplaysChannelMock);
		_guildMock.GetChannel(BotNotificationsChannelId).Returns(_botNotificationsChannelMock);
		_masteryReplaysChannelMock.Guild.Returns(_guildMock);

		_memberMock = Substitute.For<IDiscordMember>();
		_uploadMessageMock = Substitute.For<IDiscordMessage>();
		_attachmentMock = Substitute.For<IDiscordAttachment>();
		_replyMessageMock = Substitute.For<IDiscordMessage>();
		_replyMessageMock.Content.Returns("reply");

		_replayServiceMock.GetReplayCard(default!, default!).ReturnsForAnyArgs(call => new EmbedOptions { Title = "Tiger II", Description = call.ArgAt<string>(2) });
		_messageServiceMock.SaySomethingWentWrong(default!, default!, default!, default!, default).ReturnsForAnyArgs(_replyMessageMock);
		_messageServiceMock.SayCannotBePlayedAt(default!, default!, default!, default!).ReturnsForAnyArgs(_replyMessageMock);
		_messageServiceMock.SendMessage(default!, default, default!, default!, default).ReturnsForAnyArgs(_replyMessageMock);
		_messageServiceMock.CreateEmbed(default!, default!, default).ReturnsForAnyArgs(_replyMessageMock);
		_messageServiceMock.CreateStandardEmbed(default!, default!, default).ReturnsForAnyArgs(call =>
			CreateEmbed(call.ArgAt<string>(0), call.ArgAt<string>(1)));

		_service = new HallOfFameService(_loggerMock, _options, _discordMessageUtils, _messageServiceMock,
										 _replayServiceMock, _vehiclesRepositoryMock, _backupStoreMock);
	}

	[TestCleanup]
	public void Cleanup()
	{
		_realDiscordClient.Dispose();
	}

	#region Handle: validation

	[TestMethod]
	public async Task Handle_ReturnsEmptyResult_WhenMasteryReplaysChannelIsMissing()
	{
		// Arrange.
		_guildMock.GetChannel(MasteryReplaysChannelId).Returns((IDiscordChannel?) null);

		// Act.
		Tuple<string, IDiscordMessage?> result = await HandleAsync();

		// Assert.
		Assert.AreEqual(string.Empty, result.Item1);
		Assert.IsNull(result.Item2);
		await _replayServiceMock.DidNotReceiveWithAnyArgs().GetReplayInfo(default!, default!, default!);
	}

	[TestMethod]
	public async Task Handle_RejectsReplay_WhenPostedInOtherChannel()
	{
		// Act.
		Tuple<string, IDiscordMessage?> result = await _service.Handle(string.Empty, ReplaySource.OfFile(_attachmentMock), CreateChannel(999), _guildMock, _memberMock, _uploadMessageMock);

		// Assert.
		Assert.AreEqual("Kanaal is niet geschikt voor HOF.", result.Item1);
		await _replayServiceMock.DidNotReceiveWithAnyArgs().GetReplayInfo(default!, default!, default!);
	}

	[TestMethod]
	public async Task Handle_RejectsReplay_FromBotNotificationsChannel()
	{
		// Act.
		Tuple<string, IDiscordMessage?> result = await _service.Handle(string.Empty, ReplaySource.OfFile(_attachmentMock), _botNotificationsChannelMock, _guildMock, _memberMock, _uploadMessageMock);

		// Assert.
		Assert.AreEqual("Kanaal is niet geschikt voor HOF.", result.Item1);
		await _replayServiceMock.DidNotReceiveWithAnyArgs().GetReplayInfo(default!, default!, default!);
	}

	[TestMethod]
	public async Task Handle_ReturnsMessage_WhenReplayCannotBeRead()
	{
		// Arrange.
		_replayServiceMock.GetReplayInfo(Arg.Any<string>(), ReplaySource.OfFile(_attachmentMock), Arg.Any<IDiscordMember>()).Returns((WotInspectorBattle?) null);
		_attachmentMock.FileName.Returns("battle.wotbreplay");

		// Act.
		Tuple<string, IDiscordMessage?> result = await HandleAsync();

		// Assert.
		Assert.AreEqual("Replayobject was null.", result.Item1);
		await _messageServiceMock.Received(1).SendMessage(Arg.Any<IDiscordChannel>(), Arg.Any<IDiscordMember>(), Arg.Any<string>(), Constants.REPLAY_NOT_READ_MESSAGE, MessageSeverity.Error);
		Assert.IsNull(result.Item2);
		_loggerMock.Received(1).Log(
			LogLevel.Warning,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o.ToString()!.StartsWith("Replay battle.wotbreplay of ") && o.ToString()!.EndsWith(" could not be read; Hall of Fame check skipped.")),
			null,
			Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task Handle_TellsTheMemberWhy_WhenTheReplayIsRefused()
	{
		// Arrange.
		_replayServiceMock.GetReplayInfo(Arg.Any<string>(), ReplaySource.OfFile(_attachmentMock), Arg.Any<IDiscordMember>())
			.Returns(Task.FromException<WotInspectorBattle?>(new ReplayRefusedException("Deze replay is te groot.")));

		// Act.
		Tuple<string, IDiscordMessage?> result = await HandleAsync();

		// Assert.
		Assert.AreEqual("Deze replay is te groot.", result.Item1);
		Assert.IsNull(result.Item2);
		await _messageServiceMock.Received(1).SendMessage(_masteryReplaysChannelMock, _memberMock, Arg.Any<string>(), "Deze replay is te groot.", MessageSeverity.Warning);
	}

	[TestMethod]
	public async Task Handle_RejectsSpecialGameModes()
	{
		// Arrange.
		WotInspectorBattle battle = CreateBattle("abc", damage: 1000);
		battle.BattleType = 2;
		ArrangeReplay(battle);

		// Act.
		Tuple<string, IDiscordMessage?> result = await HandleAsync();

		// Assert.
		await _messageServiceMock.Received(1).SaySomethingWentWrong(_masteryReplaysChannelMock, _memberMock, "NLBE",
			Arg.Is<string>(s => s!.Contains("standaardbattles")), MessageSeverity.Warning);
		await _messageServiceMock.Received(1).CreateEmbed(_masteryReplaysChannelMock, Arg.Is<EmbedOptions>(e => e!.Description.Length == 0));
		Assert.AreSame(_replyMessageMock, result.Item2);
		AssertHallOfFameUnchanged();
	}

	[TestMethod]
	public async Task Handle_RejectsRoomTypesThatDoNotCount()
	{
		// Arrange.
		WotInspectorBattle battle = CreateBattle("abc", damage: 1000);
		battle.RoomType = 2;
		ArrangeReplay(battle);

		// Act.
		await HandleAsync();

		// Assert.
		await _messageServiceMock.Received(1).SayCannotBePlayedAt(_masteryReplaysChannelMock, _memberMock, "NLBE", battle.RoomTypeAsString);
		AssertHallOfFameUnchanged();
		_loggerMock.DidNotReceive().Log(LogLevel.Warning, Arg.Any<EventId>(), Arg.Any<object>(), Arg.Any<Exception?>(), Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task Handle_WarnsAboutTheNumber_WhenTheRoomTypeIsUnknown()
	{
		// Arrange.
		WotInspectorBattle battle = CreateBattle("abc", damage: 1000);
		battle.RoomType = 99;
		ArrangeReplay(battle);

		// Act.
		await HandleAsync();

		// Assert.
		await _messageServiceMock.Received(1).SayCannotBePlayedAt(_masteryReplaysChannelMock, _memberMock, "NLBE", string.Empty);
		_loggerMock.Received(1).Log(
			LogLevel.Warning,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains("unknown room type 99")),
			null,
			Arg.Any<Func<object, Exception?, string>>());
		AssertHallOfFameUnchanged();
	}

	[TestMethod]
	public async Task Handle_RejectsReplay_FromPlayerOutsideNlbeClans()
	{
		// Arrange.
		WotInspectorBattle battle = CreateBattle("abc", damage: 1000);
		SetClan(battle, 1);
		ArrangeReplay(battle);

		// Act.
		await HandleAsync();

		// Assert.
		await _messageServiceMock.Received(1).SaySomethingWentWrong(_masteryReplaysChannelMock, _memberMock, "NLBE",
			Arg.Is<string>(s => s!.Contains("NLBE-clanleden")), MessageSeverity.Warning);
		AssertHallOfFameUnchanged();
	}

	[TestMethod]
	public async Task Handle_RejectsReplay_WhenTheProtagonistIsMissingFromThePlayerData()
	{
		// Arrange.
		WotInspectorBattle battle = CreateBattle("abc", damage: 1000);
		battle.PlayersData = [];
		ArrangeReplay(battle);

		// Act.
		await HandleAsync();

		// Assert.
		await _messageServiceMock.Received(1).SaySomethingWentWrong(_masteryReplaysChannelMock, _memberMock, "NLBE",
			Arg.Is<string>(s => s!.Contains("NLBE-clanleden")), MessageSeverity.Warning);
		AssertHallOfFameUnchanged();
	}

	[TestMethod]
	[DataRow(NlbeClanId)]
	[DataRow(Nlbe2ClanId)]
	public async Task Handle_AcceptsReplay_FromBothNlbeClans(long clanId)
	{
		// Arrange.
		WotInspectorBattle battle = CreateBattle("abc", damage: 1000);
		SetClan(battle, clanId);
		ArrangeReplay(battle);
		IDiscordMessage tierMessage = CreateTierMessage(8, 1, ("Tiger II", [Entry("Alice", "old", 2000)]));
		ArrangeHallOfFame(tierMessage);

		// Act.
		await HandleAsync();

		// Assert.
		await tierMessage.Received(1).ModifyAsync(Arg.Any<IDiscordEmbed>());
	}

	[TestMethod]
	[DataRow(1, 999, 1000)] // Second place in a normal battle.
	[DataRow(7, 999, 1000)] // Second place in a rating battle.
	[DataRow(1, 0, 0)] // No damage never counts, also when nobody has more.
	public async Task Handle_RejectsReplay_AndStillShowsTheCard_WithoutAMasteryBadgeOrTheMostDamage(int roomType, int damage, int enemyDamage)
	{
		// Arrange.
		WotInspectorBattle battle = CreateBattle("abc", damage);
		battle.RoomType = roomType;
		battle.MasteryBadge = MasteryBadge.None;
		AddOtherPlayers(battle, 10, enemyDamage);
		ArrangeReplay(battle);
		ArrangeHallOfFame(CreateTierMessage(8, 1));

		// Act.
		Tuple<string, IDiscordMessage?> result = await HandleAsync();

		// Assert.
		await _messageServiceMock.Received(1).SaySomethingWentWrong(_masteryReplaysChannelMock, _memberMock, "NLBE",
			"**Deze replay telt niet mee voor de Hall Of Fame. Je hebt in de battle minstens een mastery badge van de 3e klasse nodig, of de meeste damage van alle spelers. Plaats een replay die daaraan voldoet.**", MessageSeverity.Warning);
		await _replayServiceMock.Received(1).GetReplayCard(_guildMock, battle); // Also registers the score for the weekly event.
		await _messageServiceMock.Received(1).CreateEmbed(_masteryReplaysChannelMock, Arg.Is<EmbedOptions>(e => e!.Description.Length == 0));
		Assert.AreEqual(HallOfFameService.RejectedResult, result.Item1);
		Assert.AreSame(_replyMessageMock, result.Item2);
		AssertHallOfFameUnchanged();
		AssertLogged(LogLevel.Information, "no mastery badge");
	}

	[TestMethod]
	[DataRow(MasteryBadge.ThirdClass, 1)]
	[DataRow(MasteryBadge.SecondClass, 1)]
	[DataRow(MasteryBadge.FirstClass, 1)]
	[DataRow(MasteryBadge.AceTanker, 1)]
	[DataRow(MasteryBadge.ThirdClass, 2)]
	public async Task Handle_AcceptsReplay_WithAnyMasteryBadge_WithoutTheMostDamage(MasteryBadge badge, int battleResult)
	{
		// Arrange.
		WotInspectorBattle battle = CreateBattle("abc", damage: 1000);
		battle.MasteryBadge = badge;
		battle.BattleResult = battleResult;
		AddOtherPlayers(battle, 3000);

		// Act & Assert.
		await AssertAccepted(battle);
		AssertNoWarningLogged();
	}

	[TestMethod]
	[DataRow(1, 999)]
	[DataRow(2, 999)]
	[DataRow(2, 1000)] // Shared first place.
	public async Task Handle_AcceptsReplay_WithTheMostDamage_WithoutAMasteryBadge(int battleResult, int enemyDamage)
	{
		// Arrange.
		WotInspectorBattle battle = CreateBattle("abc", damage: 1000);
		battle.MasteryBadge = MasteryBadge.None;
		battle.BattleResult = battleResult;
		AddOtherPlayers(battle, 10, enemyDamage);

		// Act & Assert.
		await AssertAccepted(battle);
		AssertNoWarningLogged();
	}

	[TestMethod]
	[DataRow(4, MasteryBadge.None)]
	[DataRow(5, MasteryBadge.None)]
	[DataRow(4, null)]
	[DataRow(5, null)]
	public async Task Handle_AcceptsTournamentReplay_WithoutAMasteryBadgeOrTheMostDamage(int roomType, MasteryBadge? badge)
	{
		// Arrange.
		WotInspectorBattle battle = CreateBattle("abc", damage: 1000);
		battle.RoomType = roomType;
		battle.MasteryBadge = badge;
		AddOtherPlayers(battle, 3000);

		// Act & Assert.
		await AssertAccepted(battle);
		AssertNoWarningLogged();
	}

	[TestMethod]
	public async Task Handle_RejectsReplay_WhenOnlyTheAchievementsShowThatThereIsNoBadge()
	{
		// Arrange.
		WotInspectorBattle battle = CreateBattle("abc", damage: 1000);
		battle.MasteryBadge = null;
		battle.ProtagonistPlayerData!.Achievements = new()
		{
			["403"] = 1
		};
		AddOtherPlayers(battle, 3000);
		ArrangeReplay(battle);

		// Act.
		await HandleAsync();

		// Assert.
		AssertHallOfFameUnchanged();
		AssertLogged(LogLevel.Information, "no mastery badge");
	}

	[TestMethod]
	[DataRow(3000, 1)]
	[DataRow(500, 0)] // The most damage already counts, so the badge does not matter.
	public async Task Handle_AcceptsReplay_AndOnlyWarnsWhenTheBadgeMatters_WhenWotInspectorDoesNotSayWhichBadgeWasEarned(int enemyDamage, int warnings)
	{
		// Arrange.
		WotInspectorBattle battle = CreateBattle("abc", damage: 1000);
		battle.MasteryBadge = null;
		battle.ProtagonistPlayerData!.Achievements = null;
		AddOtherPlayers(battle, enemyDamage);

		// Act & Assert.
		await AssertAccepted(battle);
		_loggerMock.Received(warnings).Log(LogLevel.Warning, Arg.Any<EventId>(), Arg.Is<object>(o => o!.ToString()!.Contains("mastery badge")), null, Arg.Any<Func<object, Exception?, string>>());
	}

	#endregion

	#region Handle: adding replays

	[TestMethod]
	public async Task Handle_AddsReplayAtCorrectPosition_WhenTankHasFreePlaces()
	{
		// Arrange.
		ArrangeReplay(CreateBattle("new", damage: 2500, player: "Bob"));
		IDiscordMessage tierMessage = CreateTierMessage(8, 1, ("Tiger II", [Entry("Alice", "a", 3000), Entry("Carol", "c", 2000)]));
		ArrangeHallOfFame(tierMessage);

		// Act.
		Tuple<string, IDiscordMessage?> result = await HandleAsync();

		// Assert.
		List<Tuple<string, List<TankHof>>> hof = ReadModifiedHallOfFame(tierMessage, 8);
		string[] expectedPlayers = ["Alice", "Bob", "Carol"];
		CollectionAssert.AreEqual(expectedPlayers, hof.Single().Item2.Select(h => h.Speler).ToArray());
		await _messageServiceMock.Received(1).CreateEmbed(_masteryReplaysChannelMock, Arg.Is<EmbedOptions>(e => e!.Description == HofResultText.Added(2) && e.IsForReplay), _uploadMessageMock);
		Assert.AreSame(_replyMessageMock, result.Item2);
	}

	[TestMethod]
	public async Task Handle_AddsFirstReplay_WhenTierHasNoReplaysYet()
	{
		// Arrange.
		ArrangeReplay(CreateBattle("new", damage: 2500, player: "Bob"));
		IDiscordMessage tierMessage = CreateTierMessage(8, 1);
		ArrangeHallOfFame(tierMessage);

		// Act.
		await HandleAsync();

		// Assert.
		List<Tuple<string, List<TankHof>>> hof = ReadModifiedHallOfFame(tierMessage, 8);
		Assert.AreEqual("Tiger II", hof.Single().Item1);
		Assert.AreEqual("Bob", hof.Single().Item2.Single().Speler);
		Assert.AreEqual(2500, hof.Single().Item2.Single().Damage);
		await _messageServiceMock.Received(1).CreateEmbed(_masteryReplaysChannelMock, Arg.Is<EmbedOptions>(e => e!.Description == HofResultText.Added(1) && e.IsForReplay), _uploadMessageMock);
	}

	[TestMethod]
	public async Task Handle_ReplacesLowestEntry_WhenTankIsFullAndReplayIsBetter()
	{
		// Arrange.
		ArrangeReplay(CreateBattle("new", damage: 2500, player: "Bob"));
		IDiscordMessage tierMessage = CreateTierMessage(8, 1, ("Tiger II", [Entry("Alice", "a", 3000), Entry("Carol", "c", 2000), Entry("Dave", "d", 1000)]));
		ArrangeHallOfFame(tierMessage);

		// Act.
		await HandleAsync();

		// Assert.
		List<Tuple<string, List<TankHof>>> hof = ReadModifiedHallOfFame(tierMessage, 8);
		string[] expectedPlayers = ["Alice", "Bob", "Carol"];
		CollectionAssert.AreEqual(expectedPlayers, hof.Single().Item2.Select(h => h.Speler).ToArray());
		await _messageServiceMock.Received(1).CreateEmbed(_masteryReplaysChannelMock, Arg.Is<EmbedOptions>(e => e!.Description == HofResultText.Added(2) && e.IsForReplay), _uploadMessageMock);
	}

	[TestMethod]
	public async Task Handle_KeepsHallOfFame_WhenTankIsFullAndReplayIsNotBetter()
	{
		// Arrange.
		ArrangeReplay(CreateBattle("new", damage: 900, player: "Bob"));
		IDiscordMessage tierMessage = CreateTierMessage(8, 1, ("Tiger II", [Entry("Alice", "a", 3000), Entry("Carol", "c", 2000), Entry("Dave", "d", 1000)]));
		ArrangeHallOfFame(tierMessage);

		// Act.
		await HandleAsync();

		// Assert.
		await tierMessage.DidNotReceive().ModifyAsync(Arg.Any<IDiscordEmbed>());
		await _messageServiceMock.Received(1).CreateEmbed(_masteryReplaysChannelMock, Arg.Is<EmbedOptions>(e => e!.Description == HofResultText.NotGoodEnough && e.IsForReplay), _uploadMessageMock);
	}

	[TestMethod]
	public async Task Handle_KeepsHallOfFame_WhenReplayWasAlreadyAdded()
	{
		// Arrange.
		ArrangeReplay(CreateBattle("a", damage: 3000, player: "Alice"));
		IDiscordMessage tierMessage = CreateTierMessage(8, 1, ("Tiger II", [Entry("Alice", "a", 3000)]));
		ArrangeHallOfFame(tierMessage);

		// Act.
		Tuple<string, IDiscordMessage?> result = await HandleAsync();

		// Assert.
		await tierMessage.DidNotReceive().ModifyAsync(Arg.Any<IDiscordEmbed>());
		await _messageServiceMock.Received(1).CreateEmbed(_masteryReplaysChannelMock, Arg.Is<EmbedOptions>(e => e!.Description == HofResultText.AlreadyPresent));
		Assert.AreEqual(string.Empty, result.Item1);
	}

	[TestMethod]
	[DataRow(LinkWithQuery, DisplayName = "Link as WotInspector returns it")]
	[DataRow(EscapedLinkWithQuery, DisplayName = "Link escaped by an older version")]
	public async Task Handle_KeepsHallOfFame_WhenReplayWithAQueryStringWasAlreadyAdded(string existingLink)
	{
		// Arrange.
		WotInspectorBattle battle = CreateBattle(LionReplayId, damage: 3000, player: "Alice");
		battle.DetailsUrl = LinkWithQuery;
		ArrangeReplay(battle);
		IDiscordMessage tierMessage = CreateTierMessage(8, 1, ("Tiger II", [$"[Alice]({existingLink}) `3000 dmg`"]));
		ArrangeHallOfFame(tierMessage);

		// Act.
		await HandleAsync();

		// Assert.
		await tierMessage.DidNotReceive().ModifyAsync(Arg.Any<IDiscordEmbed>());
		await _messageServiceMock.Received(1).CreateEmbed(_masteryReplaysChannelMock, Arg.Is<EmbedOptions>(e => e!.Description == HofResultText.AlreadyPresent));
	}

	[TestMethod]
	public async Task EditHOFMessage_LeavesTheQueryOutOfOldReplayLinks()
	{
		// Arrange.
		IDiscordMessage message = CreateTierMessage(10, 1, ("Lion", [$"[Alice]({EscapedLinkWithQuery}) `3747 dmg`"]));
		List<Tuple<string, List<TankHof>>> hof = HallOfFameService.ConvertHOFMessageToTupleListAsync(message, 10);

		// Act.
		await _service.EditHOFMessage(message, hof);

		// Assert.
		Assert.AreEqual(LinkWithoutQuery, hof.Single().Item2.Single().Link);
		Assert.AreEqual($"1. [Alice]({LinkWithoutQuery}) `3747 dmg`", GetModifiedEmbed(message).Fields.Single().Value.TrimEnd());
	}

	[TestMethod]
	public async Task Handle_MatchesTankNameIgnoringCase()
	{
		// Arrange.
		ArrangeReplay(CreateBattle("new", damage: 2500, player: "Bob"));
		IDiscordMessage tierMessage = CreateTierMessage(8, 1, ("Tiger II", [Entry("Alice", "a", 3000)]));
		ArrangeHallOfFame(tierMessage);
		_vehiclesRepositoryMock.GetByIdAsync(VehicleId).Returns(new WotbVehicle { TankId = VehicleId, Name = "TIGER II", Tier = 8 });

		// Act.
		await HandleAsync();

		// Assert.
		List<Tuple<string, List<TankHof>>> hof = ReadModifiedHallOfFame(tierMessage, 8);
		Assert.AreEqual("Tiger II", hof.Single().Item1);
		string[] expectedPlayers = ["Alice", "Bob"];
		CollectionAssert.AreEqual(expectedPlayers, hof.Single().Item2.Select(h => h.Speler).ToArray());
	}

	[TestMethod]
	public async Task Handle_AddsToTheTankUnderItsOldName_WhenTheHallOfFameHasThatName()
	{
		// Arrange.
		ArrangeReplay(CreateBattle("new", damage: 2500, player: "Bob"));
		IDiscordMessage tierMessage = CreateTierMessage(8, 1, ("Panther II", [Entry("Carol", "c", 1000)]), ("Object 140", [Entry("Alice", "a", 3000)]));
		ArrangeHallOfFame(tierMessage);
		_vehiclesRepositoryMock.GetByIdAsync(VehicleId).Returns(new WotbVehicle { TankId = VehicleId, Name = "Obj. 140", Tier = 8, Aliases = ["Object 140"] });

		// Act.
		await HandleAsync();

		// Assert.
		List<Tuple<string, List<TankHof>>> hof = ReadModifiedHallOfFame(tierMessage, 8);
		string[] expectedTanks = ["Panther II", "Object 140"];
		string[] expectedPlayers = ["Alice", "Bob"];
		CollectionAssert.AreEqual(expectedTanks, hof.Select(tank => tank.Item1).ToArray());
		CollectionAssert.AreEqual(expectedPlayers, hof[1].Item2.Select(entry => entry.Speler).ToArray());
	}

	[TestMethod]
	public async Task Handle_AddsNewTank_WhenTierAlreadyContainsOtherTanks()
	{
		// Arrange.
		ArrangeReplay(CreateBattle("new", damage: 2500, player: "Bob"));
		IDiscordMessage tierMessage = CreateTierMessage(8, 1, ("Panther II", [Entry("Alice", "a", 3000)]));
		ArrangeHallOfFame(tierMessage);

		// Act.
		Tuple<string, IDiscordMessage?> result = await HandleAsync();

		// Assert.
		List<Tuple<string, List<TankHof>>> hof = ReadModifiedHallOfFame(tierMessage, 8);
		string[] expectedTanks = ["Panther II", "Tiger II"];
		CollectionAssert.AreEqual(expectedTanks, hof.Select(t => t.Item1).ToArray());
		Assert.AreEqual("Bob", hof[1].Item2.Single().Speler);
		await _messageServiceMock.Received(1).CreateEmbed(_masteryReplaysChannelMock, Arg.Is<EmbedOptions>(e => e!.Description == HofResultText.Added(1) && e.IsForReplay), _uploadMessageMock);
		Assert.AreSame(_replyMessageMock, result.Item2);
	}

	[TestMethod]
	public async Task Handle_UsesTierMessageThatContainsTheTank_WhenTierHasMultipleMessages()
	{
		// Arrange.
		ArrangeReplay(CreateBattle("new", damage: 2500, player: "Bob"));
		IDiscordMessage firstMessage = CreateTierMessage(8, 1, ("Panther II", [Entry("Alice", "a", 3000)]));
		IDiscordMessage secondMessage = CreateTierMessage(8, 2, ("Tiger II", [Entry("Carol", "c", 3000)]));
		ArrangeHallOfFame(secondMessage, firstMessage); // Discord returns the newest message first.

		// Act.
		await HandleAsync();

		// Assert.
		await firstMessage.DidNotReceive().ModifyAsync(Arg.Any<IDiscordEmbed>());
		await secondMessage.Received(1).ModifyAsync(Arg.Any<IDiscordEmbed>());
	}

	[TestMethod]
	public async Task Handle_ReportsError_WhenVehicleIsUnknown()
	{
		// Arrange.
		ArrangeReplay(CreateBattle("new", damage: 2500));
		IDiscordMessage tierMessage = CreateTierMessage(8, 1, ("Tiger II", [Entry("Alice", "a", 3000)]));
		ArrangeHallOfFame(tierMessage);
		_vehiclesRepositoryMock.GetByIdAsync(VehicleId).Returns((WotbVehicle?) null);

		// Act.
		Tuple<string, IDiscordMessage?> result = await HandleAsync();

		// Assert.
		await _messageServiceMock.Received(1).SaySomethingWentWrong(_masteryReplaysChannelMock, _memberMock, "NLBE",
			Arg.Is<string>(s => s!.Contains("tank van de replay")), MessageSeverity.Error);
		Assert.AreEqual(HallOfFameService.RejectedResult, result.Item1);
		await tierMessage.DidNotReceive().ModifyAsync(Arg.Any<IDiscordEmbed>());
	}

	[TestMethod]
	public async Task Handle_CreatesTierMessageAtTheEnd_WhenTierIsMissingAndNoLowerTiersExist()
	{
		// Arrange.
		ArrangeReplay(CreateBattle("new", damage: 2500, player: "Bob"));
		ArrangeHallOfFame(CreateTierMessage(10, 1));
		IDiscordMessage newTier8 = CreateTierMessage(8, 2);
		_hallOfFameChannelMock.SendMessageAsync(null!, Arg.Is<IDiscordEmbed>(e => e!.Title == TierTitle(8))).Returns(newTier8);

		// Act.
		await HandleAsync();

		// Assert.
		Assert.AreEqual("Bob", ReadModifiedHallOfFame(newTier8, 8).Single().Item2.Single().Speler);
		await _messageServiceMock.DidNotReceiveWithAnyArgs().SaySomethingWentWrong(default!, default!, default!, default!, default);
	}

	[TestMethod]
	public async Task Handle_AddsReplayToTheOldMessageAndRenewsItsTitle_WhenTheTitleStillHasTheNumberEmoji()
	{
		// Arrange.
		ArrangeReplay(CreateBattle("new", damage: 2500, player: "Bob"));
		IDiscordMessage tier8 = CreateTierMessage(OldTierTitle(8), 2, ("Tiger II", [Entry("Alice", "a", 3000)]));
		IDiscordMessage tier7 = CreateTierMessage(TierTitle(7), 3);
		ArrangeHallOfFame(tier7, tier8, CreateTierMessage(OldTierTitle(9), 1));

		// Act.
		await HandleAsync();

		// Assert.
		string[] expectedPlayers = ["Alice", "Bob"];
		CollectionAssert.AreEqual(expectedPlayers, ReadModifiedHallOfFame(tier8, 8).Single().Item2.Select(entry => entry.Speler).ToArray());
		Assert.AreEqual("Tier VIII", GetModifiedEmbed(tier8).Title);
		await tier7.DidNotReceiveWithAnyArgs().ModifyAsync(default!);
		await _hallOfFameChannelMock.DidNotReceiveWithAnyArgs().SendMessageAsync(default!, default!);
	}

	[TestMethod]
	public async Task Handle_CreatesTheTierInOrder_WhenOldAndNewTitlesAreMixed()
	{
		// Arrange.
		ArrangeReplay(CreateBattle("new", damage: 2500, player: "Bob"));
		IDiscordMessage tier9 = CreateTierMessage(OldTierTitle(9), 1);
		IDiscordMessage tier7 = CreateTierMessage(OldTierTitle(7), 2);
		IDiscordMessage tier6 = CreateTierMessage(TierTitle(6), 3);
		ArrangeHallOfFame(tier6, tier7, tier9);
		IDiscordMessage newTier8 = CreateTierMessage(8, 2);
		_hallOfFameChannelMock.GetMessageAsync(2).Returns(newTier8);

		// Act.
		await HandleAsync();

		// Assert.
		await tier7.Received(1).ModifyAsync(Arg.Is<IDiscordEmbed>(e => e!.Title == "Tier VIII"));
		await tier9.DidNotReceive().ModifyAsync(Arg.Any<IDiscordEmbed>());
		Assert.AreEqual("Bob", ReadModifiedHallOfFame(newTier8, 8).Single().Item2.Single().Speler);
	}

	[TestMethod]
	public void GetTierMessages_ReturnsOnlyTheMessagesOfThatTier_ForOldAndNewTitles()
	{
		// Arrange. "Tier I" is also the start of "Tier II", "Tier IV" and "Tier IX".
		List<IDiscordMessage> newMessages = [.. Enumerable.Range(1, 10).Select(tier => CreateTierMessage(tier, (ulong) tier))];
		List<IDiscordMessage> oldMessages = [.. Enumerable.Range(1, 10).Select(tier => CreateTierMessage(OldTierTitle(tier), (ulong) (tier + 10)))];
		List<IDiscordMessage> messages = [.. newMessages, .. oldMessages];

		for (int tier = 1; tier <= 10; tier++)
		{
			// Act.
			List<IDiscordMessage> result = _service.GetTierMessages(tier, messages);

			// Assert.
			IDiscordMessage[] expected = [oldMessages[tier - 1], newMessages[tier - 1]];
			CollectionAssert.AreEqual(expected, result);
		}
	}

	[TestMethod]
	public async Task Handle_MovesLowerTiersDown_WhenTierMessageIsMissing()
	{
		// Arrange.
		ArrangeReplay(CreateBattle("new", damage: 2500, player: "Bob"));
		IDiscordMessage tier9 = CreateTierMessage(9, 1);
		IDiscordMessage tier7 = CreateTierMessage(7, 2, ("Tiger I", [Entry("Alice", "a", 3000)]));
		IDiscordMessage tier6 = CreateTierMessage(6, 3, ("KV-1S", [Entry("Carol", "c", 2000)]));
		ArrangeHallOfFame(tier6, tier7, tier9);
		IDiscordMessage newTier8 = CreateTierMessage(8, 2);
		_hallOfFameChannelMock.GetMessageAsync(2).Returns(newTier8);

		// Act.
		await HandleAsync();

		// Assert.
		// Every lower tier moves one message down: tier 7's message becomes tier 8, tier 6's becomes tier 7, and tier 6 is re-posted.
		await tier7.Received(1).ModifyAsync(Arg.Is<IDiscordEmbed>(e => e!.Title == TierTitle(8)));
		await tier6.Received(1).ModifyAsync(null!, Arg.Is<IDiscordEmbed>(e => e!.Title == TierTitle(7)));
		await _hallOfFameChannelMock.Received(1).SendMessageAsync(null!, Arg.Is<IDiscordEmbed>(e => e!.Title == TierTitle(6) && e.Fields.Count == 1));
		Assert.AreEqual("Bob", ReadModifiedHallOfFame(newTier8, 8).Single().Item2.Single().Speler);
		await tier9.DidNotReceive().ModifyAsync(Arg.Any<IDiscordEmbed>());
	}

	[TestMethod]
	public async Task Handle_ReportsError_WhenHallOfFameChannelIsMissing()
	{
		// Arrange.
		ArrangeReplay(CreateBattle("new", damage: 2500));
		_guildMock.GetChannel(HallOfFameChannelId).Returns((IDiscordChannel?) null);

		// Act.
		await HandleAsync();

		// Assert.
		await _messageServiceMock.Received(1).SaySomethingWentWrong(_masteryReplaysChannelMock, _memberMock, "NLBE",
			Arg.Is<string>(s => s!.Contains("kon niet gevonden worden")), MessageSeverity.Error);
	}

	[TestMethod]
	public async Task Handle_ReportsErrorAndKeepsHallOfFame_WhenAnotherBotPostedATierMessage()
	{
		// Arrange.
		ArrangeReplay(CreateBattle("new", damage: 2500));
		IDiscordMessage tierMessage = CreateTierMessage(8, 1, ("Tiger II", [Entry("Alice", "a", 3000)]));
		SetAuthor(tierMessage, OtherBotUserId);
		ArrangeHallOfFame(tierMessage);

		// Act.
		await HandleAsync();

		// Assert.
		await tierMessage.DidNotReceiveWithAnyArgs().ModifyAsync(default!);
		await _messageServiceMock.Received(1).SaySomethingWentWrong(_masteryReplaysChannelMock, _memberMock, "NLBE", "**Het bericht van de tier van de replay kon niet gevonden worden! De bot probeert het later nog een keer.**", MessageSeverity.Error);
		_loggerMock.Received(1).Log(LogLevel.Error, Arg.Any<EventId>(), Arg.Is<object>(v => v.ToString()!.Contains("nlbe migratehof")), null, Arg.Any<Func<object, Exception?, string>>());
	}

	#endregion

	#region MigrateHOFMessages

	[TestMethod]
	public async Task PreviewMigration_CountsTheTierMessages_AndThoseOfAnotherBot()
	{
		// Arrange.
		IDiscordMessage tier10 = CreateTierMessage(10, 1);
		IDiscordMessage tier9 = CreateTierMessage(9, 2);
		IDiscordMessage other = Substitute.For<IDiscordMessage>();
		other.Embeds.Returns([]);
		SetAuthor(tier10, OtherBotUserId);
		ArrangeHallOfFame(other, tier9, tier10);

		// Act.
		HofMigrationPreview? result = await _service.PreviewMigration(_guildMock);

		// Assert.
		Assert.AreEqual(new HofMigrationPreview(2, 1), result);
		await tier10.DidNotReceive().DeleteAsync();
		await _hallOfFameChannelMock.DidNotReceiveWithAnyArgs().SendMessageAsync(default!, default!);
	}

	[TestMethod]
	public async Task PreviewMigration_ReturnsNull_WhenTheChannelIsMissing()
	{
		// Arrange.
		_guildMock.GetChannel(HallOfFameChannelId).Returns((IDiscordChannel?) null);

		// Act.
		HofMigrationPreview? result = await _service.PreviewMigration(_guildMock);

		// Assert.
		Assert.IsNull(result);
	}

	[TestMethod]
	public async Task MigrateHOFMessages_RepostsAllTierMessagesOldestFirst_AndDeletesTheOldOnes()
	{
		// Arrange.
		IDiscordMessage tier10 = CreateTierMessage(10, 1);
		IDiscordMessage tier9 = CreateTierMessage(9, 2);
		IDiscordMessage other = Substitute.For<IDiscordMessage>();
		other.Embeds.Returns([]);
		SetAuthor(tier10, OtherBotUserId);
		ArrangeHallOfFame(other, tier9, tier10);
		List<string> repostedTitles = [];
		await _hallOfFameChannelMock.SendMessageAsync(null!, Arg.Do<IDiscordEmbed>(embed => repostedTitles.Add(embed.Title)));

		// Act.
		int? result = await _service.MigrateHOFMessages(_guildMock);

		// Assert.
		Assert.AreEqual(2, result);
		string[] expectedTitles = [TierTitle(10), TierTitle(9)];
		CollectionAssert.AreEqual(expectedTitles, repostedTitles);
		await tier10.Received(1).DeleteAsync();
		await tier9.Received(1).DeleteAsync();
		await other.DidNotReceive().DeleteAsync();
	}

	[TestMethod]
	public async Task MigrateHOFMessages_DoesNothing_WhenAllTierMessagesAreOwn()
	{
		// Arrange.
		IDiscordMessage tier10 = CreateTierMessage(10, 1);
		ArrangeHallOfFame(tier10);

		// Act.
		int? result = await _service.MigrateHOFMessages(_guildMock);

		// Assert.
		Assert.AreEqual(0, result);
		await _hallOfFameChannelMock.DidNotReceiveWithAnyArgs().SendMessageAsync(default!, default!);
		await tier10.DidNotReceive().DeleteAsync();
	}

	[TestMethod]
	public async Task MigrateHOFMessages_ReturnsNull_WhenTheChannelIsMissing()
	{
		// Arrange.
		_guildMock.GetChannel(HallOfFameChannelId).Returns((IDiscordChannel?) null);

		// Act.
		int? result = await _service.MigrateHOFMessages(_guildMock);

		// Assert.
		Assert.IsNull(result);
	}

	#endregion

	#region ConvertHOFMessageToTupleListAsync / EditHOFMessage

	[TestMethod]
	public void ConvertHOFMessageToTupleList_ParsesTanksAndEntries()
	{
		// Arrange.
		IDiscordMessage message = CreateTierMessage(8, 1,
			("Tiger II", [Entry("Alice", "a", 3000), Entry("Player With Spaces", "b", 2000)]),
			("Panther II", [Entry("Carol", "c", 1500)]));

		// Act.
		List<Tuple<string, List<TankHof>>> hof = HallOfFameService.ConvertHOFMessageToTupleListAsync(message, 8);

		// Assert.
		Assert.HasCount(2, hof);
		Assert.AreEqual("Tiger II", hof[0].Item1);
		TankHof second = hof[0].Item2[1];
		Assert.AreEqual("Player With Spaces", second.Speler);
		Assert.AreEqual(ReplayBaseUrl + "b", second.Link);
		Assert.AreEqual(2000, second.Damage);
		Assert.AreEqual(8, second.Tier);
		Assert.AreEqual(2, second.Place);
		Assert.AreEqual("Carol", hof[1].Item2.Single().Speler);
	}

	[TestMethod]
	public void ConvertHOFMessageToTupleList_ReturnsNull_WhenMessageHasNoEntries()
	{
		// Act.
		List<Tuple<string, List<TankHof>>> hof = HallOfFameService.ConvertHOFMessageToTupleListAsync(CreateTierMessage(8, 1), 8);

		// Assert.
		Assert.IsNull(hof);
	}

	[TestMethod]
	public async Task EditHOFMessage_KeepsTheTierOfTheMessage_WhenNoEntriesRemain()
	{
		// Arrange.
		IDiscordMessage message = CreateTierMessage(8, 1, ("Tiger II", [Entry("Alice", "a", 4000)]));
		List<Tuple<string, List<TankHof>>> hof = [new("Tiger II", [])];

		// Act.
		await _service.EditHOFMessage(message, hof);

		// Assert.
		IDiscordEmbed embed = GetModifiedEmbed(message);
		Assert.AreEqual(TierTitle(8), embed.Title);
		Assert.IsEmpty(embed.Fields);
		Assert.HasCount(1, _service.GetTierMessages(8, [AsReceivedFromDiscord(embed)]));
	}

	[TestMethod]
	public async Task EditHOFMessage_WritesEntriesSortedByDamage_InParsableFormat()
	{
		// Arrange.
		IDiscordMessage message = Substitute.For<IDiscordMessage>();
		List<Tuple<string, List<TankHof>>> hof =
		[
			new("Tiger_II", [new TankHof(ReplayBaseUrl + "a", "Low", "Tiger_II", 1000, 8), new TankHof(ReplayBaseUrl + "b", "High_Player", "Tiger_II", 3000, 8)])
		];

		// Act.
		await _service.EditHOFMessage(message, hof);

		// Assert.
		IDiscordEmbed embed = GetModifiedEmbed(message);
		Assert.AreEqual(TierTitle(8), embed.Title);
		Assert.AreEqual("Tiger_II", embed.Fields[0].Name);
		Assert.StartsWith($"1. [HighˍPlayer]({ReplayBaseUrl}b) `3000 dmg`", embed.Fields[0].Value);

		List<Tuple<string, List<TankHof>>> parsed = HallOfFameService.ConvertHOFMessageToTupleListAsync(AsReceivedFromDiscord(embed), 8);
		string[] expectedPlayers = ["HighˍPlayer", "Low"];
		CollectionAssert.AreEqual(expectedPlayers, parsed.Single().Item2.Select(h => h.Speler).ToArray());
		int[] expectedDamage = [3000, 1000];
		CollectionAssert.AreEqual(expectedDamage, parsed.Single().Item2.Select(h => h.Damage).ToArray());
	}

	[TestMethod]
	public async Task EditHOFMessage_SkipsTanksWithoutEntries()
	{
		// Arrange.
		IDiscordMessage message = Substitute.For<IDiscordMessage>();
		List<Tuple<string, List<TankHof>>> hof =
		[
			new("Empty", []),
			new("Tiger II", [new TankHof(ReplayBaseUrl + "a", "Alice", "Tiger II", 1000, 8)])
		];

		// Act.
		await _service.EditHOFMessage(message, hof);

		// Assert.
		Assert.AreEqual("Tiger II", GetModifiedEmbed(message).Fields.Single().Name);
	}

	[TestMethod]
	public async Task EditHOFMessage_AddsMaintenanceReaction_WhenEditingFails()
	{
		// Arrange.
		IDiscordMessage message = Substitute.For<IDiscordMessage>();
		message.ModifyAsync(Arg.Any<IDiscordEmbed>()).ThrowsAsync(new InvalidOperationException("boom"));
		List<Tuple<string, List<TankHof>>> hof = [new("Tiger II", [new TankHof(ReplayBaseUrl + "a", "Alice", "Tiger II", 1000, 8)])];

		// Act.
		await _service.EditHOFMessage(message, hof);

		// Assert.
		await message.Received(1).CreateReactionAsync(Arg.Any<IDiscordEmoji>());
	}

	[TestMethod]
	public async Task EditHOFMessage_LogsMigrationHint_WhenTheMessageIsNotOwn()
	{
		// Arrange.
		IDiscordMessage message = Substitute.For<IDiscordMessage>();
		UnauthorizedAccessException exception = new();
		message.ModifyAsync(Arg.Any<IDiscordEmbed>()).ThrowsAsync(exception);
		List<Tuple<string, List<TankHof>>> hof = [new("Tiger II", [new TankHof(ReplayBaseUrl + "a", "Alice", "Tiger II", 1000, 8)])];

		// Act.
		await _service.EditHOFMessage(message, hof);

		// Assert.
		await message.Received(1).CreateReactionAsync(Arg.Any<IDiscordEmoji>());
		_loggerMock.Received(1).Log(LogLevel.Error, Arg.Any<EventId>(), Arg.Is<object>(v => v.ToString()!.Contains("nlbe migratehof")), exception, Arg.Any<Func<object, Exception?, string>>());
	}

	#endregion

	#region GetTierMessages / GetTankHofsPerPlayer

	[TestMethod]
	public void GetTierMessages_ReturnsMessagesOfTier_OldestFirst()
	{
		// Arrange.
		IDiscordMessage tier8First = CreateTierMessage(8, 1);
		IDiscordMessage tier8Second = CreateTierMessage(8, 2);
		IDiscordMessage tier7 = CreateTierMessage(7, 3);
		IDiscordMessage noEmbed = Substitute.For<IDiscordMessage>();
		noEmbed.Embeds.Returns([]);

		// Act.
		List<IDiscordMessage> result = _service.GetTierMessages(8, [noEmbed, tier7, tier8Second, tier8First]);

		// Assert.
		CollectionAssert.AreEqual(new[] { tier8First, tier8Second }, result);
	}

	[TestMethod]
	public async Task GetTankHofsPerPlayer_GroupsEntriesPerPlayer()
	{
		// Arrange.
		ArrangeHallOfFame(
			CreateTierMessage(8, 1, ("Tiger II", [Entry("Alice", "a", 3000), Entry("Bob", "b", 2000)])),
			CreateTierMessage(7, 2, ("Tiger I", [Entry("Alice", "c", 2500)])));

		// Act.
		List<Tuple<string, List<TankHof>>> players = await _service.GetTankHofsPerPlayer(_guildMock);

		// Assert.
		string[] expectedPlayers = ["Alice", "Bob"];
		CollectionAssert.AreEquivalent(expectedPlayers, players.Select(p => p.Item1).ToArray());
		string[] expectedTanks = ["Tiger I", "Tiger II"];
		CollectionAssert.AreEquivalent(expectedTanks, players.Single(p => p.Item1 == "Alice").Item2.Select(h => h.Tank).ToArray());
		Assert.AreEqual(2000, players.Single(p => p.Item1 == "Bob").Item2.Single().Damage);
	}

	[TestMethod]
	public async Task GetTankHofsPerPlayer_ReturnsEmpty_WhenHallOfFameChannelIsMissing()
	{
		// Arrange.
		_guildMock.GetChannel(HallOfFameChannelId).Returns((IDiscordChannel?) null);

		// Act.
		List<Tuple<string, List<TankHof>>> players = await _service.GetTankHofsPerPlayer(_guildMock);

		// Assert.
		Assert.IsEmpty(players);
	}

	#endregion

	#region CreateOrCleanHOFMessages

	[TestMethod]
	public async Task FindTierMessages_ReturnsTheUnpinnedTierMessages_WithOldAndNewTitles()
	{
		// Arrange.
		IDiscordMessage tier8 = CreateTierMessage(OldTierTitle(8), 1);
		IDiscordMessage tier7 = CreateTierMessage(7, 2);
		IDiscordMessage pinned = CreateTierMessage(1, 3);
		pinned.Pinned.Returns(true);
		ArrangeHallOfFame(CreateTierMessage("Something else", 4), pinned, tier7, tier8);

		// Act.
		List<Tuple<int, IDiscordMessage>> result = await _service.FindTierMessages(_hallOfFameChannelMock);

		// Assert.
		CollectionAssert.AreEqual(new List<Tuple<int, IDiscordMessage>> { new(7, tier7), new(8, tier8) }, result);
	}

	[TestMethod]
	public async Task CreateOrCleanHOFMessages_CreatesAllTiers_WhenChannelIsEmpty()
	{
		// Arrange.
		ArrangeHallOfFame();

		// Act.
		bool result = await _service.CreateOrCleanHOFMessages(_hallOfFameChannelMock);

		// Assert.
		Assert.IsTrue(result);
		await _hallOfFameChannelMock.Received(10).SendMessageAsync(null!, Arg.Any<IDiscordEmbed>());
		await _hallOfFameChannelMock.Received(1).SendMessageAsync(null!, Arg.Is<IDiscordEmbed>(e => e!.Title == TierTitle(10)));
		await _hallOfFameChannelMock.Received(1).SendMessageAsync(null!, Arg.Is<IDiscordEmbed>(e => e!.Title == TierTitle(1)));
	}

	[TestMethod]
	public async Task CreateOrCleanHOFMessages_ResetsExistingAndDeletesDuplicateTierMessages()
	{
		// Arrange.
		IDiscordMessage tier10 = CreateTierMessage(10, 1);
		IDiscordMessage tier9First = CreateTierMessage(9, 2);
		IDiscordMessage tier9Second = CreateTierMessage(9, 3);
		ArrangeHallOfFame(tier9Second, tier9First, tier10);

		// Act.
		await _service.CreateOrCleanHOFMessages(_hallOfFameChannelMock);

		// Assert.
		await tier10.Received(1).ModifyAsync(Arg.Is<IDiscordEmbed>(e => e!.Title == TierTitle(10)));
		await tier9First.Received(1).ModifyAsync(Arg.Is<IDiscordEmbed>(e => e!.Title == TierTitle(9)));
		await tier9Second.Received(1).DeleteAsync();
		await _hallOfFameChannelMock.Received(8).SendMessageAsync(null!, Arg.Any<IDiscordEmbed>());
	}

	#endregion

	#region HofAfterUpload

	[TestMethod]
	[DataRow("Kanaal is niet geschikt voor HOF.", DisplayName = "Result with text")]
	[DataRow("", DisplayName = "No result message")]
	public async Task HofAfterUpload_ReplacesTheInProgressReactionWithAnError_WhenTheReplayWasNotProcessed(string result)
	{
		// Act.
		await _service.HofAfterUpload(new(result, null), _uploadMessageMock);

		// Assert.
		await _uploadMessageMock.Received(1).DeleteReactionsEmojiAsync(Arg.Is<IDiscordEmoji>(e => e!.GetDiscordName() == Constants.IN_PROGRESS_REACTION));
		await _uploadMessageMock.Received(1).CreateReactionAsync(Arg.Is<IDiscordEmoji>(e => e!.GetDiscordName() == Constants.ERROR_REACTION));
		await _uploadMessageMock.Received(1).CreateReactionAsync(Arg.Any<IDiscordEmoji>());
	}

	[TestMethod]
	public async Task HofAfterUpload_MarksTheUploadToBeCheckedAgain_WhenTheHallOfFameCouldNotBeChangedTheFirstTime()
	{
		// Arrange.
		_uploadMessageMock.Reactions.Returns([]);

		// Act.
		await _service.HofAfterUpload(new(HallOfFameService.RetryableResult, _replyMessageMock), _uploadMessageMock);

		// Assert.
		await _uploadMessageMock.Received(1).CreateReactionAsync(Arg.Is<IDiscordEmoji>(e => e!.GetDiscordName() == Constants.RETRY_REACTION));
		_loggerMock.Received(1).Log(LogLevel.Warning, Arg.Any<EventId>(), Arg.Is<object>(v => v.ToString()!.Contains("marked it to be checked again")), null, Arg.Any<Func<object, Exception?, string>>());
		await _uploadMessageMock.Received(1).CreateReactionAsync(Arg.Any<IDiscordEmoji>());
	}

	[TestMethod]
	public async Task HofAfterUpload_ReplacesTheRetryReactionWithAnError_WhenTheHallOfFameCouldNotBeChangedAgain()
	{
		// Arrange.
		IDiscordMessage retried = CreateUpload(BotJoinedAt.AddDays(5), Constants.RETRY_REACTION);

		// Act.
		await _service.HofAfterUpload(new(HallOfFameService.RetryableResult, _replyMessageMock), retried);

		// Assert.
		await retried.Received(1).DeleteReactionsEmojiAsync(Arg.Is<IDiscordEmoji>(e => e!.GetDiscordName() == Constants.RETRY_REACTION));
		_loggerMock.Received(1).Log(LogLevel.Error, Arg.Any<EventId>(), Arg.Is<object>(v => v.ToString()!.Contains("on the second attempt either")), null, Arg.Any<Func<object, Exception?, string>>());
		await retried.Received(1).CreateReactionAsync(Arg.Is<IDiscordEmoji>(e => e!.GetDiscordName() == Constants.ERROR_REACTION));
		await retried.Received(1).CreateReactionAsync(Arg.Any<IDiscordEmoji>());
	}

	[TestMethod]
	[DataRow("Hoera! :trophy:", "Je replay staat op **plaats 2** in de Hall Of Fame van de Leo!\n\nline 1", DisplayName = "Result of an older version")]
	[DataRow("Leo", "Germany \u00B7 Tier X\nHoera! Je replay staat op **plaats 2** in de Hall Of Fame. \uD83C\uDFC6\nBob `4342` damage \u00B7 [Bekijk de replay op WotInspector](https://replay.example/1)", DisplayName = "Replay card")]
	public async Task HofAfterUpload_ReactsThumbsUpAndKeepsTheResult_WhenReplayIsInHallOfFame(string title, string description)
	{
		// Arrange.
		IDiscordMessage resultMessage = Substitute.For<IDiscordMessage>();
		resultMessage.Embeds.Returns([CreateEmbed(title, description)]);

		// Act.
		await _service.HofAfterUpload(new(string.Empty, resultMessage), _uploadMessageMock);

		// Assert.
		await _uploadMessageMock.Received(1).DeleteReactionsEmojiAsync(Arg.Is<IDiscordEmoji>(e => e!.GetDiscordName() == Constants.IN_PROGRESS_REACTION));
		await _uploadMessageMock.Received(1).CreateReactionAsync(Arg.Is<IDiscordEmoji>(e => e!.GetDiscordName() == ":thumbsup:"));
		await resultMessage.DidNotReceive().ModifyAsync(Arg.Any<IDiscordEmbed>());
	}

	[TestMethod]
	public async Task HofAfterUpload_ReactsThumbsDownAndKeepsTheResult_WhenReplayIsNotInHallOfFame()
	{
		// Arrange.
		IDiscordMessage resultMessage = Substitute.For<IDiscordMessage>();
		resultMessage.Embeds.Returns([CreateEmbed("Helaas... Deze replay staat er al in.", "line 1")]);

		// Act.
		await _service.HofAfterUpload(new(string.Empty, resultMessage), _uploadMessageMock);

		// Assert.
		await _uploadMessageMock.Received(1).CreateReactionAsync(Arg.Is<IDiscordEmoji>(e => e!.GetDiscordName() == ":thumbsdown:"));
		await resultMessage.DidNotReceive().ModifyAsync(Arg.Any<IDiscordEmbed>());
	}

	#endregion

	[TestMethod]
	public void Constructor_ThrowsArgumentNullException_WhenAnyDependencyIsNull()
	{
		Assert.ThrowsExactly<ArgumentNullException>(() => new HallOfFameService(null!, _options, _discordMessageUtils, _messageServiceMock, _replayServiceMock, _vehiclesRepositoryMock, _backupStoreMock));
		Assert.ThrowsExactly<ArgumentNullException>(() => new HallOfFameService(_loggerMock, null!, _discordMessageUtils, _messageServiceMock, _replayServiceMock, _vehiclesRepositoryMock, _backupStoreMock));
		Assert.ThrowsExactly<ArgumentNullException>(() => new HallOfFameService(_loggerMock, _options, null!, _messageServiceMock, _replayServiceMock, _vehiclesRepositoryMock, _backupStoreMock));
		Assert.ThrowsExactly<ArgumentNullException>(() => new HallOfFameService(_loggerMock, _options, _discordMessageUtils, null!, _replayServiceMock, _vehiclesRepositoryMock, _backupStoreMock));
		Assert.ThrowsExactly<ArgumentNullException>(() => new HallOfFameService(_loggerMock, _options, _discordMessageUtils, _messageServiceMock, null!, _vehiclesRepositoryMock, _backupStoreMock));
		Assert.ThrowsExactly<ArgumentNullException>(() => new HallOfFameService(_loggerMock, _options, _discordMessageUtils, _messageServiceMock, _replayServiceMock, null!, _backupStoreMock));
		Assert.ThrowsExactly<ArgumentNullException>(() => new HallOfFameService(_loggerMock, _options, _discordMessageUtils, _messageServiceMock, _replayServiceMock, _vehiclesRepositoryMock, null!));
	}

	#region Handle: editing fails / ProcessUpload

	[TestMethod]
	public async Task Handle_SaysSomethingWentWrong_WhenTheHallOfFameCannotBeEdited()
	{
		// Arrange.
		ArrangeReplay(CreateBattle("new", 5000));
		IDiscordMessage tierMessage = CreateTierMessage(8, 1, ("Tiger II", [Entry("Alice", "a", 4000)]));
		tierMessage.ModifyAsync(Arg.Any<IDiscordEmbed>()).ThrowsAsync(new InvalidOperationException("boom"));
		ArrangeHallOfFame(tierMessage);

		// Act.
		await HandleAsync();

		// Assert.
		await _messageServiceMock.Received(1).SaySomethingWentWrong(_masteryReplaysChannelMock, _memberMock, "NLBE", Arg.Is<string>(s => s!.Contains("kon niet aangepast worden")), MessageSeverity.Error);
		await _messageServiceMock.DidNotReceiveWithAnyArgs().CreateEmbed(default!, default!, default);
	}

	[TestMethod]
	public async Task ProcessUpload_MarksTheUploadToBeCheckedAgain_WhenTheHallOfFameCannotBeEdited()
	{
		// Arrange.
		_attachmentMock.FileName.Returns("battle.wotbreplay");
		_uploadMessageMock.Attachments.Returns([_attachmentMock]);
		_uploadMessageMock.Reactions.Returns([]);
		ArrangeReplay(CreateBattle("new", 5000));
		IDiscordMessage tierMessage = CreateTierMessage(8, 1, ("Tiger II", [Entry("Alice", "a", 4000)]));
		tierMessage.ModifyAsync(Arg.Any<IDiscordEmbed>()).ThrowsAsync(new InvalidOperationException("boom"));
		ArrangeHallOfFame(tierMessage);

		// Act.
		await _service.ProcessUpload(_guildMock, _masteryReplaysChannelMock, _uploadMessageMock, _memberMock);

		// Assert.
		await _uploadMessageMock.Received(1).CreateReactionAsync(Arg.Is<IDiscordEmoji>(e => e!.GetDiscordName() == Constants.RETRY_REACTION));
		await _uploadMessageMock.DidNotReceive().CreateReactionAsync(Arg.Is<IDiscordEmoji>(e => e!.GetDiscordName() == Constants.ERROR_REACTION));
	}

	[TestMethod]
	public async Task Handle_TellsTheMemberToActAndNotThatTheBotRetries_WhenTheHallOfFameCannotBeEditedAgain()
	{
		// Arrange.
		ArrangeReplay(CreateBattle("new", 5000));
		IDiscordMessage tierMessage = CreateTierMessage(8, 1, ("Tiger II", [Entry("Alice", "a", 4000)]));
		tierMessage.ModifyAsync(Arg.Any<IDiscordEmbed>()).ThrowsAsync(new InvalidOperationException("boom"));
		ArrangeHallOfFame(tierMessage);
		IDiscordMessage retried = CreateUpload(BotJoinedAt.AddDays(5), Constants.RETRY_REACTION);

		// Act.
		await _service.Handle(string.Empty, ReplaySource.OfFile(_attachmentMock), _masteryReplaysChannelMock, _guildMock, _memberMock, retried);

		// Assert.
		await _messageServiceMock.Received(1).SaySomethingWentWrong(_masteryReplaysChannelMock, _memberMock, "NLBE", "**De Hall Of Fame kon niet aangepast worden! Vraag een moderator om hulp of plaats de replay later opnieuw.**", MessageSeverity.Error);
	}

	[TestMethod]
	public async Task Handle_TellsTheMemberTheBotRetries_WhenTheHallOfFameCannotBeEditedTheFirstTime()
	{
		// Arrange.
		ArrangeReplay(CreateBattle("new", 5000));
		IDiscordMessage tierMessage = CreateTierMessage(8, 1, ("Tiger II", [Entry("Alice", "a", 4000)]));
		tierMessage.ModifyAsync(Arg.Any<IDiscordEmbed>()).ThrowsAsync(new InvalidOperationException("boom"));
		ArrangeHallOfFame(tierMessage);

		// Act.
		await HandleAsync();

		// Assert.
		await _messageServiceMock.Received(1).SaySomethingWentWrong(_masteryReplaysChannelMock, _memberMock, "NLBE", "**De Hall Of Fame kon niet aangepast worden! De bot probeert het later nog een keer.**", MessageSeverity.Error);
	}

	[TestMethod]
	public async Task ProcessUpload_ReturnsFalse_WhenTheMessageHasNoReplay()
	{
		// Arrange.
		IDiscordAttachment image = Substitute.For<IDiscordAttachment>();
		image.FileName.Returns("screenshot.png");
		_uploadMessageMock.Attachments.Returns([image]);

		// Act.
		bool processed = await _service.ProcessUpload(_guildMock, _masteryReplaysChannelMock, _uploadMessageMock, _memberMock);

		// Assert.
		Assert.IsFalse(processed);
		await _messageServiceMock.DidNotReceiveWithAnyArgs().ConfirmCommandExecuting(default!);
	}

	[TestMethod]
	public async Task ProcessUpload_ChecksTheReplayAndReacts_WhenTheMessageHasAReplay()
	{
		// Arrange.
		_attachmentMock.FileName.Returns("battle.WOTBREPLAY");
		_uploadMessageMock.Attachments.Returns([_attachmentMock]);
		ArrangeReplay(CreateBattle("new", 5000));
		ArrangeHallOfFame(CreateTierMessage(8, 1, ("Tiger II", [Entry("Alice", "a", 4000)])));

		// Act.
		bool processed = await _service.ProcessUpload(_guildMock, _masteryReplaysChannelMock, _uploadMessageMock, _memberMock);

		// Assert.
		Assert.IsTrue(processed);
		await _messageServiceMock.Received(1).ConfirmCommandExecuting(_uploadMessageMock);
		await _messageServiceMock.Received(1).CreateEmbed(_masteryReplaysChannelMock, Arg.Is<EmbedOptions>(e => e!.Description == HofResultText.Added(1) && e.IsForReplay), _uploadMessageMock);
		await _uploadMessageMock.Received().CreateReactionAsync(Arg.Any<IDiscordEmoji>());
	}

	#endregion

	#region Backup before a change

	[TestMethod]
	[DataRow("nlbe resethof")]
	[DataRow("nlbe migratehof")]
	[DataRow("nlbe removeplayerhof")]
	[DataRow("nlbe renameplayerhof")]
	[DataRow("nlbe updatehof")]
	[DataRow("nlbe restorehof")]
	public async Task Commands_SaveOneBackupOfEveryTierMessage_BeforeTheFirstChange(string command)
	{
		// Arrange.
		List<string> calls = [];
		ArrangeHallOfFameToChange(command, calls);
		HofBackup? backup = null;
		_backupStoreMock.SaveAsync(Arg.Any<HofBackup>()).Returns(call =>
		{
			backup = call.Arg<HofBackup>();
			calls.Add("backup");
			return true;
		});

		// Act.
		await ChangeHallOfFameAsync(command);

		// Assert.
		Assert.AreEqual("backup", calls[0]);
		Assert.AreEqual(1, calls.Count(call => call == "backup"));
		Assert.IsGreaterThan(1, calls.Count, "Nothing was changed.");
		Assert.AreEqual(command, backup!.Reason);
		string[] expectedTanks = ["Object 140", "Tiger II"];
		CollectionAssert.AreEqual(expectedTanks, backup.Messages.SelectMany(message => message.Fields).Select(field => field.Name).ToArray());
	}

	[TestMethod]
	[DataRow("nlbe resethof")]
	[DataRow("nlbe migratehof")]
	[DataRow("nlbe removeplayerhof")]
	[DataRow("nlbe renameplayerhof")]
	[DataRow("nlbe updatehof")]
	[DataRow("nlbe restorehof")]
	public async Task Commands_ChangeNothing_WhenTheBackupFails(string command)
	{
		// Arrange.
		List<string> calls = [];
		ArrangeHallOfFameToChange(command, calls);
		_backupStoreMock.SaveAsync(Arg.Any<HofBackup>()).Returns(false);

		// Act.
		Task Act()
		{
			return ChangeHallOfFameAsync(command);
		}

		// Assert.
		await Assert.ThrowsExactlyAsync<HofBackupFailedException>(Act);
		Assert.IsEmpty(calls);
	}

	[TestMethod]
	public async Task RemovePlayerAndRenamePlayer_MakeNoBackup_WhenThePlayerHasNoEntries()
	{
		// Arrange.
		ArrangeHallOfFame(CreateTierMessage(10, 1, ("Object 140", [Entry("Alice", "a", 4000)])));

		// Act.
		await _service.RemovePlayer(_hallOfFameChannelMock, "Bob");
		await _service.RenamePlayer(_hallOfFameChannelMock, "Bob", "Eve");

		// Assert.
		await _backupStoreMock.DidNotReceiveWithAnyArgs().SaveAsync(default!);
	}

	[TestMethod]
	public async Task CreateOrCleanHOFMessages_MakesNoBackup_WhenThereAreNoTierMessages()
	{
		// Arrange: an empty backup would become the latest one, and hide the one to put back.
		ArrangeHallOfFame();

		// Act.
		await _service.CreateOrCleanHOFMessages(_hallOfFameChannelMock);

		// Assert.
		await _backupStoreMock.DidNotReceiveWithAnyArgs().SaveAsync(default!);
	}

	/// <summary>
	/// Two tier messages that every command changes. Every change is added to <paramref name="calls"/>.
	/// </summary>
	private void ArrangeHallOfFameToChange(string command, List<string> calls)
	{
		ArrangeKnownTanks();
		IDiscordMessage tier10 = CreateTierMessage(10, 1, ("Object 140", [Entry("Alice", "a", 4000)]));
		IDiscordMessage tier8 = CreateTierMessage(8, 2, ("Tiger II", [Entry("Alice", "b", 3000)]));
		ArrangeHallOfFame(tier8, tier10);

		if (command == "nlbe migratehof")
		{
			SetAuthor(tier10, OtherBotUserId);
		}

		foreach (IDiscordMessage message in new[] { tier10, tier8 })
		{
			message.When(m => m.ModifyAsync(Arg.Any<IDiscordEmbed>())).Do(_ => calls.Add("edit"));
			message.When(m => m.DeleteAsync()).Do(_ => calls.Add("delete"));
		}

		_hallOfFameChannelMock.When(channel => channel.SendMessageAsync(Arg.Any<string>(), Arg.Any<IDiscordEmbed>())).Do(_ => calls.Add("post"));
	}

	private Task ChangeHallOfFameAsync(string command)
	{
		return command switch
		{
			"nlbe resethof" => _service.CreateOrCleanHOFMessages(_hallOfFameChannelMock),
			"nlbe migratehof" => _service.MigrateHOFMessages(_guildMock),
			"nlbe removeplayerhof" => _service.RemovePlayer(_hallOfFameChannelMock, "Alice"),
			"nlbe renameplayerhof" => _service.RenamePlayer(_hallOfFameChannelMock, "Alice", "Eve"),
			"nlbe updatehof" => _service.UpdateTanksAndTitles(_guildMock),
			_ => _service.RestoreBackup(_guildMock, new HofBackup(BotJoinedAt, "test", []))
		};
	}

	#endregion

	#region RestoreMissingEntries

	[TestMethod]
	public async Task UpdateTanksAndTitles_SavesABackup_AndThenRenamesTanksAndTitles()
	{
		// Arrange.
		ArrangeKnownTanks();
		IDiscordMessage tier10 = CreateTierMessage(OldTierTitle(10), 1, ("Object 140", [Entry("Alice", "a", 4000), Entry("Bob", "b", 3000)]), ("Unknown tank", [Entry("Carol", "c", 2000)]));
		IDiscordMessage tier8 = CreateTierMessage(8, 2, ("M26 Pershing", [Entry("Dave", "d", 1000)]));
		IDiscordMessage tier3 = CreateTierMessage(3, 3, ("Chi-Ha", [Entry("Erin", "e", 100)]));
		ArrangeHallOfFame(tier3, tier8, tier10);

		string oldTitle = OldTierTitle(10);

		// Act.
		HofUpdateResult result = await _service.UpdateTanksAndTitles(_guildMock);

		// Assert.
		Received.InOrder(() =>
		{
			_backupStoreMock.SaveAsync(Arg.Is<HofBackup>(backup => backup!.Messages.Count == 3 && backup.Messages[0].Title == oldTitle && backup.Messages[0].Fields[0].Name == "Object 140"));
			tier8.ModifyAsync(Arg.Any<IDiscordEmbed>()); // The lowest tier first.
			tier10.ModifyAsync(Arg.Any<IDiscordEmbed>());
		});
		List<Tuple<string, List<TankHof>>> tanks = ReadModifiedHallOfFame(tier10, 10);
		string[] expectedTanks = ["Obj. 140", "Unknown tank"];
		string[] expectedPlayers = ["Alice", "Bob"];
		CollectionAssert.AreEqual(expectedTanks, tanks.Select(tank => tank.Item1).ToArray());
		CollectionAssert.AreEqual(expectedPlayers, tanks[0].Item2.Select(entry => entry.Speler).ToArray());
		Assert.AreEqual("Tier X", GetModifiedEmbed(tier10).Title);
		Assert.AreEqual("Pershing", ReadModifiedHallOfFame(tier8, 8).Single().Item1);
		await tier3.DidNotReceive().ModifyAsync(Arg.Any<IDiscordEmbed>());
		Assert.AreEqual(HofUpdateProblem.None, result.Problem);
		Assert.AreEqual(2, result.Messages);
		Assert.AreEqual(1, result.Titles);
		HofTankRename[] expectedRenames = [new(10, "Object 140", "Obj. 140", false), new(8, "M26 Pershing", "Pershing", false)];
		CollectionAssert.AreEqual(expectedRenames, result.Renames);
	}

	[TestMethod]
	public async Task UpdateTanksAndTitles_KeepsTheTextOfAnEmptyTier_WhenOnlyTheTitleIsOld()
	{
		// Arrange.
		ArrangeKnownTanks();
		IDiscordMessage tierMessage = CreateTierMessage(OldTierTitle(9), 1);
		ArrangeHallOfFame(tierMessage);

		// Act.
		await _service.UpdateTanksAndTitles(_guildMock);

		// Assert.
		Assert.AreEqual("Tier IX", GetModifiedEmbed(tierMessage).Title);
		Assert.AreEqual("Nog geen replays aan deze tier toegevoegd.", GetModifiedEmbed(tierMessage).Description);
	}

	[TestMethod]
	public async Task UpdateTanksAndTitles_EditsNothingAndMakesNoBackup_InThePreview()
	{
		// Arrange.
		ArrangeKnownTanks();
		IDiscordMessage tierMessage = CreateTierMessage(OldTierTitle(10), 1, ("Object 140", [Entry("Alice", "a", 4000)]));
		ArrangeHallOfFame(tierMessage);

		// Act.
		HofUpdateResult result = await _service.UpdateTanksAndTitles(_guildMock, preview: true);

		// Assert.
		await tierMessage.DidNotReceive().ModifyAsync(Arg.Any<IDiscordEmbed>());
		await _backupStoreMock.DidNotReceiveWithAnyArgs().SaveAsync(default!);
		Assert.AreEqual(1, result.Messages);
	}

	[TestMethod]
	public async Task UpdateTanksAndTitles_MakesNoBackup_WhenEverythingIsCurrent()
	{
		// Arrange.
		ArrangeKnownTanks();
		ArrangeHallOfFame(CreateTierMessage(10, 1, ("Obj. 140", [Entry("Alice", "a", 4000)])));

		// Act.
		HofUpdateResult result = await _service.UpdateTanksAndTitles(_guildMock);

		// Assert.
		Assert.AreEqual(0, result.Messages);
		await _backupStoreMock.DidNotReceiveWithAnyArgs().SaveAsync(default!);
	}

	[TestMethod]
	public async Task UpdateTanksAndTitles_KeepsTheBestEntriesOfBoth_AndReportsTheRest_WhenTheTankIsListedUnderBothNames()
	{
		// Arrange.
		ArrangeKnownTanks();
		IDiscordMessage tierMessage = CreateTierMessage(10, 1,
			("Object 140", [Entry("Alice", "a", 4000), Entry("Bob", "b", 2000)]),
			("Obj. 140", [Entry("Carol", "c", 5000), Entry("Alice", "a", 4000), Entry("Dave", "d", 3000)]));
		ArrangeHallOfFame(tierMessage);

		// Act.
		HofUpdateResult result = await _service.UpdateTanksAndTitles(_guildMock);

		// Assert.
		Tuple<string, List<TankHof>> tank = ReadModifiedHallOfFame(tierMessage, 10).Single();
		string[] expectedPlayers = ["Carol", "Alice", "Dave"];
		Assert.AreEqual("Obj. 140", tank.Item1);
		CollectionAssert.AreEqual(expectedPlayers, tank.Item2.Select(entry => entry.Speler).ToArray());
		Assert.IsTrue(result.Renames.Single().IsMerged);
		Assert.AreEqual("Bob", result.DroppedEntries.Single().Speler);
	}

	[TestMethod]
	public async Task UpdateTanksAndTitles_KeepsTheOldName_WhenAnotherMessageOfTheTierHasTheCurrentName()
	{
		// Arrange.
		ArrangeKnownTanks();
		IDiscordMessage first = CreateTierMessage(10, 1, ("Object 140", [Entry("Alice", "a", 4000)]));
		IDiscordMessage second = CreateTierMessage(10, 2, ("Obj. 140", [Entry("Bob", "b", 5000)]));
		ArrangeHallOfFame(second, first);

		// Act.
		HofUpdateResult result = await _service.UpdateTanksAndTitles(_guildMock);

		// Assert.
		await first.DidNotReceive().ModifyAsync(Arg.Any<IDiscordEmbed>());
		Assert.AreEqual("Object 140", result.NotRenamed.Single().OldName);
	}

	[TestMethod]
	public async Task UpdateTanksAndTitles_ContinuesAndCountsOnlyWhatChanged_WhenMessagesFail()
	{
		// Arrange.
		ArrangeKnownTanks();
		IDiscordMessage unreadable = CreateTierMessage(9, 1, ("Some tank", ["no entry"]));
		IDiscordMessage notEditable = CreateTierMessage(8, 2, ("M26 Pershing", [Entry("Dave", "d", 1000)]));
		notEditable.ModifyAsync(Arg.Any<IDiscordEmbed>()).ThrowsAsync(new InvalidOperationException("boom"));
		IDiscordMessage tierMessage = CreateTierMessage(10, 3, ("Object 140", [Entry("Alice", "a", 4000)]));
		ArrangeHallOfFame(tierMessage, notEditable, unreadable);

		// Act.
		HofUpdateResult result = await _service.UpdateTanksAndTitles(_guildMock);

		// Assert.
		Assert.AreEqual("Obj. 140", ReadModifiedHallOfFame(tierMessage, 10).Single().Item1);
		Assert.AreEqual(1, result.Messages);
		Assert.AreEqual(2, result.Failed);
		Assert.AreEqual("Obj. 140", result.Renames.Single().NewName);
	}

	[TestMethod]
	[DataRow(HofUpdateProblem.ChannelMissing)]
	[DataRow(HofUpdateProblem.ForeignMessages)]
	[DataRow(HofUpdateProblem.TanksUnknown)]
	public async Task UpdateTanksAndTitles_ChangesNothing_WhenItCannotStart(object problemValue)
	{
		// Arrange.
		HofUpdateProblem problem = (HofUpdateProblem) problemValue;
		ArrangeKnownTanks();
		IDiscordMessage tierMessage = CreateTierMessage(OldTierTitle(10), 1, ("Object 140", [Entry("Alice", "a", 4000)]));
		ArrangeHallOfFame(tierMessage);

		if (problem == HofUpdateProblem.ChannelMissing)
		{
			_guildMock.GetChannel(HallOfFameChannelId).Returns((IDiscordChannel?) null);
		}
		else if (problem == HofUpdateProblem.ForeignMessages)
		{
			SetAuthor(tierMessage, 999);
		}
		else
		{
			// Without BlitzKit there are no other names.
			_vehiclesRepositoryMock.GetAllAsync().Returns(new Dictionary<string, WotbVehicle> { { "16897", new WotbVehicle { TankId = 16897, Name = "Object 140", Tier = 10 } } });
		}

		// Act.
		HofUpdateResult result = await _service.UpdateTanksAndTitles(_guildMock);

		// Assert.
		Assert.AreEqual(problem, result.Problem);
		await tierMessage.DidNotReceive().ModifyAsync(Arg.Any<IDiscordEmbed>());
		await _backupStoreMock.DidNotReceiveWithAnyArgs().SaveAsync(default!);
	}

	[TestMethod]
	public async Task RestoreBackup_PutsBackExactlyWhatTheUpdateChanged()
	{
		// Arrange.
		ArrangeKnownTanks();
		IDiscordMessage before = CreateTierMessage(OldTierTitle(10), 1, ("Object 140", [Entry("Alice", "a", 4000)]));
		IDiscordMessage untouched = CreateTierMessage(9, 2);
		ArrangeHallOfFame(untouched, before);
		HofBackup? backup = null;
		await _backupStoreMock.SaveAsync(Arg.Do<HofBackup>(saved => backup ??= saved));
		await _service.UpdateTanksAndTitles(_guildMock);
		IDiscordMessage after = CreateTierMessage(10, 1, ("Obj. 140", [Entry("Bob", "b", 5000), Entry("Alice", "a", 4000)]));
		ArrangeHallOfFame(untouched, after);

		// Act.
		HofBackupResult result = await _service.RestoreBackup(_guildMock, backup!);

		// Assert.
		IDiscordEmbed restored = GetModifiedEmbed(after);
		Assert.AreEqual(OldTierTitle(10), restored.Title);
		Assert.AreEqual("Object 140", restored.Fields.Single().Name);
		Assert.AreEqual(before.Embeds[0].Fields[0].Value, restored.Fields.Single().Value);
		await untouched.DidNotReceive().ModifyAsync(Arg.Any<IDiscordEmbed>());
		Assert.AreEqual(1, result.Messages);
		Assert.AreEqual("Bob", result.LostEntries.Single().Speler);
		await _backupStoreMock.Received(1).SaveAsync(Arg.Is<HofBackup>(saved => saved!.Reason == "nlbe restorehof" && saved.Messages[0].Fields[0].Name == "Obj. 140"));
	}

	[TestMethod]
	public async Task RestoreBackup_PostsMissingMessages_AndDeletesExtraOnes()
	{
		// Arrange.
		HofBackupMessage tier10 = new(1, "Tier X", string.Empty, [new HofBackupField("Obj. 140", "1. " + Entry("Alice", "a", 4000), false)]);
		HofBackupMessage tier9 = new(2, "Tier IX", "Nog geen replays aan deze tier toegevoegd.", []);
		IDiscordMessage first = CreateTierMessage(10, 1, ("Obj. 140", [Entry("Alice", "a", 4000)]));
		IDiscordMessage extra = CreateTierMessage(9, 2);

		// Act.
		ArrangeHallOfFame(first);
		await _service.RestoreBackup(_guildMock, new HofBackup(BotJoinedAt, "test", [tier10, tier9]));
		ArrangeHallOfFame(extra, first);
		await _service.RestoreBackup(_guildMock, new HofBackup(BotJoinedAt, "test", [tier10]));

		// Assert.
		await _hallOfFameChannelMock.Received(1).SendMessageAsync(Arg.Any<string>(), Arg.Is<IDiscordEmbed>(embed => embed!.Title == "Tier IX"));
		await extra.Received(1).DeleteAsync();
		await first.DidNotReceive().DeleteAsync();
		await first.DidNotReceive().ModifyAsync(Arg.Any<IDiscordEmbed>());
	}

	[TestMethod]
	public async Task RestoreBackup_CountsTheFailure_WhenAMessageCannotBeEdited()
	{
		// Arrange.
		IDiscordMessage tierMessage = CreateTierMessage(10, 1);
		tierMessage.ModifyAsync(Arg.Any<IDiscordEmbed>()).ThrowsAsync(new InvalidOperationException("boom"));
		ArrangeHallOfFame(tierMessage);

		// Act.
		HofBackupResult result = await _service.RestoreBackup(_guildMock, CreateBackupOfTier10());

		// Assert.
		Assert.AreEqual(0, result.Messages);
		Assert.AreEqual(1, result.Failed);
	}

	[TestMethod]
	[DataRow(HofUpdateProblem.ChannelMissing)]
	[DataRow(HofUpdateProblem.ForeignMessages)]
	public async Task RestoreBackup_ChangesNothing_WhenItCannotStart(object problemValue)
	{
		// Arrange.
		HofUpdateProblem problem = (HofUpdateProblem) problemValue;
		IDiscordMessage tierMessage = CreateTierMessage(10, 1);
		ArrangeHallOfFame(tierMessage);
		SetAuthor(tierMessage, problem == HofUpdateProblem.ForeignMessages ? 999UL : _options.Value.BotUserId);

		if (problem == HofUpdateProblem.ChannelMissing)
		{
			_guildMock.GetChannel(HallOfFameChannelId).Returns((IDiscordChannel?) null);
		}

		// Act.
		HofBackupResult result = await _service.RestoreBackup(_guildMock, CreateBackupOfTier10());

		// Assert.
		Assert.AreEqual(problem, result.Problem);
		await tierMessage.DidNotReceive().ModifyAsync(Arg.Any<IDiscordEmbed>());
	}

	[TestMethod]
	public async Task PreviewBackup_ChangesNothing_AndCountsWhatWouldChange()
	{
		// Arrange.
		HofBackup backup = CreateBackupOfTier10();
		_backupStoreMock.ReadRecentAsync().Returns([backup]);
		IDiscordMessage tierMessage = CreateTierMessage(10, 1);
		ArrangeHallOfFame(tierMessage);

		// Act.
		HofBackupResult result = await _service.PreviewBackup(_guildMock);

		// Assert.
		Assert.AreSame(backup, result.Backup);
		Assert.AreEqual(1, result.Messages);
		await tierMessage.DidNotReceive().ModifyAsync(Arg.Any<IDiscordEmbed>());
		await _backupStoreMock.DidNotReceiveWithAnyArgs().SaveAsync(default!);
	}

	[TestMethod]
	public async Task PreviewBackup_SaysThereIsNone_WithoutABackup()
	{
		// Arrange.
		_backupStoreMock.ReadRecentAsync().Returns([]);

		// Act.
		HofBackupResult result = await _service.PreviewBackup(_guildMock);

		// Assert.
		Assert.AreEqual(HofUpdateProblem.NoBackup, result.Problem);
	}

	[TestMethod]
	public async Task RestoreBackup_StillRestores_WhenTheCurrentEntriesCannotBeCompared()
	{
		// Arrange.
		IDiscordMessage tierMessage = CreateTierMessage(10, 1, ("Obj. 140", ["no entry"]));
		ArrangeHallOfFame(tierMessage);

		// Act.
		HofBackupResult result = await _service.RestoreBackup(_guildMock, CreateBackupOfTier10());

		// Assert.
		Assert.AreEqual(1, result.Messages);
		Assert.IsEmpty(result.LostEntries);
	}

	[TestMethod]
	public async Task BackUpWhenChanged_SavesABackup_OnlyWhenTheHallOfFameDiffersFromTheNewestOne()
	{
		// Arrange.
		List<HofBackup> saved = [];
		_backupStoreMock.SaveAsync(Arg.Do<HofBackup>(saved.Add)).Returns(true);
		_backupStoreMock.ReadRecentAsync().Returns(_ => [.. saved.AsEnumerable().Reverse()]);
		ArrangeHallOfFame(CreateTierMessage(10, 1, ("Obj. 140", [Entry("Alice", "a", 4000)])));

		// Act: twice the same, and then with a new score.
		await _service.BackUpWhenChanged(_guildMock);
		await _service.BackUpWhenChanged(_guildMock);
		ArrangeHallOfFame(CreateTierMessage(10, 1, ("Obj. 140", [Entry("Bob", "b", 5000), Entry("Alice", "a", 4000)])));
		await _service.BackUpWhenChanged(_guildMock);

		// Assert.
		Assert.HasCount(2, saved);
		Assert.AreEqual(HofBackup.DailyReason, saved[0].Reason);
	}

	[TestMethod]
	public async Task BackUpWhenChanged_SavesNothing_WhenTheChannelIsMissing()
	{
		// Arrange.
		_guildMock.GetChannel(HallOfFameChannelId).Returns((IDiscordChannel?) null);

		// Act.
		await _service.BackUpWhenChanged(_guildMock);

		// Assert.
		await _backupStoreMock.DidNotReceiveWithAnyArgs().SaveAsync(default!);
	}

	[TestMethod]
	[DataRow(0, 2, DisplayName = "Without a number: the newest backup that differs, not the daily one of after the mistake")]
	[DataRow(1, 1)]
	[DataRow(3, 3)]
	public async Task PreviewBackup_ChoosesTheBackup(int number, int expected)
	{
		// Arrange.
		IDiscordMessage tierMessage = CreateTierMessage(10, 1);
		ArrangeHallOfFame(tierMessage);
		HofBackup same = new(BotJoinedAt.AddDays(3), HofBackup.DailyReason, [new HofBackupMessage(1, "Tier X", tierMessage.Embeds[0].Description, [])]);
		List<HofBackup> backups = [same, CreateBackupOfTier10(), CreateBackupOfTier10()];
		_backupStoreMock.ReadRecentAsync().Returns(backups);

		// Act.
		HofBackupResult result = await _service.PreviewBackup(_guildMock, number);

		// Assert.
		Assert.AreSame(backups[expected - 1], result.Backup);
		Assert.HasCount(3, result.RecentBackups);
	}

	[TestMethod]
	[DataRow(-1)]
	[DataRow(2)]
	public async Task PreviewBackup_SaysTheNumberIsUnknown_WhenThereIsNoSuchBackup(int number)
	{
		// Arrange.
		_backupStoreMock.ReadRecentAsync().Returns([CreateBackupOfTier10()]);

		// Act.
		HofBackupResult result = await _service.PreviewBackup(_guildMock, number);

		// Assert.
		Assert.AreEqual(HofUpdateProblem.UnknownBackup, result.Problem);
	}

	private static HofBackup CreateBackupOfTier10()
	{
		return new HofBackup(BotJoinedAt, "nlbe updatehof", [new HofBackupMessage(1, "Tier X", string.Empty, [new HofBackupField("Obj. 140", "1. " + Entry("Alice", "a", 4000), false)])]);
	}

	[TestMethod]
	public async Task RestoreMissingEntries_ReturnsNull_WhenTheMasteryReplaysChannelIsMissing()
	{
		// Arrange.
		_guildMock.GetChannel(MasteryReplaysChannelId).Returns((IDiscordChannel?) null);
		ArrangeBotMember();

		// Act.
		HofRestoreResult? result = await _service.RestoreMissingEntries(_guildMock);

		// Assert.
		Assert.IsNull(result);
	}

	[TestMethod]
	public async Task RestoreMissingEntries_ReturnsNull_WhenTheBotsMemberIsMissing()
	{
		// Arrange.
		_guildMock.CurrentMember.Returns((IDiscordMember?) null);

		// Act.
		HofRestoreResult? result = await _service.RestoreMissingEntries(_guildMock);

		// Assert.
		Assert.IsNull(result);
		await _masteryReplaysChannelMock.DidNotReceiveWithAnyArgs().GetMessagesAsync(default);
	}

	[TestMethod]
	public async Task RestoreMissingEntries_AddsResultsWithAPosition_ThatAreNotInTheHallOfFame()
	{
		// Arrange.
		ArrangeBotMember();
		IDiscordMessage tierMessage = CreateTierMessage(8, 1, ("Tiger II", [Entry("Alice", "a", 4000)]));
		ArrangeHallOfFame(tierMessage);
		ArrangeMasteryReplays(CreateResult(ResultDescription("r1", 5000, 1), BotJoinedAt.AddDays(1)));

		// Act.
		HofRestoreResult? result = await _service.RestoreMissingEntries(_guildMock);

		// Assert.
		Assert.IsNotNull(result);
		Assert.AreEqual(1, result.Restored);
		List<TankHof> entries = ReadModifiedHallOfFame(tierMessage, 8).Single().Item2;
		CollectionAssert.AreEqual(CarolAlice, entries.Select(entry => entry.Speler).ToArray());
		Assert.AreEqual(ReplayBaseUrl + "r1", entries[0].Link);
		Assert.AreEqual(5000, entries[0].Damage);

		// An earlier result keeps its place without looking at the battle again, so also without a mastery badge.
		await _replayServiceMock.DidNotReceiveWithAnyArgs().GetReplayInfo(default!, default!, default!);
	}

	[TestMethod]
	public async Task RestoreMissingEntries_ReadsARomanTier()
	{
		// Arrange.
		ArrangeBotMember();
		IDiscordMessage tierMessage = CreateTierMessage(8, 1);
		ArrangeHallOfFame(tierMessage);
		ArrangeMasteryReplays(CreateResult(ResultDescription("r1", 5000, 1).Replace("Tier: :eight:", "Tier: VIII"), BotJoinedAt.AddDays(1)));

		// Act.
		HofRestoreResult? result = await _service.RestoreMissingEntries(_guildMock);

		// Assert.
		Assert.AreEqual(1, result!.Restored);
	}

	[TestMethod]
	public async Task RestoreMissingEntries_ReadsTheTierEmoji_OfTheReleasedFormat()
	{
		// Arrange.
		ArrangeBotMember();
		IDiscordMessage tierMessage = CreateTierMessage(8, 1);
		ArrangeHallOfFame(tierMessage);
		string tierAsUnicode = _discordMessageUtils.GetDiscordEmoji(":eight:")!.ToString();
		ArrangeMasteryReplays(CreateResult(ResultDescription("r1", 5000, 1).Replace("Tier: :eight:", "Tier: " + tierAsUnicode), BotJoinedAt.AddDays(1)));

		// Act.
		HofRestoreResult? result = await _service.RestoreMissingEntries(_guildMock);

		// Assert.
		Assert.AreEqual(1, result!.Restored);
		Assert.AreEqual("Tiger II", ReadModifiedHallOfFame(tierMessage, 8).Single().Item1);
	}

	[TestMethod]
	public async Task RestoreMissingEntries_SkipsResults_ThatAreAlreadyInTheHallOfFame()
	{
		// Arrange.
		ArrangeBotMember();
		IDiscordMessage tierMessage = CreateTierMessage(8, 1, ("Tiger II", [Entry("Carol", "r1", 5000)]));
		ArrangeHallOfFame(tierMessage);
		ArrangeMasteryReplays(CreateResult(ResultDescription("r1", 5000, 1), BotJoinedAt.AddDays(1)));

		// Act.
		HofRestoreResult? result = await _service.RestoreMissingEntries(_guildMock);

		// Assert.
		Assert.AreEqual(1, result!.AlreadyPresent);
		Assert.AreEqual(0, result.Restored);
		await tierMessage.DidNotReceive().ModifyAsync(Arg.Any<IDiscordEmbed>());
	}

	[TestMethod]
	[DataRow("Tiger II", DisplayName = "The Hall of Fame has the old name too")]
	[DataRow("Tiger 2", DisplayName = "The Hall of Fame has the new name")]
	public async Task RestoreMissingEntries_AddsToTheSameTank_WhenTheResultHasItsOldName(string nameInHallOfFame)
	{
		// Arrange.
		ArrangeBotMember();
		IDiscordMessage tierMessage = CreateTierMessage(8, 1, (nameInHallOfFame, [Entry("Alice", "a", 4000)]));
		ArrangeHallOfFame(tierMessage);
		ArrangeMasteryReplays(CreateResult(ResultDescription("r1", 5000, 1), BotJoinedAt.AddDays(1)));
		_vehiclesRepositoryMock.GetAllAsync().Returns(new Dictionary<string, WotbVehicle>
		{
			{ "1", new WotbVehicle { TankId = 1, Name = "Tiger 2", Tier = 8, Aliases = ["Tiger II"] } }
		});

		// Act.
		await _service.RestoreMissingEntries(_guildMock);

		// Assert.
		Tuple<string, List<TankHof>> tank = ReadModifiedHallOfFame(tierMessage, 8).Single();
		Assert.AreEqual(nameInHallOfFame, tank.Item1);
		CollectionAssert.AreEqual(CarolAlice, tank.Item2.Select(entry => entry.Speler).ToArray());
	}

	[TestMethod]
	public async Task RestoreMissingEntries_UsesTheNameOfTheResultAndLogsWarning_WhenTheTanksCannotBeLoaded()
	{
		// Arrange.
		ArrangeBotMember();
		IDiscordMessage tierMessage = CreateTierMessage(8, 1, ("Tiger II", [Entry("Alice", "a", 4000)]));
		ArrangeHallOfFame(tierMessage);
		ArrangeMasteryReplays(CreateResult(ResultDescription("r1", 5000, 1), BotJoinedAt.AddDays(1)));
		_vehiclesRepositoryMock.GetAllAsync().ThrowsAsync(new HttpRequestException("Unavailable"));

		// Act.
		HofRestoreResult? result = await _service.RestoreMissingEntries(_guildMock);

		// Assert.
		Assert.AreEqual(1, result!.Restored);
		Assert.AreEqual("Tiger II", ReadModifiedHallOfFame(tierMessage, 8).Single().Item1);
		_loggerMock.Received(1).Log(LogLevel.Warning, Arg.Any<EventId>(), Arg.Is<object>(o => o!.ToString()!.Contains("list of tanks could not be loaded")), Arg.Any<HttpRequestException>(), Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task RestoreMissingEntries_DoesNotRestore_WhenTheResultNoLongerBeatsTheLowestEntry()
	{
		// Arrange.
		ArrangeBotMember();
		IDiscordMessage tierMessage = CreateTierMessage(8, 1, ("Tiger II", [Entry("Alice", "a", 6000), Entry("Bob", "b", 5500), Entry("Dave", "d", 5000)]));
		ArrangeHallOfFame(tierMessage);
		ArrangeMasteryReplays(CreateResult(ResultDescription("r1", 5000, 3), BotJoinedAt.AddDays(1)));

		// Act.
		HofRestoreResult? result = await _service.RestoreMissingEntries(_guildMock);

		// Assert.
		Assert.AreEqual(1, result!.NotGoodEnough);
		await tierMessage.DidNotReceive().ModifyAsync(Arg.Any<IDiscordEmbed>());
	}

	[TestMethod]
	public async Task RestoreMissingEntries_ReplacesTheLowestEntry_WhenTheResultBeatsIt()
	{
		// Arrange.
		ArrangeBotMember();
		IDiscordMessage tierMessage = CreateTierMessage(8, 1, ("Tiger II", [Entry("Alice", "a", 6000), Entry("Bob", "b", 5500), Entry("Dave", "d", 5000)]));
		ArrangeHallOfFame(tierMessage);
		ArrangeMasteryReplays(CreateResult(ResultDescription("r1", 5800, 2), BotJoinedAt.AddDays(1)));

		// Act.
		HofRestoreResult? result = await _service.RestoreMissingEntries(_guildMock);

		// Assert.
		Assert.AreEqual(1, result!.Restored);
		CollectionAssert.AreEqual(AliceCarolBob, ReadModifiedHallOfFame(tierMessage, 8).Single().Item2.Select(entry => entry.Speler).ToArray());
	}

	[TestMethod]
	public async Task RestoreMissingEntries_CountsAFailure_WhenTheResultCannotBeRead()
	{
		// Arrange.
		ArrangeBotMember();
		ArrangeMasteryReplays(CreateResult(ResultDescription("r1", 5000, 1).Replace("Tank: **Tiger II**", string.Empty), BotJoinedAt.AddDays(1)));

		// Act.
		HofRestoreResult? result = await _service.RestoreMissingEntries(_guildMock);

		// Assert.
		Assert.AreEqual(1, result!.Failed);
		AssertHallOfFameUnchanged();
		_loggerMock.Received(1).Log(LogLevel.Warning, Arg.Any<EventId>(), Arg.Is<object>(v => v.ToString()!.Contains("could not be read")), null, Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task RestoreMissingEntries_CountsAFailure_WhenTheTierMessagesAreNotOwn()
	{
		// Arrange.
		ArrangeBotMember();
		IDiscordMessage tierMessage = CreateTierMessage(8, 1);
		SetAuthor(tierMessage, OtherBotUserId);
		ArrangeHallOfFame(tierMessage);
		ArrangeMasteryReplays(CreateResult(ResultDescription("r1", 5000, 1), BotJoinedAt.AddDays(1)));

		// Act.
		HofRestoreResult? result = await _service.RestoreMissingEntries(_guildMock);

		// Assert.
		Assert.AreEqual(1, result!.Failed);
		Assert.AreEqual(0, result.Restored);
	}

	[TestMethod]
	public async Task RestoreMissingEntries_IgnoresResults_OfOtherBotsOrFromBeforeTheBotJoined()
	{
		// Arrange.
		ArrangeBotMember();
		IDiscordMessage otherBotResult = CreateResult(ResultDescription("r1", 5000, 1), BotJoinedAt.AddDays(1), OtherBotUserId);
		otherBotResult.Author.IsBot.Returns(true);
		IDiscordMessage olderResult = CreateResult(ResultDescription("r2", 5000, 1), BotJoinedAt.AddDays(-1));
		IDiscordMessage resultWithoutPosition = CreateResult(ResultDescription("r3", 5000, 1).Replace("Positie in HOF: **1**", string.Empty), BotJoinedAt.AddDays(2));
		ArrangeMasteryReplays(resultWithoutPosition, otherBotResult, olderResult);

		// Act.
		HofRestoreResult? result = await _service.RestoreMissingEntries(_guildMock);

		// Assert.
		Assert.AreEqual(0, result!.Restored + result.Failed + result.UploadsProcessed);
		AssertHallOfFameUnchanged();
	}

	[TestMethod]
	public async Task RestoreMissingEntries_ReadsTheHistoryInPages_BackToWhenTheBotJoined()
	{
		// Arrange.
		ArrangeBotMember();
		IDiscordMessage tierMessage = CreateTierMessage(8, 1);
		ArrangeHallOfFame(tierMessage);

		IDiscordMessage[] firstPage = [.. Enumerable.Range(0, 100).Select(i => CreateResult("Chat", BotJoinedAt.AddDays(10).AddMinutes(-i), id: 1000UL - (ulong) i))];
		_masteryReplaysChannelMock.GetMessagesAsync(100).Returns(firstPage);
		IDiscordMessage result = CreateResult(ResultDescription("r1", 5000, 1), BotJoinedAt.AddDays(1));
		IDiscordMessage beforeJoining = CreateResult(ResultDescription("r2", 6000, 1), BotJoinedAt.AddDays(-1));
		_masteryReplaysChannelMock.GetMessagesBeforeAsync(901, 100).Returns([result, beforeJoining]);

		// Act.
		HofRestoreResult? restored = await _service.RestoreMissingEntries(_guildMock);

		// Assert.
		Assert.AreEqual(1, restored!.Restored);
		await _masteryReplaysChannelMock.Received(1).GetMessagesBeforeAsync(901, 100);
		Assert.AreEqual(ReplayBaseUrl + "r1", ReadModifiedHallOfFame(tierMessage, 8).Single().Item2.Single().Link);
	}

	[TestMethod]
	public async Task RestoreMissingEntries_ContinuesWithTheNextMessage_WhenAMessageFails()
	{
		// Arrange.
		ArrangeBotMember();
		IDiscordMessage tierMessage = CreateTierMessage(8, 1);
		ArrangeHallOfFame(tierMessage);
		InvalidOperationException exception = new("boom");
		IDiscordMessage broken = CreateResult("Chat", BotJoinedAt.AddDays(1));
		broken.Embeds.Returns(_ => throw exception);
		ArrangeMasteryReplays(CreateResult(ResultDescription("r1", 5000, 1), BotJoinedAt.AddDays(2)), broken);

		// Act.
		HofRestoreResult? result = await _service.RestoreMissingEntries(_guildMock);

		// Assert.
		Assert.AreEqual(1, result!.Failed);
		Assert.AreEqual(1, result.Restored);
		_loggerMock.Received(1).Log(LogLevel.Error, Arg.Any<EventId>(), Arg.Any<object>(), exception, Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task RestoreMissingEntries_ChangesNothing_InAPreview()
	{
		// Arrange.
		ArrangeBotMember();
		ArrangeUploader(NlbeRoleId);
		// In a preview the tier messages may still be of the old bot: the migration reposts them first.
		IDiscordMessage tierMessage = CreateTierMessage(8, 1, ("Tiger II", [Entry("Alice", "a", 4000)]));
		SetAuthor(tierMessage, OtherBotUserId);
		ArrangeHallOfFame(tierMessage);
		IDiscordMessage upload = CreateUpload(BotJoinedAt.AddDays(2));
		ArrangeMasteryReplays(upload, CreateResult(ResultDescription("r1", 5000, 1), BotJoinedAt.AddDays(1)));

		// Act.
		HofRestoreResult? result = await _service.RestoreMissingEntries(_guildMock, preview: true);

		// Assert.
		Assert.AreEqual(1, result!.Restored);
		HofRestoredEntry restored = result.RestoredEntries.Single();
		Assert.AreEqual("Carol", restored.Entry.Speler);
		Assert.AreEqual(1, restored.Position);
		Assert.AreEqual(1, result.UploadsProcessed);
		Assert.AreEqual("battle.wotbreplay", result.MissedUploads.Single().FileName);
		Assert.AreEqual("[NLBE] Player_One", result.MissedUploads.Single().PlayerName);
		await tierMessage.DidNotReceiveWithAnyArgs().ModifyAsync(default!);
		await _hallOfFameChannelMock.DidNotReceiveWithAnyArgs().SendMessageAsync(default!, default!);
		await _replayServiceMock.DidNotReceiveWithAnyArgs().GetReplayInfo(default!, default!, default!);
		await _messageServiceMock.DidNotReceiveWithAnyArgs().ConfirmCommandExecuting(default!);
	}

	[TestMethod]
	public async Task RestoreMissingEntries_CountsAnEntryForANewTierMessage_InAPreview()
	{
		// Arrange.
		ArrangeBotMember();
		ArrangeHallOfFame();
		ArrangeMasteryReplays(CreateResult(ResultDescription("r1", 5000, 1), BotJoinedAt.AddDays(1)));

		// Act.
		HofRestoreResult? result = await _service.RestoreMissingEntries(_guildMock, preview: true);

		// Assert.
		Assert.AreEqual(1, result!.Restored);
		await _hallOfFameChannelMock.DidNotReceiveWithAnyArgs().SendMessageAsync(default!, default!);
	}

	[TestMethod]
	public async Task RestoreMissingEntries_ReadsTheHallOfFameOnce_ForSeveralResults()
	{
		// Arrange.
		ArrangeBotMember();
		IDiscordMessage tierMessage = CreateTierMessage(8, 1, ("Tiger II", [Entry("Alice", "a", 4000)]));
		ArrangeHallOfFame(tierMessage);
		ArrangeMasteryReplays(
			CreateResult(ResultDescription("r2", 4500, 2), BotJoinedAt.AddDays(2), id: 2),
			CreateResult(ResultDescription("r1", 5000, 1), BotJoinedAt.AddDays(1), id: 1));

		// Act.
		HofRestoreResult? result = await _service.RestoreMissingEntries(_guildMock);

		// Assert.
		Assert.AreEqual(2, result!.Restored);
		await _hallOfFameChannelMock.Received(1).GetMessagesAsync(100);
		await tierMessage.Received(2).ModifyAsync(Arg.Any<IDiscordEmbed>());
		List<TankHof> entries = ReadModifiedHallOfFame(tierMessage, 8).Single().Item2;
		CollectionAssert.AreEqual(DamageDescending, entries.Select(entry => entry.Damage).ToArray());
	}

	[TestMethod]
	[DataRow(NlbeRoleId)]
	[DataRow(Nlbe2RoleId)]
	public async Task RestoreMissingEntries_ChecksUploadsTheBotNeverFinished(ulong roleId)
	{
		// Arrange.
		ArrangeBotMember();
		ArrangeUploader(roleId);
		IDiscordMessage upload = CreateUpload(BotJoinedAt.AddDays(1), Constants.IN_PROGRESS_REACTION);
		ArrangeMasteryReplays(upload);
		ArrangeReplay(CreateBattle("u1", 5000));
		ArrangeHallOfFame(CreateTierMessage(8, 1));

		// Act.
		HofRestoreResult? result = await _service.RestoreMissingEntries(_guildMock);

		// Assert.
		Assert.AreEqual(1, result!.UploadsProcessed);
		await _messageServiceMock.Received(1).ConfirmCommandExecuting(upload);
		await _messageServiceMock.Received(1).CreateEmbed(_masteryReplaysChannelMock, Arg.Is<EmbedOptions>(e => e!.Description == HofResultText.Added(1) && e.IsForReplay), upload);
		await _replayServiceMock.Received(1).GetReplayInfo(Arg.Any<string>(), ReplaySource.OfFile(_attachmentMock), Arg.Any<IDiscordMember>());
	}

	[TestMethod]
	[DataRow(":thumbsup:")]
	[DataRow(":thumbsdown:")]
	[DataRow(Constants.ERROR_REACTION)]
	public async Task RestoreMissingEntries_SkipsUploads_TheBotFinished(string reaction)
	{
		// Arrange.
		ArrangeBotMember();
		ArrangeUploader(NlbeRoleId);
		ArrangeMasteryReplays(CreateUpload(BotJoinedAt.AddDays(1), reaction));

		// Act.
		HofRestoreResult? result = await _service.RestoreMissingEntries(_guildMock);

		// Assert.
		Assert.AreEqual(0, result!.UploadsProcessed + result.UploadsSkipped);
		await _replayServiceMock.DidNotReceiveWithAnyArgs().GetReplayInfo(default!, default!, default!);
	}

	[TestMethod]
	[DataRow(true)]
	[DataRow(false)]
	public async Task RestoreMissingEntries_SkipsMissedUploads_OfAuthorsWhoAreNoLongerNlbeMembers(bool isStillOnTheServer)
	{
		// Arrange.
		ArrangeBotMember();

		if (isStillOnTheServer)
		{
			ArrangeUploader(999);
		}
		else
		{
			_guildMock.GetMemberAsync(UploaderId).Returns((IDiscordMember?) null);
		}

		ArrangeMasteryReplays(CreateUpload(BotJoinedAt.AddDays(1)));

		// Act.
		HofRestoreResult? result = await _service.RestoreMissingEntries(_guildMock);

		// Assert.
		Assert.AreEqual(1, result!.UploadsSkipped);
		Assert.AreEqual(0, result.UploadsProcessed);
		await _replayServiceMock.DidNotReceiveWithAnyArgs().GetReplayInfo(default!, default!, default!);
	}

	#endregion

	#region ProcessMissedUploads

	[TestMethod]
	public async Task ProcessMissedUploads_ChecksTheUploadsTheBotNeverFinished_BeforeTheCheckStarted()
	{
		// Arrange.
		ArrangeUploader(NlbeRoleId);
		DateTimeOffset started = BotJoinedAt.AddDays(10);
		IDiscordMessage missed = CreateUpload(BotJoinedAt.AddDays(5));
		IDiscordMessage handledLive = CreateUpload(started.AddSeconds(1));
		IDiscordMessage finished = CreateUpload(BotJoinedAt.AddDays(6), ":thumbsup:");
		IDiscordMessage tooOld = CreateUpload(BotJoinedAt.AddDays(1));
		ArrangeMasteryReplays(handledLive, finished, missed, tooOld);
		ArrangeReplay(CreateBattle("u1", 5000));
		ArrangeHallOfFame(CreateTierMessage(8, 1));

		// Act.
		HofRestoreResult? result = await _service.ProcessMissedUploads(_guildMock, BotJoinedAt.AddDays(2), started);

		// Assert.
		Assert.AreEqual(1, result!.UploadsProcessed);
		await _messageServiceMock.Received(1).ConfirmCommandExecuting(missed);
		await _messageServiceMock.Received(1).ConfirmCommandExecuting(Arg.Any<IDiscordMessage>());
	}

	[TestMethod]
	public async Task ProcessMissedUploads_ChecksUploadsMarkedToBeCheckedAgain()
	{
		// Arrange.
		ArrangeUploader(NlbeRoleId);
		IDiscordMessage retry = CreateUpload(BotJoinedAt.AddDays(5), Constants.RETRY_REACTION);
		IDiscordMessage failed = CreateUpload(BotJoinedAt.AddDays(6), Constants.ERROR_REACTION);
		ArrangeMasteryReplays(retry, failed);
		ArrangeReplay(CreateBattle("u1", 5000));
		ArrangeHallOfFame(CreateTierMessage(8, 1));

		// Act.
		HofRestoreResult? result = await _service.ProcessMissedUploads(_guildMock, BotJoinedAt.AddDays(2), BotJoinedAt.AddDays(10));

		// Assert.
		Assert.AreEqual(1, result!.UploadsProcessed);
		await _messageServiceMock.Received(1).ConfirmCommandExecuting(retry);
		await _messageServiceMock.DidNotReceive().ConfirmCommandExecuting(failed);
	}

	[TestMethod]
	public async Task ProcessMissedUploads_ChecksNothing_WhenTheHallOfFameIsNotMigrated()
	{
		// Arrange.
		IDiscordMessage tierMessage = CreateTierMessage(8, 1);
		SetAuthor(tierMessage, OtherBotUserId);
		ArrangeHallOfFame(tierMessage);
		ArrangeMasteryReplays(CreateUpload(BotJoinedAt.AddDays(5)));

		// Act.
		HofRestoreResult? result = await _service.ProcessMissedUploads(_guildMock, BotJoinedAt, BotJoinedAt.AddDays(10));

		// Assert.
		Assert.IsNull(result);
		await _masteryReplaysChannelMock.DidNotReceiveWithAnyArgs().GetMessagesAsync(default);
		_loggerMock.Received(1).Log(
			LogLevel.Error,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o.ToString()!.Contains("Run nlbe migratehof first")),
			null,
			Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	[DataRow(true)]
	[DataRow(false)]
	public async Task ProcessMissedUploads_ChecksNothing_WhenAChannelIsMissing(bool masteryReplaysIsMissing)
	{
		// Arrange.
		ulong missingChannelId = masteryReplaysIsMissing ? _options.Value.ChannelIds.MasteryReplays : HallOfFameChannelId;
		_guildMock.GetChannel(missingChannelId).Returns((IDiscordChannel?) null);

		// Act.
		HofRestoreResult? result = await _service.ProcessMissedUploads(_guildMock, BotJoinedAt, BotJoinedAt.AddDays(10));

		// Assert.
		Assert.IsNull(result);
		await _masteryReplaysChannelMock.DidNotReceiveWithAnyArgs().GetMessagesAsync(default);
	}

	[TestMethod]
	public async Task ProcessMissedUploads_ContinuesWithTheNextUpload_WhenOneFails()
	{
		// Arrange.
		ArrangeUploader(NlbeRoleId);
		IDiscordMessage failing = CreateUpload(BotJoinedAt.AddDays(5));
		IDiscordMessage next = CreateUpload(BotJoinedAt.AddDays(6));
		ArrangeMasteryReplays(next, failing);
		_messageServiceMock.ConfirmCommandExecuting(failing).Returns(Task.FromException(new InvalidOperationException("boom")));
		ArrangeReplay(CreateBattle("u1", 5000));
		ArrangeHallOfFame(CreateTierMessage(8, 1));

		// Act.
		HofRestoreResult? result = await _service.ProcessMissedUploads(_guildMock, BotJoinedAt, BotJoinedAt.AddDays(10));

		// Assert.
		Assert.AreEqual(1, result!.Failed);
		await _messageServiceMock.Received(1).ConfirmCommandExecuting(next);
	}

	[TestMethod]
	public async Task ProcessUpload_DoesNotCheckTheUploadAgain_WhileItIsBeingChecked()
	{
		// Arrange.
		IDiscordMember uploader = ArrangeUploader(NlbeRoleId);
		IDiscordMessage upload = CreateUpload(BotJoinedAt.AddDays(1));
		TaskCompletionSource confirmed = new();
		_messageServiceMock.ConfirmCommandExecuting(upload).Returns(confirmed.Task);
		Task first = _service.ProcessUpload(_guildMock, _masteryReplaysChannelMock, upload, uploader);

		// Act.
		bool result = await _service.ProcessUpload(_guildMock, _masteryReplaysChannelMock, upload, uploader);
		confirmed.SetResult();
		await first;

		// Assert.
		Assert.IsTrue(result);
		await _messageServiceMock.Received(1).ConfirmCommandExecuting(upload);
	}

	#endregion

	#region Helpers

	private void ArrangeKnownTanks()
	{
		_vehiclesRepositoryMock.GetAllAsync().Returns(new Dictionary<string, WotbVehicle>
		{
			{ "16897", new WotbVehicle { TankId = 16897, Name = "Obj. 140", Tier = 10, Aliases = ["Object 140"] } },
			{ "5921", new WotbVehicle { TankId = 5921, Name = "Pershing", Tier = 8, Aliases = ["M26 Pershing"] } },
			{ "2145", new WotbVehicle { TankId = 2145, Name = "Type 97 Chi-Ha", Tier = 3, Aliases = ["Chi-Ha"] } },
			{ "4401", new WotbVehicle { TankId = 4401, Name = "Type 2597 Chi-Ha", Tier = 3, Aliases = ["Chi-Ha"] } }
		});
	}

	private void VerifyRenameLogged(LogLevel level, string text)
	{
		_loggerMock.Received(1).Log(level, Arg.Any<EventId>(), Arg.Is<object>(o => o!.ToString()!.Contains(text)), Arg.Any<Exception?>(), Arg.Any<Func<object, Exception?, string>>());
	}

	private void ArrangeBotMember()
	{
		IDiscordMember bot = Substitute.For<IDiscordMember>();
		bot.JoinedAt.Returns(BotJoinedAt);
		_guildMock.CurrentMember.Returns(bot);
	}

	/// <param name="messagesNewestFirst">The messages in the order Discord returns them: newest first.</param>
	private void ArrangeMasteryReplays(params IDiscordMessage[] messagesNewestFirst)
	{
		_masteryReplaysChannelMock.GetMessagesAsync(100).Returns(messagesNewestFirst);
	}

	private IDiscordMember ArrangeUploader(ulong roleId)
	{
		IDiscordRole role = Substitute.For<IDiscordRole>();
		role.Id.Returns(roleId);
		IDiscordMember uploader = Substitute.For<IDiscordMember>();
		uploader.Username.Returns("uploader");
		uploader.DisplayName.Returns("[NLBE] Player_One");
		uploader.Roles.Returns([role]);
		_guildMock.GetMemberAsync(UploaderId).Returns(uploader);
		return uploader;
	}

	/// <summary>
	/// A replay result in the format of the released bot.
	/// </summary>
	private static string ResultDescription(string replayId, int damage, int position)
	{
		return $"Link: [Tiger II, train]({ReplayBaseUrl}{replayId})\n" +
			   "Speler: **Carol**\n" +
			   "Clan: **NLBE**\n" +
			   "Tank: **Tiger II**\n" +
			   "Tier: :eight:\n" +
			   $"Damage: **{damage}**\n" +
			   $"Positie in HOF: **{position}**";
	}

	private IDiscordMessage CreateResult(string description, DateTimeOffset posted, ulong authorId = 0, ulong id = 1)
	{
		IDiscordMessage message = Substitute.For<IDiscordMessage>();
		message.Id.Returns(id);
		SetAuthor(message, authorId == 0 ? _options.Value.BotUserId : authorId);
		message.CreationTimestamp.Returns(posted);
		message.Embeds.Returns([CreateEmbed("Resultaat", description)]);
		message.Attachments.Returns([]);
		message.Reactions.Returns([]);
		return message;
	}

	private IDiscordMessage CreateUpload(DateTimeOffset posted, params string[] reactions)
	{
		IDiscordMessage message = Substitute.For<IDiscordMessage>();
		SetAuthor(message, UploaderId);
		message.CreationTimestamp.Returns(posted);
		message.Embeds.Returns([]);
		_attachmentMock.FileName.Returns("battle.wotbreplay");
		message.Attachments.Returns([_attachmentMock]);
		// Built first: a substitute must not be configured while another one's Returns is being set up.
		List<IDiscordReaction> messageReactions = [];

		foreach (string name in reactions)
		{
			IDiscordEmoji emoji = _discordMessageUtils.GetDiscordEmoji(name)!;
			IDiscordReaction reaction = Substitute.For<IDiscordReaction>();
			reaction.Emoji.Returns(emoji);
			messageReactions.Add(reaction);
		}

		message.Reactions.Returns(messageReactions);
		return message;
	}

	private Task<Tuple<string, IDiscordMessage?>> HandleAsync()
	{
		return _service.Handle(string.Empty, ReplaySource.OfFile(_attachmentMock), _masteryReplaysChannelMock, _guildMock, _memberMock, _uploadMessageMock);
	}

	private static IDiscordChannel CreateChannel(ulong id)
	{
		IDiscordChannel channel = Substitute.For<IDiscordChannel>();
		channel.Id.Returns(id);
		IDiscordMessage lastMessage = Substitute.For<IDiscordMessage>();
		channel.GetMessagesAsync(1).Returns([lastMessage]);
		return channel;
	}

	private static WotInspectorBattle CreateBattle(string id, int damage, string player = "Bob")
	{
		WotInspectorBattle battle = new()
		{
			Id = id,
			DetailsUrl = ReplayBaseUrl + id,
			PlayerName = player,
			DamageMade = damage,
			VehicleDescr = VehicleId,
			BattleType = 0,
			RoomType = 1,
			MasteryBadge = MasteryBadge.AceTanker,
			Protagonist = ProtagonistAccountId
		};
		SetClan(battle, NlbeClanId);
		return battle;
	}

	/// <summary>
	/// Sets the clan of the protagonist the way WotInspector returns it: the WotB clan ID in the player data, and
	/// the clan ID with the EU region offset in <c>protagonist_clan</c>.
	/// </summary>
	private static void SetClan(WotInspectorBattle battle, long clanId)
	{
		battle.ProtagonistClan = 500000000 + clanId;
		battle.PlayersData = [new WotInspectorPlayerData { DbId = ProtagonistAccountId, ClanId = clanId, DamageMade = battle.DamageMade }];
	}

	private static void AddOtherPlayers(WotInspectorBattle battle, params int[] damages)
	{
		battle.PlayersData.AddRange(damages.Select((damage, index) => new WotInspectorPlayerData { DbId = ProtagonistAccountId + index + 1, DamageMade = damage }));
	}

	/// <summary>
	/// Checks the replay and asserts that it is added to the Hall of Fame, which has no scores yet.
	/// </summary>
	private async Task AssertAccepted(WotInspectorBattle battle)
	{
		ArrangeReplay(battle);
		IDiscordMessage tierMessage = CreateTierMessage(8, 1);
		ArrangeHallOfFame(tierMessage);

		await HandleAsync();

		await tierMessage.Received(1).ModifyAsync(Arg.Any<IDiscordEmbed>());
	}

	private void AssertNoWarningLogged()
	{
		_loggerMock.DidNotReceive().Log(LogLevel.Warning, Arg.Any<EventId>(), Arg.Any<object>(), Arg.Any<Exception?>(), Arg.Any<Func<object, Exception?, string>>());
	}

	private void ArrangeReplay(WotInspectorBattle battle)
	{
		_replayServiceMock.GetReplayInfo(Arg.Any<string>(), ReplaySource.OfFile(_attachmentMock), Arg.Any<IDiscordMember>()).Returns(battle);
		_vehiclesRepositoryMock.GetByIdAsync(VehicleId).Returns(new WotbVehicle { TankId = VehicleId, Name = "Tiger II", Tier = 8 });
	}

	/// <param name="messagesNewestFirst">The HOF messages in the order Discord returns them: newest first.</param>
	private void ArrangeHallOfFame(params IDiscordMessage[] messagesNewestFirst)
	{
		_hallOfFameChannelMock.GetMessagesAsync(100).Returns(messagesNewestFirst);
	}

	private void AssertLogged(LogLevel level, string text)
	{
		_loggerMock.Received(1).Log(level, Arg.Any<EventId>(), Arg.Is<object>(o => o!.ToString()!.Contains(text)), null, Arg.Any<Func<object, Exception?, string>>());
	}

	private void AssertHallOfFameUnchanged()
	{
		_hallOfFameChannelMock.DidNotReceiveWithAnyArgs().GetMessagesAsync(default);
	}

	private static string TierTitle(int tier)
	{
		return TierText.Format(tier);
	}

	/// <summary>
	/// The title the bot wrote before the Roman numerals, e.g. with the emoji of the number 9.
	/// </summary>
	private string OldTierTitle(int tier)
	{
		return "Tier " + _discordMessageUtils.GetDiscordEmoji(Emoj.GetName(tier));
	}

	private static string Entry(string player, string replayId, int damage)
	{
		return $"[{player}]({ReplayBaseUrl}{replayId}) `{damage} dmg`";
	}

	private static IDiscordMessage CreateTierMessage(int tier, ulong id, params (string Tank, string[] Entries)[] tanks)
	{
		return CreateTierMessage(TierTitle(tier), id, tanks);
	}

	private static IDiscordMessage CreateTierMessage(string title, ulong id, params (string Tank, string[] Entries)[] tanks)
	{
		DiscordEmbedBuilder builder = new()
		{
			Title = title,
			Description = tanks.Length == 0 ? "Nog geen replays aan deze tier toegevoegd." : string.Empty
		};

		foreach ((string tank, string[] entries) in tanks)
		{
			builder.AddField(tank, string.Join("\n", entries.Select((entry, index) => $"{index + 1}. {entry}")));
		}

		IDiscordMessage message = Substitute.For<IDiscordMessage>();
		message.Id.Returns(id);
		message.Embeds.Returns([new DiscordEmbedWrapper(builder.Build())]);
		return message;
	}

	private static void SetAuthor(IDiscordMessage message, ulong userId)
	{
		IDiscordUser author = Substitute.For<IDiscordUser>();
		author.Id.Returns(userId);
		message.Author.Returns(author);
	}

	private static DiscordEmbedWrapper CreateEmbed(string title, string description)
	{
		return new DiscordEmbedWrapper(new DiscordEmbedBuilder { Title = title, Description = description }.Build());
	}

	/// <summary>
	/// The embed of the last edit of the message.
	/// </summary>
	private static IDiscordEmbed GetModifiedEmbed(IDiscordMessage message)
	{
		return (IDiscordEmbed) message.ReceivedCalls()
			.Last(call => call.GetMethodInfo().Name == nameof(IDiscordMessage.ModifyAsync) && call.GetArguments().Length == 1)
			.GetArguments()[0]!;
	}

	/// <summary>
	/// Discord trims field values, so the trailing line break written by the bot is gone when the message is read back.
	/// </summary>
	private static IDiscordMessage AsReceivedFromDiscord(IDiscordEmbed embed)
	{
		DiscordEmbedBuilder builder = new()
		{
			Title = embed.Title
		};
		foreach (DiscordEmbedField field in embed.Fields)
		{
			builder.AddField(field.Name, field.Value.Trim());
		}

		IDiscordMessage message = Substitute.For<IDiscordMessage>();
		message.Embeds.Returns([new DiscordEmbedWrapper(builder.Build())]);
		return message;
	}

	private static List<Tuple<string, List<TankHof>>> ReadModifiedHallOfFame(IDiscordMessage tierMessage, int tier)
	{
		return HallOfFameService.ConvertHOFMessageToTupleListAsync(AsReceivedFromDiscord(GetModifiedEmbed(tierMessage)), tier);
	}

	#endregion

	#region Replay links

	[TestMethod]
	public async Task ProcessUpload_AddsALinkedReplayToTheHallOfFame()
	{
		// Arrange.
		IDiscordEmbed result = CreateEmbed("Tiger II", HofResultText.Added(1));
		_replyMessageMock.Embeds.Returns([result]);
		_uploadMessageMock.Attachments.Returns([]);
		_uploadMessageMock.Content.Returns(LinkWithQuery);
		ArrangeLinkedReplay();

		// Act.
		bool processed = await _service.ProcessUpload(_guildMock, _masteryReplaysChannelMock, _uploadMessageMock, _memberMock);

		// Assert.
		Assert.IsTrue(processed);
		await _messageServiceMock.Received(1).CreateEmbed(_masteryReplaysChannelMock, Arg.Is<EmbedOptions>(e => e!.Description == HofResultText.Added(1)), _uploadMessageMock);
		await _uploadMessageMock.Received(1).CreateReactionAsync(Arg.Is<IDiscordEmoji>(e => e!.GetDiscordName() == ":thumbsup:"));
	}

	[TestMethod]
	public async Task RestoreMissingEntries_ChecksALinkTheBotNeverFinished()
	{
		// Arrange.
		ArrangeBotMember();
		ArrangeUploader(NlbeRoleId);
		IDiscordMessage upload = CreateUpload(BotJoinedAt.AddDays(1));
		upload.Attachments.Returns([]);
		upload.Content.Returns(LinkWithQuery);
		ArrangeMasteryReplays(upload);
		ArrangeLinkedReplay();

		// Act.
		HofRestoreResult? result = await _service.RestoreMissingEntries(_guildMock);

		// Assert.
		Assert.AreEqual(1, result!.UploadsProcessed);
		Assert.AreEqual(LionReplayId, result.MissedUploads.Single().FileName);
		await _messageServiceMock.Received(1).CreateEmbed(_masteryReplaysChannelMock, Arg.Is<EmbedOptions>(e => e!.Description == HofResultText.Added(1)), upload);
	}

	private void ArrangeLinkedReplay()
	{
		WotInspectorBattle battle = CreateBattle(LionReplayId, 5000);
		ArrangeReplay(battle);
		_replayServiceMock.GetReplayInfo(Arg.Any<string>(), ReplaySource.OfLink(LionReplayId), Arg.Any<IDiscordMember>()).Returns(battle);
		ArrangeHallOfFame(CreateTierMessage(8, 1));
	}

	#endregion
}
