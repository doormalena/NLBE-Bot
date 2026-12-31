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
using WorldOfTanksBlitzApi.Interfaces;
using WorldOfTanksBlitzApi.Models;

/// <summary>
/// The post with the rules stays above the tiers of the Hall of Fame. Placing it moves every tier, without losing or doubling a score.
/// </summary>
[TestClass]
public class HallOfFameRulesTests
{
	private const ulong BotUserId = 1;
	private const ulong OtherBotUserId = 2;
	private const ulong MemberId = 3;
	private const ulong HallOfFameChannelId = 100;
	private const string LinkBase = "https://replays.wotinspector.com/en/blitz/view/";
	private const string Tiers = "X: Kpz 70 (Alice 5000, Bob 4000) | IX: E 50 (Carol 3000) | VIII: Lion (Dave 2000)";

	private DiscordClient _realDiscordClient = null!;
	private IDiscordGuild _guildMock = null!;
	private IHofBackupStore _backupStoreMock = null!;
	private FakeHallOfFameChannel _hallOfFame = null!;
	private HallOfFameService _service = null!;
	private readonly List<HofBackup> _backups = [];

	[TestInitialize]
	public void Setup()
	{
		// A real (never connected) client is used so emoji names resolve exactly as in production.
		_realDiscordClient = new(new DiscordConfiguration { Token = "dummy", TokenType = TokenType.Bot });
		IDiscordClient discordClientMock = Substitute.For<IDiscordClient>();
		discordClientMock.Inner.Returns(_realDiscordClient);

		_hallOfFame = new FakeHallOfFameChannel(HallOfFameChannelId, BotUserId);
		_guildMock = Substitute.For<IDiscordGuild>();
		_guildMock.GetChannel(HallOfFameChannelId).Returns(_hallOfFame.Channel);
		_backupStoreMock = Substitute.For<IHofBackupStore>();
		_backupStoreMock.SaveAsync(Arg.Any<HofBackup>()).Returns(call =>
		{
			_backups.Insert(0, call.Arg<HofBackup>());
			return true;
		});
		_backupStoreMock.ReadRecentAsync().Returns(_ => [.. _backups]);

		IMessageService messageServiceMock = Substitute.For<IMessageService>();
		messageServiceMock.CreateStandardEmbed(default!, default!, default).ReturnsForAnyArgs(call => new DiscordEmbedWrapper(
			new DiscordEmbedBuilder { Title = call.ArgAt<string>(0), Description = call.ArgAt<string>(1) }.Build()));
		IVehiclesRepository vehiclesRepositoryMock = Substitute.For<IVehiclesRepository>();
		vehiclesRepositoryMock.GetAllAsync().Returns(CreateVehicles().ToDictionary(vehicle => vehicle.TankId.ToString()));

		BotOptions options = new()
		{
			BotUserId = BotUserId,
			ChannelIds = new()
			{
				HallOfFame = HallOfFameChannelId
			}
		};
		_service = new HallOfFameService(Substitute.For<ILogger<HallOfFameService>>(), Options.Create(options), new DiscordMessageUtils(discordClientMock), messageServiceMock,
										 Substitute.For<IReplayService>(), vehiclesRepositoryMock, _backupStoreMock);
	}

	[TestCleanup]
	public void Cleanup()
	{
		_realDiscordClient.Dispose();
	}

	#region GetRules

	[TestMethod]
	public async Task GetRules_ReturnsTheText_OfTheOwnPost()
	{
		// Arrange.
		_hallOfFame.Add(HofRulesText.CreatePost("**Regels**\nPost in <#5>"));
		AddTiers();

		// Act.
		HofRulesResult result = await _service.GetRules(_guildMock);

		// Assert.
		Assert.AreEqual(new HofRulesResult(HofRulesStatus.Found, "**Regels**\nPost in <#5>"), result);
	}

	[TestMethod]
	public async Task GetRules_FindsNoPost_WhenOnlyOthersOrPreviewsLookLikeIt()
	{
		// Arrange.
		_hallOfFame.Add(HofRulesText.CreatePost("By a member"), MemberId, isByBot: false);
		_hallOfFame.Add(HofRulesText.CreatePost("By another bot"), OtherBotUserId);
		AddTiers();
		_hallOfFame.Add(HofRulesText.CreatePreview("Preview"));

		// Act.
		HofRulesResult result = await _service.GetRules(_guildMock);

		// Assert.
		Assert.AreEqual(new HofRulesResult(HofRulesStatus.Missing), result);
	}

	[TestMethod]
	public async Task GetRulesAndSetRules_ChangeNothing_WhenAnotherBotPostedATier()
	{
		// Arrange.
		_hallOfFame.Add(CreateTier(10), OtherBotUserId);
		_hallOfFame.Add(CreateTier(9));

		// Act.
		HofRulesResult read = await _service.GetRules(_guildMock);
		HofRulesResult written = await _service.SetRules(_guildMock, "Regels");

		// Assert.
		Assert.AreEqual(HofRulesStatus.ForeignMessages, read.Status);
		Assert.AreEqual(HofRulesStatus.ForeignMessages, written.Status);
		Assert.AreEqual(0, _hallOfFame.Writes);
		Assert.IsEmpty(_backups);
	}

	[TestMethod]
	public async Task GetRulesAndSetRules_ReportIt_WhenTheChannelIsMissing()
	{
		// Arrange.
		_guildMock.GetChannel(HallOfFameChannelId).Returns((IDiscordChannel?) null);

		// Act.
		HofRulesResult read = await _service.GetRules(_guildMock);
		HofRulesResult written = await _service.SetRules(_guildMock, "Regels");

		// Assert.
		Assert.AreEqual(HofRulesStatus.ChannelMissing, read.Status);
		Assert.AreEqual(HofRulesStatus.ChannelMissing, written.Status);
	}

	#endregion

	#region SetRules

	[TestMethod]
	public async Task SetRules_PlacesThePostAboveTheHighestTier_AfterABackup()
	{
		// Arrange. The opening post of a member has a link preview, which is an embed too.
		_hallOfFame.Add(new DiscordEmbedWrapper(new DiscordEmbedBuilder { Title = "Old rules" }.Build()), MemberId, isByBot: false);
		AddTiers();
		int writesAtBackup = -1;
		_backupStoreMock.When(store => store.SaveAsync(Arg.Any<HofBackup>())).Do(_ => writesAtBackup = _hallOfFame.Writes);

		// Act.
		HofRulesResult result = await _service.SetRules(_guildMock, "Regels");

		// Assert.
		Assert.AreEqual(HofRulesStatus.Placed, result.Status);
		AssertHallOfFame($"[Old rules] | [RULES Regels] | {Tiers}");
		Assert.AreEqual(0, writesAtBackup);
		HofBackup backup = _backups.Single();
		Assert.AreEqual("nlbe hofrules", backup.Reason);
		Assert.HasCount(3, backup.Messages);
	}

	[TestMethod]
	public async Task SetRules_PlacesThePost_WhenThereAreNoTiers()
	{
		// Act.
		HofRulesResult result = await _service.SetRules(_guildMock, "Regels");

		// Assert.
		Assert.AreEqual(HofRulesStatus.Placed, result.Status);
		AssertHallOfFame("[RULES Regels]");
		Assert.IsEmpty(_backups);
	}

	[TestMethod]
	public async Task SetRules_ChangesOnlyTheText_WhenThereIsAPost()
	{
		// Arrange.
		_hallOfFame.Add(HofRulesText.CreatePost("Oud"));
		AddTiers();

		// Act.
		HofRulesResult result = await _service.SetRules(_guildMock, "Nieuw");

		// Assert.
		Assert.AreEqual(HofRulesStatus.Changed, result.Status);
		AssertHallOfFame($"[RULES Nieuw] | {Tiers}");
		Assert.AreEqual(1, _hallOfFame.Writes);
	}

	[TestMethod]
	public async Task SetRules_LeavesThePreviewAlone_WhenTheCommandWasGivenInTheHallOfFameChannel()
	{
		// Arrange.
		AddTiers();
		_hallOfFame.Add(HofRulesText.CreatePreview("Regels"));

		// Act.
		await _service.SetRules(_guildMock, "Regels");

		// Assert. The last tier comes below the preview, because a message can only be added at the end.
		string[] titles = [.. _hallOfFame.Read().Reverse().Select(message => message.Embeds[0].Title)];
		string[] expected = [HofRulesText.Title, "Tier X", "Tier IX", HofRulesText.PreviewTitle, "Tier VIII"];
		CollectionAssert.AreEqual(expected, titles);
	}

	[TestMethod]
	public async Task SetRules_ReportsTheFailure_WhenTheTextCannotBeChanged()
	{
		// Arrange.
		_hallOfFame.Add(HofRulesText.CreatePost("Oud"));
		AddTiers();
		_hallOfFame.FailWrite(writesBefore: 0);

		// Act.
		HofRulesResult result = await _service.SetRules(_guildMock, "Nieuw");

		// Assert.
		Assert.AreEqual(HofRulesStatus.ChangeFailed, result.Status);
		AssertHallOfFame($"[RULES Oud] | {Tiers}");
	}

	[TestMethod]
	public async Task SetRules_ChangesNothing_WhenTheBackupFails()
	{
		// Arrange.
		AddTiers();
		_backupStoreMock.SaveAsync(Arg.Any<HofBackup>()).Returns(false);

		// Act.
		Task Act()
		{
			return _service.SetRules(_guildMock, "Regels");
		}

		// Assert.
		await Assert.ThrowsExactlyAsync<HofBackupFailedException>(Act);
		Assert.AreEqual(0, _hallOfFame.Writes);
	}

	/// <summary>
	/// The writes are: post tier VIII again, move tier IX, move tier X, and write the rules.
	/// </summary>
	[TestMethod]
	[DataRow(0, false)]
	[DataRow(1, false)]
	[DataRow(2, false)]
	[DataRow(3, false)]
	[DataRow(0, true)]
	[DataRow(1, true)]
	[DataRow(2, true)]
	[DataRow(3, true)]
	public async Task SetRules_LosesNoScoreAndFinishesTheNextTime_WhenAWriteFails(int writesBefore, bool isApplied)
	{
		// Arrange.
		AddTiers();
		List<string> scores = await ReadScores();
		_hallOfFame.FailWrite(writesBefore, isApplied);

		// Act.
		HofRulesResult failed = await _service.SetRules(_guildMock, "Regels");
		List<string> scoresAfterFailure = await ReadScores();
		HofRulesResult retried = await _service.SetRules(_guildMock, "Regels");

		// Assert.
		Assert.AreEqual(HofRulesStatus.PlaceFailed, failed.Status);
		CollectionAssert.AreEquivalent(scores, scoresAfterFailure);
		Assert.AreEqual(isApplied && writesBefore == 3 ? HofRulesStatus.Changed : HofRulesStatus.Placed, retried.Status);
		AssertHallOfFame($"[RULES Regels] | {Tiers}");
	}

	[TestMethod]
	[DataRow(0, false)]
	[DataRow(1, false)]
	[DataRow(2, false)]
	[DataRow(3, false)]
	[DataRow(0, true)]
	[DataRow(1, true)]
	[DataRow(2, true)]
	[DataRow(3, true)]
	public async Task RestoreBackup_PutsTheTiersBack_WhenPlacingTheRulesFailed(int writesBefore, bool isApplied)
	{
		// Arrange.
		AddTiers();
		_hallOfFame.FailWrite(writesBefore, isApplied);
		await _service.SetRules(_guildMock, "Regels");

		// Act.
		HofBackupResult result = await _service.RestoreBackup(_guildMock, _backups[0]);
		string restored = Describe();
		await _service.SetRules(_guildMock, "Regels");

		// Assert.
		Assert.AreEqual(0, result.Failed);
		Assert.AreEqual(isApplied && writesBefore == 3 ? $"[RULES Regels] | {Tiers}" : Tiers, restored);
		AssertHallOfFame($"[RULES Regels] | {Tiers}");
	}

	[TestMethod]
	[DataRow(1, 8)]
	[DataRow(2, 9)]
	[DataRow(3, 10)]
	public async Task SetRules_KeepsANewScore_WhenItCameInAfterTheFailure(int writesBefore, int tier)
	{
		// Arrange. The tier is in the channel twice, and the new score empties one of the two messages.
		AddTiers();
		_hallOfFame.FailWrite(writesBefore);
		await _service.SetRules(_guildMock, "Regels");

		// Act.
		HofEntryResult added = await AddAsync("New tank", tier);
		await _service.SetRules(_guildMock, "Regels");

		// Assert.
		Assert.AreEqual(HofEntryStatus.Added, added.Status);
		string roman = TierText.ToRoman(tier) + ": ";
		string tierBefore = Tiers.Split(" | ").Single(text => text.StartsWith(roman, StringComparison.Ordinal));
		AssertHallOfFame($"[RULES Regels] | {Tiers.Replace(tierBefore, tierBefore + ", New tank (Newcomer 1000)")}");
	}

	[TestMethod]
	public async Task AddEntry_ReadsTheHallOfFameAgain_WhenTheRulesWerePlacedDuringASeries()
	{
		// Arrange.
		AddTiers();
		HofSnapshot snapshot = new(isPreview: false);
		await AddAsync("First", 9, snapshot);
		await _service.SetRules(_guildMock, "Regels");

		// Act.
		await AddAsync("Second", 9, snapshot);

		// Assert.
		AssertHallOfFame($"[RULES Regels] | {Tiers.Replace("(Carol 3000)", "(Carol 3000), First (Newcomer 1000), Second (Newcomer 1000)")}");
	}

	#endregion

	#region Everything else leaves the post alone

	[TestMethod]
	public async Task AddEntry_KeepsThePostOnTop_WhenTheHighestTierGetsAMessage()
	{
		// Arrange.
		_hallOfFame.Add(new DiscordEmbedWrapper(new DiscordEmbedBuilder { Title = "Old rules" }.Build()), MemberId, isByBot: false);
		_hallOfFame.Add(HofRulesText.CreatePost("Regels"));
		_hallOfFame.Add(CreateTier(9, ("E 50", [("Carol", 3, 3000)])));
		_hallOfFame.Add(CreateTier(8));

		// Act.
		HofEntryResult result = await AddAsync("Kpz 70", 10);

		// Assert.
		Assert.AreEqual(HofEntryStatus.Added, result.Status);
		AssertHallOfFame("[Old rules] | [RULES Regels] | X: Kpz 70 (Newcomer 1000) | IX: E 50 (Carol 3000) | VIII: -");
	}

	[TestMethod]
	[DataRow("add", "X: Kpz 70 (Alice 5000, Bob 4000) | IX: E 50 (Carol 3000), New tank (Newcomer 1000) | VIII: Lion (Dave 2000)")]
	[DataRow("removeplayerhof", "X: Kpz 70 (Bob 4000) | IX: E 50 (Carol 3000) | VIII: Lion (Dave 2000)")]
	[DataRow("renameplayerhof", "X: Kpz 70 (Eve 5000, Bob 4000) | IX: E 50 (Carol 3000) | VIII: Lion (Dave 2000)")]
	[DataRow("resethof", "X: - | IX: - | VIII: - | VII: - | VI: - | V: - | IV: - | III: - | II: - | I: -")]
	[DataRow("migratehof", Tiers)]
	[DataRow("backup", Tiers)]
	public async Task Changes_LeaveThePostAlone(string change, string expected)
	{
		// Arrange.
		_hallOfFame.Add(HofRulesText.CreatePost("Regels"));
		AddTiers();

		// Act.
		await (change switch
		{
			"add" => AddAsync("New tank", 9),
			"removeplayerhof" => _service.RemovePlayer(_hallOfFame.Channel, "Alice"),
			"renameplayerhof" => _service.RenamePlayer(_hallOfFame.Channel, "Alice", "Eve"),
			"resethof" => _service.CreateOrCleanHOFMessages(_hallOfFame.Channel),
			"migratehof" => _service.MigrateHOFMessages(_guildMock),
			_ => _service.BackUpWhenChanged(_guildMock)
		});

		// Assert.
		AssertHallOfFame($"[RULES Regels] | {expected}");
		Assert.IsFalse(_backups.SelectMany(backup => backup.Messages).Any(message => message.Title == HofRulesText.Title), "The backup has the rules.");
	}

	[TestMethod]
	[DataRow(true)]
	[DataRow(false)]
	public async Task UpdateTanksAndMoveTanks_KeepThePostOnTop_WhenTheNewTierHasNoMessage(bool isAutomatic)
	{
		// Arrange. The Kpz 70 is of tier X now, which has no message yet.
		_hallOfFame.Add(HofRulesText.CreatePost("Regels"));
		_hallOfFame.Add(CreateTier(9, ("Kpz 70", [("Alice", 1, 5000)]), ("E 50", [("Carol", 3, 3000)])));
		_hallOfFame.Add(CreateTier(8, ("Lion", [("Dave", 4, 2000)])));

		// Act.
		if (isAutomatic)
		{
			await _service.MoveTanksToCurrentTier(_guildMock, CreateVehicles(), 5);
		}
		else
		{
			await _service.UpdateTanksAndTitles(_guildMock);
		}

		// Assert.
		AssertHallOfFame("[RULES Regels] | X: Kpz 70 (Alice 5000) | IX: E 50 (Carol 3000) | VIII: Lion (Dave 2000)");
	}

	[TestMethod]
	public async Task RestoreBackup_LeavesThePostAlone_AlsoWhenTheBackupIsFromBeforeIt()
	{
		// Arrange.
		AddTiers();
		await _service.SetRules(_guildMock, "Regels");
		await _service.CreateOrCleanHOFMessages(_hallOfFame.Channel);

		// Act.
		HofBackupResult result = await _service.RestoreBackup(_guildMock, _backups[^1]);

		// Assert.
		Assert.AreEqual(0, result.Failed);
		AssertHallOfFame($"[RULES Regels] | {Tiers}");
	}

	[TestMethod]
	public async Task GetTankHofsPerPlayerAndFindTierMessages_IgnoreThePost()
	{
		// Arrange.
		_hallOfFame.Add(HofRulesText.CreatePost("1. [Mallory](https://example.test/1) `9000 dmg`"));
		AddTiers();

		// Act.
		List<Tuple<string, List<TankHof>>> players = await _service.GetTankHofsPerPlayer(_guildMock);
		List<Tuple<int, IDiscordMessage>> tiers = await _service.FindTierMessages(_hallOfFame.Channel);

		// Assert.
		string[] expected = ["Alice", "Bob", "Carol", "Dave"];
		CollectionAssert.AreEquivalent(expected, players.Select(player => player.Item1).ToArray());
		Assert.HasCount(3, tiers);
	}

	#endregion

	#region MigrateHOFMessages

	[TestMethod]
	[DataRow(OtherBotUserId)]
	[DataRow(BotUserId)]
	public async Task MigrateHOFMessages_PostsTheRulesFirst_AndLeavesThePostOfAMember(ulong rulesAuthorId)
	{
		// Arrange.
		_hallOfFame.Add(HofRulesText.CreatePost("Of a member"), MemberId, isByBot: false);
		_hallOfFame.Add(HofRulesText.CreatePost("Regels"), rulesAuthorId);
		AddTiers(OtherBotUserId);

		// Act.
		int? result = await _service.MigrateHOFMessages(_guildMock);

		// Assert.
		Assert.AreEqual(3, result);
		AssertHallOfFame($"[RULES Of a member] | [RULES Regels] | {Tiers}");
		Assert.IsTrue(_hallOfFame.Read().Take(4).All(message => message.Author.Id == BotUserId));
		Assert.AreEqual(new HofRulesResult(HofRulesStatus.Found, "Regels"), await _service.GetRules(_guildMock));
	}

	/// <summary>
	/// The writes are: post the rules and the three tiers, and delete the four old messages.
	/// </summary>
	[TestMethod]
	[DataRow(2)]
	[DataRow(4)]
	[DataRow(5)]
	public async Task MigrateHOFMessages_LeavesOnePostWithTheRulesOnTop_WhenItRunsAgainAfterAFailure(int writesBefore)
	{
		// Arrange.
		_hallOfFame.Add(HofRulesText.CreatePost("Regels"), OtherBotUserId);
		AddTiers(OtherBotUserId);
		_hallOfFame.FailWrite(writesBefore);

		// Act.
		await Assert.ThrowsExactlyAsync<HttpRequestException>(() => _service.MigrateHOFMessages(_guildMock));
		await _service.MigrateHOFMessages(_guildMock);

		// Assert.
		string description = Describe();
		Assert.StartsWith("[RULES Regels] | ", description);
		Assert.AreEqual(1, _hallOfFame.Read().Count(message => message.Embeds[0].Title == HofRulesText.Title), description);
		Assert.IsTrue(_hallOfFame.Read().All(message => message.Author.Id == BotUserId));
	}

	#endregion

	private void AddTiers(ulong? authorId = null)
	{
		_hallOfFame.Add(CreateTier(10, ("Kpz 70", [("Alice", 1, 5000), ("Bob", 2, 4000)])), authorId);
		_hallOfFame.Add(CreateTier(9, ("E 50", [("Carol", 3, 3000)])), authorId);
		_hallOfFame.Add(CreateTier(8, ("Lion", [("Dave", 4, 2000)])), authorId);
	}

	private static WotbVehicle[] CreateVehicles()
	{
		return
		[
			new() { TankId = 1, Name = "Kpz 70", Tier = 10, WargamingTier = 10, BlitzKitTier = 10, Aliases = ["Kampfpanzer 70"] },
			new() { TankId = 2, Name = "E 50", Tier = 9, WargamingTier = 9, BlitzKitTier = 9 },
			new() { TankId = 3, Name = "Lion", Tier = 8, WargamingTier = 8, BlitzKitTier = 8 }
		];
	}

	private Task<HofEntryResult> AddAsync(string tank, int tier, HofSnapshot? snapshot = null)
	{
		string replayId = $"{Math.Abs(tank.Sum(character => character)) + 1000:x32}";
		return _service.AddEntry(_guildMock, new TankHof($"{LinkBase}{replayId}/", "Newcomer", tank, 1000, tier), replayId, snapshot);
	}

	private static DiscordEmbedWrapper CreateTier(int tier, params (string Tank, (string Player, int Replay, int Damage)[] Entries)[] tanks)
	{
		DiscordEmbedBuilder builder = new()
		{
			Title = TierText.Format(tier)
		};

		foreach ((string tank, (string Player, int Replay, int Damage)[] entries) in tanks)
		{
			builder.AddField(tank, string.Join('\n', entries.Select((entry, index) => $"{index + 1}. [{entry.Player}]({LinkBase}{entry.Replay:x32}/) `{entry.Damage} dmg`")));
		}

		return new DiscordEmbedWrapper(builder.Build());
	}

	/// <summary>
	/// The scores as <c>nlbe hof</c> counts them.
	/// </summary>
	private async Task<List<string>> ReadScores()
	{
		return [.. (await _service.GetTankHofsPerPlayer(_guildMock)).SelectMany(player => player.Item2).Select(entry => $"{entry.Tier} {entry.Tank}: {entry.Speler} {entry.Damage}")];
	}

	private void AssertHallOfFame(string expected)
	{
		Assert.AreEqual(expected, Describe());
	}

	/// <summary>
	/// The channel from top to bottom, as <c>[RULES text] | IX: tank (player damage, player damage), tank (...) | VIII: -</c>.
	/// </summary>
	private string Describe()
	{
		return string.Join(" | ", _hallOfFame.Read().Reverse().Select(message => Describe(message.Embeds[0], message)));
	}

	private static string Describe(IDiscordEmbed embed, IDiscordMessage message)
	{
		if (!TierText.HasLabel(embed.Title))
		{
			return embed.Title == HofRulesText.Title ? $"[RULES {embed.Description}]" : $"[{embed.Title}]";
		}

		List<Tuple<string, List<TankHof>>> tanks = HallOfFameService.ConvertHOFMessageToTupleListAsync(message, 0) ?? [];
		IEnumerable<string> texts = tanks.Select(tank => $"{tank.Item1} ({string.Join(", ", tank.Item2.Select(entry => $"{entry.Speler} {entry.Damage}"))})");
		return $"{embed.Title["Tier ".Length..]}: {(tanks.Count == 0 ? "-" : string.Join(", ", texts))}";
	}
}
