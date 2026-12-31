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
/// The game can move a tank to another tier. Its scores in the Hall of Fame must then stay together, without losing or doubling one.
/// </summary>
[TestClass]
public class HallOfFameTierTests
{
	private const ulong BotUserId = 1;
	private const ulong HallOfFameChannelId = 100;
	private const ulong MasteryReplaysChannelId = 200;
	private const string LinkBase = "https://replays.wotinspector.com/en/blitz/view/";
	private const string Moved = "T-34-3";
	private static readonly DateTimeOffset BotJoinedAt = new(2026, 8, 1, 0, 0, 0, TimeSpan.Zero);

	private DiscordClient _realDiscordClient = null!;
	private IDiscordGuild _guildMock = null!;
	private IDiscordChannel _masteryReplaysChannelMock = null!;
	private IHofBackupStore _backupStoreMock = null!;
	private ILogger<HallOfFameService> _loggerMock = null!;
	private FakeHallOfFameChannel _hallOfFame = null!;
	private HallOfFameService _service = null!;

	[TestInitialize]
	public void Setup()
	{
		// A real (never connected) client is used so emoji names resolve exactly as in production.
		_realDiscordClient = new(new DiscordConfiguration { Token = "dummy", TokenType = TokenType.Bot });
		IDiscordClient discordClientMock = Substitute.For<IDiscordClient>();
		discordClientMock.Inner.Returns(_realDiscordClient);

		_hallOfFame = new FakeHallOfFameChannel(HallOfFameChannelId, BotUserId);
		_masteryReplaysChannelMock = Substitute.For<IDiscordChannel>();
		IDiscordMember bot = Substitute.For<IDiscordMember>();
		bot.JoinedAt.Returns(BotJoinedAt);
		_guildMock = Substitute.For<IDiscordGuild>();
		_guildMock.CurrentMember.Returns(bot);
		_guildMock.GetChannel(HallOfFameChannelId).Returns(_hallOfFame.Channel);
		_guildMock.GetChannel(MasteryReplaysChannelId).Returns(_masteryReplaysChannelMock);
		_loggerMock = Substitute.For<ILogger<HallOfFameService>>();
		_backupStoreMock = Substitute.For<IHofBackupStore>();
		_backupStoreMock.SaveAsync(Arg.Any<HofBackup>()).Returns(true);

		IMessageService messageServiceMock = Substitute.For<IMessageService>();
		messageServiceMock.CreateStandardEmbed(default!, default!, default).ReturnsForAnyArgs(call => new DiscordEmbedWrapper(
			new DiscordEmbedBuilder { Title = call.ArgAt<string>(0), Description = call.ArgAt<string>(1) }.Build()));
		IVehiclesRepository vehiclesRepositoryMock = Substitute.For<IVehiclesRepository>();
		vehiclesRepositoryMock.GetAllAsync().Returns(new Dictionary<string, WotbVehicle>
		{
			["1"] = new() { TankId = 1, Name = Moved, Tier = 9 },
			["2"] = new() { TankId = 2, Name = "Kpz 70", Tier = 10, Aliases = ["Kampfpanzer 70"] },
			["3"] = new() { TankId = 3, Name = "Lion", Tier = 8 },
			["4"] = new() { TankId = 4, Name = "E 50", Tier = 9 },
			["5"] = new() { TankId = 5, Name = "Type 97 Chi-Ha", Tier = 3, Aliases = ["Chi-Ha"] },
			["6"] = new() { TankId = 6, Name = "Type 2597 Chi-Ha", Tier = 4, Aliases = ["Chi-Ha"] },
			["7"] = new() { TankId = 7, Name = "Tier XI tank", Tier = 11 }
		});

		BotOptions options = new()
		{
			BotUserId = BotUserId,
			ChannelIds = new()
			{
				HallOfFame = HallOfFameChannelId,
				MasteryReplays = MasteryReplaysChannelId
			}
		};
		_service = new HallOfFameService(_loggerMock, Options.Create(options), new DiscordMessageUtils(discordClientMock), messageServiceMock,
										 Substitute.For<IReplayService>(), vehiclesRepositoryMock, _backupStoreMock);
	}

	[TestCleanup]
	public void Cleanup()
	{
		_realDiscordClient.Dispose();
	}

	#region UpdateTanksAndTitles

	[TestMethod]
	public async Task UpdateTanksAndTitles_MovesATank_ToTheTierItHasNow()
	{
		// Arrange.
		_hallOfFame.Add(CreateTier(10));
		_hallOfFame.Add(CreateTier(9, ("E 50", [("Erin", 5, 1500)]), ("Kampfpanzer 70", [("Dave", 4, 4500)])));
		_hallOfFame.Add(CreateTier(8, (Moved, [("Alice", 1, 4000), ("Bob", 2, 3000)]), ("Lion", [("Carol", 3, 2000)])));

		// Act.
		HofUpdateResult preview = await _service.UpdateTanksAndTitles(_guildMock, preview: true);
		string afterPreview = Describe();
		await _backupStoreMock.DidNotReceiveWithAnyArgs().SaveAsync(default!);
		HofUpdateResult result = await _service.UpdateTanksAndTitles(_guildMock);
		HofUpdateResult again = await _service.UpdateTanksAndTitles(_guildMock);

		// Assert.
		HofTankMove[] expected = [new(9, 10, "Kpz 70", IsMerged: false), new(8, 9, Moved, IsMerged: false)];
		CollectionAssert.AreEqual(expected, preview.Moves);
		CollectionAssert.AreEqual(expected, result.Moves);
		Assert.AreEqual("X: - | IX: E 50 (Erin 1500), Kampfpanzer 70 (Dave 4500) | VIII: T-34-3 (Alice 4000, Bob 3000), Lion (Carol 2000)", afterPreview);
		AssertHallOfFame("X: Kpz 70 (Dave 4500) | IX: E 50 (Erin 1500), T-34-3 (Alice 4000, Bob 3000) | VIII: Lion (Carol 2000)");
		Assert.AreEqual(3, preview.Messages);
		Assert.AreEqual(3, result.Messages);
		Assert.AreEqual(0, result.Failed);
		Assert.IsEmpty(result.DroppedEntries);
		Assert.IsEmpty(result.Renames, "A tank that moves gets its current name there.");
		Assert.AreEqual(0, again.Messages);
		await _backupStoreMock.Received(1).SaveAsync(Arg.Any<HofBackup>());
		AssertLogged(LogLevel.Information, "Moved the tank T-34-3 in the Hall of Fame from tier 8 to tier 9");
	}

	[TestMethod]
	public async Task UpdateTanksAndTitles_MovesATankToALowerTier_WhenTheGameDidThat()
	{
		// Arrange.
		_hallOfFame.Add(CreateTier(10, (Moved, [("Alice", 1, 4000)])));
		_hallOfFame.Add(CreateTier(9));

		// Act.
		await _service.UpdateTanksAndTitles(_guildMock);

		// Assert.
		AssertHallOfFame("X: - | IX: T-34-3 (Alice 4000)");
	}

	[TestMethod]
	public async Task UpdateTanksAndTitles_KeepsTheBest3AndNoDoubleReplay_WhenTheTankIsAlreadyListedInItsTier()
	{
		// Arrange. Replay 1 is in both lists.
		_hallOfFame.Add(CreateTier(9, (Moved, [("Alice", 1, 4000), ("Dave", 4, 2500), ("Erin", 5, 1000)])));
		_hallOfFame.Add(CreateTier(8, (Moved, [("Alice", 1, 4000), ("Bob", 2, 3000), ("Carol", 3, 2000)])));

		// Act.
		HofUpdateResult preview = await _service.UpdateTanksAndTitles(_guildMock, preview: true);
		HofUpdateResult result = await _service.UpdateTanksAndTitles(_guildMock);

		// Assert.
		string[] dropped = ["Carol 2000", "Erin 1000"];
		CollectionAssert.AreEqual(dropped, DescribeAll(preview.DroppedEntries));
		CollectionAssert.AreEqual(dropped, DescribeAll(result.DroppedEntries));
		Assert.AreEqual(new HofTankMove(8, 9, Moved, IsMerged: true), result.Moves.Single());
		AssertHallOfFame("IX: T-34-3 (Alice 4000, Bob 3000, Dave 2500) | VIII: -");
	}

	[TestMethod]
	public async Task UpdateTanksAndTitles_MakesOneList_WhenTheTankIsListedInTwoOldTiersAndUnderTwoNames()
	{
		// Arrange.
		_hallOfFame.Add(CreateTier(10, ("Kampfpanzer 70", [("Alice", 1, 4000)])));
		_hallOfFame.Add(CreateTier(9, ("Kpz 70", [("Bob", 2, 3000)])));
		_hallOfFame.Add(CreateTier(9, ("Kampfpanzer 70", [("Carol", 3, 2000)])));
		_hallOfFame.Add(CreateTier(8, ("Kpz 70", [("Dave", 4, 1000)])));

		// Act.
		HofUpdateResult result = await _service.UpdateTanksAndTitles(_guildMock);

		// Assert.
		string[] dropped = ["Dave 1000"];
		AssertHallOfFame("X: Kpz 70 (Alice 4000, Bob 3000, Carol 2000) | IX: - | IX: - | VIII: -");
		CollectionAssert.AreEqual(dropped, DescribeAll(result.DroppedEntries));
		Assert.IsEmpty(result.NotRenamed);
		Assert.HasCount(2, result.Moves);
	}

	[TestMethod]
	public async Task UpdateTanksAndTitles_MakesOneList_WhenBothOldTiersMoveToATierWithoutAMessage()
	{
		// Arrange.
		_hallOfFame.Add(CreateTier(9, ("Kpz 70", [("Alice", 1, 4000)])));
		_hallOfFame.Add(CreateTier(8, ("Kpz 70", [("Bob", 2, 3000)]), ("Lion", [("Carol", 3, 2000)])));
		_hallOfFame.Add(CreateTier(7, ("Tiger I", [("Dave", 4, 1000)])));

		// Act.
		HofUpdateResult result = await _service.UpdateTanksAndTitles(_guildMock);

		// Assert.
		Assert.AreEqual(0, result.Failed);
		AssertHallOfFame("X: Kpz 70 (Alice 4000, Bob 3000) | IX: - | VIII: Lion (Carol 2000) | VII: Tiger I (Dave 1000)");
	}

	[TestMethod]
	public async Task UpdateTanksAndTitles_LeavesTanks_ThatItCannotPlace()
	{
		// Arrange. An unknown tank, a name of two tanks and a tier the Hall of Fame does not have.
		_hallOfFame.Add(CreateTier(9, ("Tier XI tank", [("Carol", 3, 2000)])));
		_hallOfFame.Add(CreateTier(8, ("Unknown tank", [("Alice", 1, 4000)]), ("Chi-Ha", [("Bob", 2, 3000)])));
		string before = Describe();

		// Act.
		HofUpdateResult result = await _service.UpdateTanksAndTitles(_guildMock);

		// Assert.
		Assert.AreEqual(0, result.Messages);
		Assert.IsEmpty(result.Moves);
		AssertHallOfFame(before);
	}

	[TestMethod]
	public async Task UpdateTanksAndTitles_DoesNotMergeWithAListOfAnotherTank_ThatHasTheSameOtherName()
	{
		// Arrange. Chi-Ha is the other name of two tanks, so it is not known whose list that is.
		_hallOfFame.Add(CreateTier(4, ("Chi-Ha", [("Alice", 1, 400)])));
		_hallOfFame.Add(CreateTier(3, ("Type 2597 Chi-Ha", [("Bob", 2, 300)])));

		// Act.
		await _service.UpdateTanksAndTitles(_guildMock);

		// Assert.
		AssertHallOfFame("IV: Chi-Ha (Alice 400), Type 2597 Chi-Ha (Bob 300) | III: -");
	}

	/// <summary>
	/// The writes are: post the lowest tier again, move the tier above it, empty the new message, add the moved tanks to it, and
	/// remove them from their old message.
	/// </summary>
	[TestMethod]
	[DataRow(0, false)]
	[DataRow(1, false)]
	[DataRow(2, false)]
	[DataRow(3, false)]
	[DataRow(4, false)]
	[DataRow(0, true)]
	[DataRow(1, true)]
	[DataRow(2, true)]
	[DataRow(3, true)]
	[DataRow(4, true)]
	public async Task UpdateTanksAndTitles_LosesNoScoreAndFinishesLater_WhenAWriteFails(int writesBefore, bool isApplied)
	{
		// Arrange. The message of tier IX is full, so the tanks need another one.
		(string, (string, int, int)[])[] full = [.. Enumerable.Range(1, 15).Select(i => ($"Tank {i}", new[] { ($"Player{i}", 100 + i, 1000 + i) }))];
		_hallOfFame.Add(CreateTier(9, full));
		_hallOfFame.Add(CreateTier(8, (Moved, [("Alice", 1, 4000), ("Bob", 2, 3000)]), ("Lion", [("Carol", 3, 2000)])));
		_hallOfFame.Add(CreateTier(7, ("Tiger I", [("Dave", 4, 1000)])));
		List<string> before = ReadPlayers();
		_hallOfFame.FailWrite(writesBefore, isApplied);

		// Act.
		HofUpdateResult failed = await _service.UpdateTanksAndTitles(_guildMock);
		List<string> afterFailure = ReadPlayers();
		int perPlayer = (await _service.GetTankHofsPerPlayer(_guildMock)).Sum(player => player.Item2.Count);
		await _service.UpdateTanksAndTitles(_guildMock);
		await _service.UpdateTanksAndTitles(_guildMock);

		// Assert.
		Assert.AreEqual(1, failed.Failed);
		Assert.IsEmpty(before.Except(afterFailure), "Scores were lost.");
		Assert.IsLessThanOrEqualTo(before.Count + 1, perPlayer, "nlbe hof counts the scores of the moved tank twice."); // The Tiger I can be in tier VII twice, which counts once.
		CollectionAssert.AreEquivalent(before, ReadPlayers(), "A score is missing or listed twice.");
		Assert.Contains("| IX: T-34-3 (Alice 4000, Bob 3000) |", Describe());
	}

	[TestMethod]
	public async Task UpdateTanksAndTitles_KeepsTheTankInItsOldTier_WhenTheNewOneCannotBeEdited()
	{
		// Arrange.
		_hallOfFame.Add(CreateTier(9, ("E 50", [("Erin", 5, 1500)])));
		_hallOfFame.Add(CreateTier(8, (Moved, [("Alice", 1, 4000)])));
		_hallOfFame.RefusedMessages.Add(1);
		string before = Describe();

		// Act.
		HofUpdateResult result = await _service.UpdateTanksAndTitles(_guildMock);

		// Assert.
		AssertHallOfFame(before);
		Assert.AreEqual(1, result.Failed);
		Assert.AreEqual(0, result.Messages);
		Assert.IsEmpty(result.Moves);
	}

	[TestMethod]
	public async Task UpdateTanksAndTitles_FinishesWithoutDoubles_AfterTheOldTierCouldNotBeEdited()
	{
		// Arrange.
		_hallOfFame.Add(CreateTier(9, (Moved, [("Dave", 4, 3500), ("Erin", 5, 1000)])));
		_hallOfFame.Add(CreateTier(8, (Moved, [("Alice", 1, 4000), ("Bob", 2, 3000)])));
		_hallOfFame.RefusedMessages.Add(2);

		// Act.
		HofUpdateResult failed = await _service.UpdateTanksAndTitles(_guildMock);
		string afterFailure = Describe();
		_hallOfFame.RefusedMessages.Clear();
		HofUpdateResult result = await _service.UpdateTanksAndTitles(_guildMock);

		// Assert.
		Assert.AreEqual("IX: T-34-3 (Alice 4000, Dave 3500, Bob 3000) | VIII: T-34-3 (Alice 4000, Bob 3000)", afterFailure);
		Assert.AreEqual(1, failed.Failed);
		Assert.IsEmpty(failed.Moves);
		Assert.HasCount(1, result.Moves);
		Assert.AreEqual(1, result.Messages, "Only the old tier still has to change.");
		AssertHallOfFame("IX: T-34-3 (Alice 4000, Dave 3500, Bob 3000) | VIII: -");
	}

	#endregion

	#region MoveTanksToCurrentTier

	[TestMethod]
	public async Task MoveTanksToCurrentTier_MovesSeveralTanks_AndChangesNothingElse()
	{
		// Arrange. The Object 140 has an old name and the E 50 is listed twice: only nlbe updatehof corrects those.
		_hallOfFame.Add(CreateTier(10, ("Object 140", [("Frank", 6, 2500)])));
		_hallOfFame.Add(CreateTier(9, ("E 50", [("Erin", 5, 1500)]), ("Kampfpanzer 70", [("Dave", 4, 4500)])));
		_hallOfFame.Add(CreateTier(9, ("E 50", [("Erin", 5, 1500)])));
		_hallOfFame.Add(CreateTier(8, (Moved, [("Alice", 1, 4000), ("Bob", 2, 3000)]), ("Lion", [("Carol", 3, 2000)])));

		// Act.
		HofTierCheckResult result = await CheckAsync();
		HofTierCheckResult again = await CheckAsync();

		// Assert.
		HofTankMove[] expected = [new(9, 10, "Kpz 70", IsMerged: false), new(8, 9, Moved, IsMerged: false)];
		CollectionAssert.AreEqual(expected, result.Moves);
		Assert.AreEqual(HofTierCheckStatus.Checked, result.Status);
		Assert.IsEmpty(result.FailedMoves);
		Assert.IsEmpty(result.NotMoved);
		Assert.IsEmpty(again.Moves);
		AssertHallOfFame("X: Object 140 (Frank 2500), Kpz 70 (Dave 4500) | IX: E 50 (Erin 1500), T-34-3 (Alice 4000, Bob 3000) | IX: E 50 (Erin 1500) | VIII: Lion (Carol 2000)");
		await _backupStoreMock.Received(1).SaveAsync(Arg.Is<HofBackup>(backup => backup.Reason == HofBackup.TierMoveReason && backup.Messages.Count == 4));
		AssertLogged(LogLevel.Information, "Moved the tank T-34-3 in the Hall of Fame from tier 8 to tier 9");
	}

	[TestMethod]
	public async Task MoveTanksToCurrentTier_WritesNothing_WhenEveryTankIsInItsTier()
	{
		// Arrange. The old title and the old name stay.
		_hallOfFame.Add(new DiscordEmbedWrapper(new DiscordEmbedBuilder(CreateTier(9, ("E 50", [("Erin", 5, 1500)])).Inner) { Title = "Tier :nine:" }.Build()));
		_hallOfFame.Add(CreateTier(8, ("Unknown tank", [("Alice", 1, 4000)]), ("Chi-Ha", [("Bob", 2, 3000)])));
		_hallOfFame.FailWrite(0);

		// Act.
		HofTierCheckResult result = await CheckAsync();

		// Assert.
		Assert.AreEqual(HofTierCheckStatus.Checked, result.Status);
		Assert.IsEmpty(result.Moves);
		Assert.IsEmpty(result.NotMoved);
		Assert.AreEqual("Tier :nine:", _hallOfFame.Read()[1].Embeds[0].Title);
		await _backupStoreMock.DidNotReceiveWithAnyArgs().SaveAsync(default!);
	}

	[TestMethod]
	public async Task MoveTanksToCurrentTier_ReportsTheDroppedScores_WhenTheTankIsInBothTiers()
	{
		// Arrange.
		_hallOfFame.Add(CreateTier(9, (Moved, [("Alice", 1, 4000), ("Dave", 4, 2500), ("Erin", 5, 1000)])));
		_hallOfFame.Add(CreateTier(8, (Moved, [("Alice", 1, 4000), ("Bob", 2, 3000), ("Carol", 3, 2000)])));

		// Act.
		HofTierCheckResult result = await CheckAsync();

		// Assert.
		string[] dropped = ["Carol 2000", "Erin 1000"];
		CollectionAssert.AreEqual(dropped, DescribeAll(result.DroppedEntries));
		Assert.AreEqual(new HofTankMove(8, 9, Moved, IsMerged: true), result.Moves.Single());
		AssertHallOfFame("IX: T-34-3 (Alice 4000, Bob 3000, Dave 2500) | VIII: -");
	}

	[TestMethod]
	public async Task MoveTanksToCurrentTier_MovesNothing_WhenTheBackupFails()
	{
		// Arrange.
		_hallOfFame.Add(CreateTier(9));
		_hallOfFame.Add(CreateTier(8, (Moved, [("Alice", 1, 4000)])));
		_backupStoreMock.SaveAsync(Arg.Any<HofBackup>()).Returns(false);

		// Act.
		HofTierCheckResult result = await CheckAsync();

		// Assert.
		Assert.AreEqual(HofTierCheckStatus.BackupFailed, result.Status);
		Assert.AreEqual(new HofListedTank(Moved, 8, 9, 9), result.NotMoved.Single());
		AssertHallOfFame("IX: - | VIII: T-34-3 (Alice 4000)");
	}

	[TestMethod]
	[DataRow(9, null, DisplayName = "BlitzKit does not have the tank")]
	[DataRow(null, 9, DisplayName = "Wargaming does not have the tank")]
	[DataRow(9, 8, DisplayName = "BlitzKit has the old tier")]
	[DataRow(8, 9, DisplayName = "Wargaming has the old tier")]
	[DataRow(9, 0, DisplayName = "BlitzKit has no tier")]
	public async Task MoveTanksToCurrentTier_LeavesATankWithoutACertainTier_AndMovesTheOthers(int? wargamingTier, int? blitzKitTier)
	{
		// Arrange.
		_hallOfFame.Add(CreateTier(10));
		_hallOfFame.Add(CreateTier(9, ("Kpz 70", [("Dave", 4, 4500)])));
		_hallOfFame.Add(CreateTier(8, (Moved, [("Alice", 1, 4000)])));

		// Act.
		HofTierCheckResult result = await CheckAsync(CreateVehicle(1, Moved, wargamingTier, blitzKitTier), CreateVehicle(2, "Kpz 70", 10, 10));

		// Assert.
		Assert.AreEqual(HofTierCheckStatus.Checked, result.Status);
		Assert.AreEqual(new HofListedTank(Moved, 8, wargamingTier, blitzKitTier), result.NotMoved.Single());
		Assert.AreEqual("Kpz 70", result.Moves.Single().Tank);
		AssertHallOfFame("X: Kpz 70 (Dave 4500) | IX: - | VIII: T-34-3 (Alice 4000)");
	}

	[TestMethod]
	public async Task MoveTanksToCurrentTier_DoesNotReportATankInItsTier_WhenOnlyOneSourceHasIt()
	{
		// Arrange.
		_hallOfFame.Add(CreateTier(8, (Moved, [("Alice", 1, 4000)])));

		// Act.
		HofTierCheckResult result = await CheckAsync(CreateVehicle(1, Moved, null, 8));

		// Assert.
		Assert.IsEmpty(result.NotMoved);
	}

	[TestMethod]
	[DataRow(2, false)]
	[DataRow(1, true)]
	public async Task MoveTanksToCurrentTier_MovesNothing_WhenMoreTanksThanTheLimitAreInAnotherTier(int maxTanks, bool isTooMany)
	{
		// Arrange. The tank without a certain tier counts too.
		_hallOfFame.Add(CreateTier(10));
		_hallOfFame.Add(CreateTier(9, ("Kpz 70", [("Dave", 4, 4500)])));
		_hallOfFame.Add(CreateTier(8, (Moved, [("Alice", 1, 4000)])));
		string before = Describe();

		// Act.
		HofTierCheckResult result = await CheckAsync(maxTanks, CreateVehicle(1, Moved, null, 9), CreateVehicle(2, "Kpz 70", 10, 10));

		// Assert.
		Assert.AreEqual(isTooMany ? HofTierCheckStatus.TooManyTanks : HofTierCheckStatus.Checked, result.Status);
		Assert.HasCount(isTooMany ? 2 : 1, result.NotMoved);
		Assert.AreEqual(isTooMany, before == Describe());
		await _backupStoreMock.ReceivedWithAnyArgs(isTooMany ? 0 : 1).SaveAsync(default!);
	}

	[TestMethod]
	public async Task MoveTanksToCurrentTier_MovesNothing_WhenATierMessageCannotBeUsed()
	{
		// Arrange.
		_hallOfFame.Add(CreateTier(9), authorId: 99);
		_hallOfFame.Add(CreateTier(8, (Moved, [("Alice", 1, 4000)])));
		string before = Describe();

		// Act.
		HofTierCheckResult foreign = await CheckAsync();
		_hallOfFame.Add(new DiscordEmbedWrapper(new DiscordEmbedBuilder { Title = TierText.Format(7) }.AddField("Tiger I", "no entry").Build()));
		string withUnreadable = _hallOfFame.Read()[0].Embeds[0].Fields.Single().Value;
		_hallOfFame.Remove(1);
		HofTierCheckResult unreadable = await CheckAsync();

		// Assert.
		Assert.AreEqual(HofTierCheckStatus.ForeignMessages, foreign.Status);
		Assert.AreEqual(HofTierCheckStatus.UnreadableMessages, unreadable.Status);
		Assert.HasCount(1, foreign.NotMoved);
		Assert.HasCount(1, unreadable.NotMoved);
		Assert.Contains("VIII: T-34-3 (Alice 4000)", before);
		Assert.AreEqual("no entry", withUnreadable);
		await _backupStoreMock.DidNotReceiveWithAnyArgs().SaveAsync(default!);
	}

	[TestMethod]
	public async Task MoveTanksToCurrentTier_FinishesTheNextDay_WhenItFailedHalfway()
	{
		// Arrange. The old tier refuses the edit, so the tank is in both tiers then.
		_hallOfFame.Add(CreateTier(9, (Moved, [("Dave", 4, 3500), ("Erin", 5, 1000)])));
		_hallOfFame.Add(CreateTier(8, (Moved, [("Alice", 1, 4000), ("Bob", 2, 3000)])));
		_hallOfFame.RefusedMessages.Add(2);

		// Act.
		HofTierCheckResult failed = await CheckAsync();
		string afterFailure = Describe();
		_hallOfFame.RefusedMessages.Clear();
		HofTierCheckResult nextDay = await CheckAsync();

		// Assert.
		string[] dropped = ["Erin 1000"];
		Assert.AreEqual("IX: T-34-3 (Alice 4000, Dave 3500, Bob 3000) | VIII: T-34-3 (Alice 4000, Bob 3000)", afterFailure);
		Assert.IsEmpty(failed.Moves);
		Assert.AreEqual(new HofTankMove(8, 9, Moved, IsMerged: true), failed.FailedMoves.Single());
		CollectionAssert.AreEqual(dropped, DescribeAll(failed.DroppedEntries), "This score is gone now, so it must be reported now.");
		Assert.HasCount(1, nextDay.Moves);
		Assert.IsEmpty(nextDay.FailedMoves);
		Assert.IsEmpty(nextDay.DroppedEntries);
		AssertHallOfFame("IX: T-34-3 (Alice 4000, Dave 3500, Bob 3000) | VIII: -");
	}

	[TestMethod]
	public async Task MoveTanksToCurrentTier_ReportsNoDroppedScore_WhenTheNewTierCouldNotBeEdited()
	{
		// Arrange.
		_hallOfFame.Add(CreateTier(9, (Moved, [("Dave", 4, 3500), ("Erin", 5, 1000)])));
		_hallOfFame.Add(CreateTier(8, (Moved, [("Alice", 1, 4000), ("Bob", 2, 3000)])));
		_hallOfFame.RefusedMessages.Add(1);
		string before = Describe();

		// Act.
		HofTierCheckResult result = await CheckAsync();

		// Assert.
		AssertHallOfFame(before);
		Assert.HasCount(1, result.FailedMoves);
		Assert.IsEmpty(result.DroppedEntries);
	}

	[TestMethod]
	public async Task MoveTanksToCurrentTier_WaitsForACommand_ThatChangesTheHallOfFame()
	{
		// Arrange.
		_hallOfFame.Add(CreateTier(9));
		_hallOfFame.Add(CreateTier(8, (Moved, [("Alice", 1, 4000)])));
		TaskCompletionSource release = new();
		Task held = _hallOfFame.HoldWrite(release);

		// Act. The command is halfway when the daily check starts.
		Task<HofUpdateResult> command = _service.UpdateTanksAndTitles(_guildMock);
		await held;
		Task<HofTierCheckResult> check = CheckAsync();
		Task<HofEntryResult> upload = AddAsync("Bob", 2, 3000);
		bool isWaiting = !check.IsCompleted && !upload.IsCompleted;
		release.SetResult();
		HofUpdateResult commandResult = await command;
		HofTierCheckResult checkResult = await check;
		await upload;

		// Assert.
		Assert.IsTrue(isWaiting);
		Assert.HasCount(1, commandResult.Moves);
		Assert.IsEmpty(checkResult.Moves);
		AssertHallOfFame("IX: T-34-3 (Alice 4000, Bob 3000) | VIII: -");
	}

	[TestMethod]
	public async Task MoveTanksToCurrentTier_DoesNothing_WhenTheChannelIsMissing()
	{
		// Arrange.
		_guildMock.GetChannel(HallOfFameChannelId).Returns((IDiscordChannel?) null);

		// Act.
		HofTierCheckResult result = await CheckAsync();

		// Assert.
		Assert.IsEmpty(result.Moves);
		await _hallOfFame.Channel.DidNotReceiveWithAnyArgs().GetMessagesAsync(default);
	}

	#endregion

	#region AddEntry

	[TestMethod]
	[DataRow(9, DisplayName = "Listed in a higher tier")]
	[DataRow(8, DisplayName = "Listed in a lower tier")]
	public async Task AddEntry_DoesNotAcceptAReplay_ThatIsListedUnderAnotherTier(int tier)
	{
		// Arrange.
		_hallOfFame.Add(CreateTier(9, tier == 9 ? [(Moved, [("Alice", 1, 4000)])] : []));
		_hallOfFame.Add(CreateTier(8, tier == 8 ? [(Moved, [("Alice", 1, 4000)])] : []));
		string before = Describe();

		// Act.
		HofEntryResult result = await AddAsync("Alice", 1, 4000, tier: tier == 9 ? 8 : 9);

		// Assert.
		Assert.AreEqual(HofEntryStatus.AlreadyPresent, result.Status);
		AssertHallOfFame(before);
	}

	[TestMethod]
	public async Task AddEntry_AddsTheScoreToTheListInTheOldTier_WhenTheTankWasNotMovedYet()
	{
		// Arrange.
		_hallOfFame.Add(CreateTier(9));
		_hallOfFame.Add(CreateTier(8, (Moved, [("Alice", 1, 4000), ("Bob", 2, 3000), ("Carol", 3, 2000)])));

		// Act.
		HofEntryResult notGoodEnough = await AddAsync("Dave", 4, 2000);
		HofEntryResult added = await AddAsync("Erin", 5, 3500);

		// Assert.
		Assert.AreEqual(new HofEntryResult(HofEntryStatus.NotGoodEnough, LowestDamage: 2000), notGoodEnough);
		Assert.AreEqual(new HofEntryResult(HofEntryStatus.Added, Position: 2), added);
		AssertHallOfFame("IX: - | VIII: T-34-3 (Alice 4000, Erin 3500, Bob 3000)");
	}

	[TestMethod]
	public async Task AddEntry_JudgesTheScoreAgainstBothLists_WhenTheTankIsInTwoTiers()
	{
		// Arrange. Alice is in both lists, as after moving the tank failed halfway.
		_hallOfFame.Add(CreateTier(9, (Moved, [("Alice", 1, 4000), ("Dave", 4, 2500)])));
		_hallOfFame.Add(CreateTier(8, (Moved, [("Alice", 1, 4000), ("Bob", 2, 3000)])));

		// Act.
		HofEntryResult notGoodEnough = await AddAsync("Erin", 5, 2400);
		HofEntryResult added = await AddAsync("Frank", 6, 2800);
		await _service.UpdateTanksAndTitles(_guildMock);

		// Assert.
		Assert.AreEqual(new HofEntryResult(HofEntryStatus.NotGoodEnough, LowestDamage: 2500), notGoodEnough);
		Assert.AreEqual(new HofEntryResult(HofEntryStatus.Added, Position: 3), added);
		AssertHallOfFame("IX: T-34-3 (Alice 4000, Bob 3000, Frank 2800) | VIII: -");
	}

	[TestMethod]
	public async Task AddEntry_StartsAList_WhenAnotherTierOnlyHasATankWithOneOfItsOtherNames()
	{
		// Arrange. Two tanks can have the same other name, so that is not enough to add a score to a list in another tier.
		_hallOfFame.Add(CreateTier(4));
		_hallOfFame.Add(CreateTier(3, ("Chi-Ha", [("Alice", 1, 400)])));
		TankHof entry = new(CreateLink(2), "Bob", "Type 2597 Chi-Ha", 500, 4)
		{
			OtherTankNames = ["Chi-Ha"]
		};

		// Act.
		await _service.AddEntry(_guildMock, entry, $"{2:x32}");

		// Assert.
		AssertHallOfFame("IV: Type 2597 Chi-Ha (Bob 500) | III: Chi-Ha (Alice 400)");
	}

	[TestMethod]
	public async Task AddEntry_StillAddsTheScore_WhenAMessageOfAnotherTierCannotBeRead()
	{
		// Arrange.
		_hallOfFame.Add(CreateTier(9));
		_hallOfFame.Add(new DiscordEmbedWrapper(new DiscordEmbedBuilder { Title = TierText.Format(8) }.AddField(Moved, "no entry").Build()));

		// Act.
		HofEntryResult result = await AddAsync("Alice", 1, 4000);

		// Assert.
		Assert.AreEqual(HofEntryStatus.Added, result.Status);
		Assert.AreEqual("no entry", _hallOfFame.Read()[0].Embeds[0].Fields.Single().Value);
		AssertLogged(LogLevel.Warning, "of tier 8 could not be read");
	}

	[TestMethod]
	public async Task RestoreMissingEntries_UsesTheTierTheTankHasNow_ForAResultFromBeforeItMoved()
	{
		// Arrange.
		_hallOfFame.Add(CreateTier(9));
		_hallOfFame.Add(CreateTier(8));
		IDiscordMessage message = CreateResult(tier: 8);
		_masteryReplaysChannelMock.GetMessagesAsync(Arg.Any<int>()).Returns([message]);

		// Act.
		HofRestoreResult? result = await _service.RestoreMissingEntries(_guildMock);

		// Assert.
		Assert.AreEqual(1, result!.Restored);
		AssertHallOfFame("IX: T-34-3 (Alice 4000) | VIII: -");
	}

	#endregion

	private Task<HofTierCheckResult> CheckAsync(params WotbVehicle[] vehicles)
	{
		return CheckAsync(5, vehicles);
	}

	private Task<HofTierCheckResult> CheckAsync(int maxTanks, params WotbVehicle[] vehicles)
	{
		WotbVehicle[] all =
		[
			CreateVehicle(1, Moved, 9, 9), CreateVehicle(2, "Kpz 70", 10, 10, "Kampfpanzer 70"), CreateVehicle(3, "Lion", null, 8), CreateVehicle(4, "E 50", 9, 9),
			CreateVehicle(5, "Type 97 Chi-Ha", 3, 3, "Chi-Ha"), CreateVehicle(6, "Type 2597 Chi-Ha", 4, 4, "Chi-Ha"), CreateVehicle(7, "Obj. 140", 10, 10, "Object 140")
		];
		return _service.MoveTanksToCurrentTier(_guildMock, vehicles.Length > 0 ? vehicles : all, maxTanks);
	}

	private static WotbVehicle CreateVehicle(long id, string name, int? wargamingTier, int? blitzKitTier, params string[] aliases)
	{
		return new WotbVehicle
		{
			TankId = id,
			Name = name,
			Tier = wargamingTier ?? blitzKitTier ?? 0,
			WargamingTier = wargamingTier,
			BlitzKitTier = blitzKitTier,
			Aliases = aliases
		};
	}

	private Task<HofEntryResult> AddAsync(string player, int replay, int damage, int tier = 9)
	{
		return _service.AddEntry(_guildMock, new TankHof(CreateLink(replay), player, Moved, damage, tier), $"{replay:x32}");
	}

	private static IDiscordMessage CreateResult(int tier)
	{
		IDiscordUser author = Substitute.For<IDiscordUser>();
		author.Id.Returns(BotUserId);
		IDiscordMessage message = Substitute.For<IDiscordMessage>();
		message.Author.Returns(author);
		message.CreationTimestamp.Returns(BotJoinedAt.AddDays(1));
		string description = $"Link: [Replay]({CreateLink(1)})\nSpeler: Alice\nTank: {Moved}\nTier: {TierText.ToRoman(tier)}\nDamage: 4000\nPositie in HOF: 1";
		message.Embeds.Returns([new DiscordEmbedWrapper(new DiscordEmbedBuilder { Title = "Resultaat", Description = description }.Build())]);
		return message;
	}

	private static DiscordEmbedWrapper CreateTier(int tier, params (string Tank, (string Player, int Replay, int Damage)[] Entries)[] tanks)
	{
		DiscordEmbedBuilder builder = new()
		{
			Title = TierText.Format(tier)
		};

		foreach ((string tank, (string Player, int Replay, int Damage)[] entries) in tanks)
		{
			builder.AddField(tank, string.Join('\n', entries.Select((entry, index) => $"{index + 1}. [{entry.Player}]({CreateLink(entry.Replay)}) `{entry.Damage} dmg`")));
		}

		return new DiscordEmbedWrapper(builder.Build());
	}

	private static string CreateLink(int replay)
	{
		return $"{LinkBase}{replay:x32}/";
	}

	private List<string> ReadPlayers()
	{
		return [.. ReadMessages().SelectMany(message => message.Tanks).SelectMany(tank => tank.Item2).Select(entry => entry.Speler)];
	}

	private static string[] DescribeAll(IEnumerable<TankHof> entries)
	{
		return [.. entries.Select(entry => $"{entry.Speler} {entry.Damage}")];
	}

	/// <summary>
	/// The whole Hall of Fame on one line, as <c>IX: tank (player damage, player damage), tank (...) | VIII: -</c>.
	/// </summary>
	private string Describe()
	{
		return string.Join(" | ", ReadMessages().Select(message =>
			$"{message.Title["Tier ".Length..]}: {(message.Tanks.Count == 0 ? "-" : string.Join(", ", message.Tanks.Select(tank => $"{tank.Item1} ({string.Join(", ", DescribeAll(tank.Item2))})")))}"));
	}

	private IEnumerable<(string Title, List<Tuple<string, List<TankHof>>> Tanks)> ReadMessages()
	{
		return _hallOfFame.Read().Reverse().Select(message => (message.Embeds[0].Title, HallOfFameService.ConvertHOFMessageToTupleListAsync(message, 0) ?? []));
	}

	private void AssertHallOfFame(string expected)
	{
		Assert.AreEqual(expected, Describe());
	}

	private void AssertLogged(LogLevel level, string text)
	{
		string[] entries = [.. _loggerMock.ReceivedCalls()
			.Where(call => call.GetMethodInfo().Name == nameof(ILogger.Log) && Equals(call.GetArguments()[0], level))
			.Select(call => call.GetArguments()[2]!.ToString()!)];
		Assert.IsTrue(entries.Any(entry => entry.Contains(text, StringComparison.Ordinal)), $"Not logged: {text}. Logged: {string.Join(" | ", entries)}");
	}
}
