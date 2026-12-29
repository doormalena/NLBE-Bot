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
/// Discord refuses a message with more than 6,000 characters. The Hall of Fame must stay below that, without losing or doubling a score.
/// </summary>
[TestClass]
public class HallOfFameLimitTests
{
	private const ulong BotUserId = 1;
	private const ulong HallOfFameChannelId = 100;
	private const string LinkBase = "https://replays.wotinspector.com/en/blitz/view/";
	private const string LongQuery = "?battle_type=1&map_id=2&mastery=4&player=example&vehicle=12345&victory=1&time=123456";
	private const string NewTank = "New tank";
	private static readonly int[] Tier8 = [8];
	private static readonly int[] Tier9 = [9];
	private static readonly int[] Tiers9And8 = [9, 8];
	private static readonly int[] Tiers8And9 = [8, 9];

	private DiscordClient _realDiscordClient = null!;
	private IDiscordGuild _guildMock = null!;
	private IVehiclesRepository _vehiclesRepositoryMock = null!;
	private ILogger<HallOfFameService> _loggerMock = null!;
	private FakeHallOfFameChannel _hallOfFame = null!;
	private HallOfFameService _service = null!;
	private int _lastReplay;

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
		_vehiclesRepositoryMock = Substitute.For<IVehiclesRepository>();
		_loggerMock = Substitute.For<ILogger<HallOfFameService>>();
		IMessageService messageServiceMock = Substitute.For<IMessageService>();
		messageServiceMock.CreateStandardEmbed(default!, default!, default).ReturnsForAnyArgs(call => new DiscordEmbedWrapper(
			new DiscordEmbedBuilder { Title = call.ArgAt<string>(0), Description = call.ArgAt<string>(1) }.Build()));
		IHofBackupStore backupStoreMock = Substitute.For<IHofBackupStore>();
		backupStoreMock.SaveAsync(Arg.Any<HofBackup>()).Returns(true);

		BotOptions options = new()
		{
			BotUserId = BotUserId,
			ChannelIds = new()
			{
				HallOfFame = HallOfFameChannelId
			}
		};
		_service = new HallOfFameService(_loggerMock, Options.Create(options), new DiscordMessageUtils(discordClientMock), messageServiceMock,
										 Substitute.For<IReplayService>(), _vehiclesRepositoryMock, backupStoreMock);
	}

	[TestCleanup]
	public void Cleanup()
	{
		_realDiscordClient.Dispose();
	}

	[TestMethod]
	public async Task AddEntry_AddsTheNewTankToTheSameMessage_WhenOnlyOldLongLinksFillIt()
	{
		// Arrange.
		_hallOfFame.Add(CreateTier(8, tanks: 9, length: 5990, query: LongQuery));
		List<string> before = ReadScores(8);

		// Act.
		HofEntryResult result = await AddAsync(NewTank, 5000);

		// Assert.
		Assert.AreEqual(HofEntryStatus.Added, result.Status);
		IDiscordEmbed embed = _hallOfFame.Read().Single().Embeds[0];
		Assert.IsFalse(embed.Fields.Any(field => field.Value.Contains('?')), "The links still have their query.");
		AssertScores(8, [.. before, $"{NewTank}: Newcomer 5000"]);
	}

	[TestMethod]
	[DataRow(6000, 1, DisplayName = "Exactly at the limit")]
	[DataRow(6001, 2, DisplayName = "One character over the limit")]
	public async Task AddEntry_PutsTheNewTankInAnotherMessage_OnlyWhenItDoesNotFit(int length, int expectedMessages)
	{
		// Arrange.
		int newTankLength = NewTank.Length + CreateLine(1, "Newcomer", CreateLink(0), 5000).Length;
		_hallOfFame.Add(CreateTier(8, tanks: 14, length: length - newTankLength));
		List<string> before = ReadScores(8);

		// Act.
		HofEntryResult result = await AddAsync(NewTank, 5000);

		// Assert.
		Assert.AreEqual(HofEntryStatus.Added, result.Status);
		AssertTiers([.. Enumerable.Repeat(8, expectedMessages)]);
		AssertScores(8, [.. before, $"{NewTank}: Newcomer 5000"]);
	}

	[TestMethod]
	public async Task AddEntry_StartsANewMessage_WhenTheTierAlreadyHas15Tanks()
	{
		// Arrange.
		_hallOfFame.Add(CreateTier(8, tanks: 15, length: 5800));
		List<string> before = ReadScores(8);

		// Act.
		await AddAsync(NewTank, 5000);

		// Assert.
		AssertTiers(8, 8);
		AssertScores(8, [.. before, $"{NewTank}: Newcomer 5000"]);
	}

	[TestMethod]
	public async Task AddEntry_MovesATankToTheOtherMessageOfTheTier_WhenAListedTankGetsLonger()
	{
		// Arrange.
		_hallOfFame.Add(CreateTier(8, tanks: 14, length: 5950, entriesOfFirstTank: 2));
		_hallOfFame.Add(CreateTier(8, tanks: 2, length: 900, name: "Other"));
		_hallOfFame.Add(CreateTier(7, tanks: 14, length: 5950));
		string tank = FirstTank(8);
		List<string> before = ReadScores(8);

		// Act.
		HofEntryResult result = await AddAsync(tank, 9000);

		// Assert.
		Assert.AreEqual(HofEntryStatus.Added, result.Status);
		Assert.AreEqual(1, result.Position);
		AssertTiers(8, 8, 7);
		AssertScores(8, [.. before, $"{tank}: Newcomer 9000"]);
		Assert.HasCount(3, _service.GetTierMessages(8, _hallOfFame.Read())[1].Embeds[0].Fields);
	}

	[TestMethod]
	public async Task AddEntry_CreatesAMessageBelowTheTier_WhenNoMessageHasRoomForTheTankToMove()
	{
		// Arrange.
		ArrangeFullTier8AboveOtherTiers();
		string tank = FirstTank(8);
		List<string> tier8 = ReadScores(8);
		List<string> tier7 = ReadScores(7);
		List<string> tier6 = ReadScores(6);

		// Act.
		HofEntryResult result = await AddAsync(tank, 9000);

		// Assert.
		Assert.AreEqual(HofEntryStatus.Added, result.Status);
		AssertTiers(8, 8, 7, 6);
		AssertScores(8, [.. tier8, $"{tank}: Newcomer 9000"]);
		AssertScores(7, tier7);
		AssertScores(6, tier6);
	}

	/// <summary>
	/// The writes are: post the lowest tier again, move the tier above it, empty the new message, add the moved tank to it, and
	/// change the full message.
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
	public async Task AddEntry_LosesNoScoreAndRecovers_WhenAWriteFails(int writesBefore, bool isApplied)
	{
		// Arrange.
		ArrangeFullTier8AboveOtherTiers();
		string tank = FirstTank(8);
		List<string> tier8 = ReadScores(8);
		List<string> tier7 = ReadScores(7);
		List<string> tier6 = ReadScores(6);
		TankHof entry = CreateEntry(tank, 9000);
		_hallOfFame.FailWrite(writesBefore, isApplied);

		// Act.
		HofEntryResult failed = await AddAsync(entry);
		List<string> tier8AfterFailure = ReadScores(8);
		List<string> tier7AfterFailure = ReadScores(7);
		List<string> tier6AfterFailure = ReadScores(6);
		List<string> perPlayerAfterFailure = await ReadScoresPerPlayer();
		HofEntryResult retried = await AddAsync(entry);

		// Assert.
		Assert.AreNotEqual(HofEntryStatus.Added, failed.Status);
		Assert.IsEmpty(tier8.Except(tier8AfterFailure), "Scores of tier VIII were lost.");
		Assert.IsEmpty(tier7.Except(tier7AfterFailure), "Scores of tier VII were lost.");
		Assert.IsEmpty(tier6.Except(tier6AfterFailure), "Scores of tier VI were lost.");
		Assert.HasCount(perPlayerAfterFailure.Count, perPlayerAfterFailure.Distinct(), "nlbe hof counts a score twice.");
		Assert.AreEqual(isApplied && writesBefore == 4 ? HofEntryStatus.AlreadyPresent : HofEntryStatus.Added, retried.Status);
		AssertScores(8, [.. tier8, $"{tank}: Newcomer 9000"]);
	}

	[TestMethod]
	public async Task AddEntry_RemovesATankThatIsListedTwice_AndKeepsTheMostCompleteOne()
	{
		// Arrange. The first message still has the tank without its best score.
		_hallOfFame.Add(CreateEmbed(8, ("Tiger II", [("Bob", 2, 3000), ("Carol", 3, 2000), ("Dave", 4, 1000)]), ("Lion", [("Erin", 5, 1500)])));
		_hallOfFame.Add(CreateEmbed(8, ("Tiger II", [("Alice", 1, 4000), ("Bob", 2, 3000), ("Carol", 3, 2000)])));

		// Act.
		await AddAsync(NewTank, 5000);

		// Assert.
		AssertScores(8, ["Tiger II: Alice 4000", "Tiger II: Bob 3000", "Tiger II: Carol 2000", "Lion: Erin 1500", $"{NewTank}: Newcomer 5000"]);
	}

	[TestMethod]
	public async Task AddEntry_LeavesATankThatIsListedTwice_WhenBothHaveTheirOwnScores()
	{
		// Arrange.
		_hallOfFame.Add(CreateEmbed(8, ("Tiger II", [("Alice", 1, 4000)])));
		_hallOfFame.Add(CreateEmbed(8, ("Tiger II", [("Bob", 2, 3000)])));

		// Act.
		await AddAsync(NewTank, 5000);

		// Assert.
		AssertScores(8, ["Tiger II: Alice 4000", "Tiger II: Bob 3000", $"{NewTank}: Newcomer 5000"]);
	}

	[TestMethod]
	public async Task AddEntry_ChangesNothing_WhenATankThatIsListedTwiceCannotBeRemoved()
	{
		// Arrange.
		_hallOfFame.Add(CreateEmbed(8, ("Tiger II", [("Alice", 1, 4000)])));
		_hallOfFame.Add(CreateEmbed(8, ("Tiger II", [("Alice", 1, 4000)])));
		_hallOfFame.FailWrite(writesBefore: 0);

		// Act.
		HofEntryResult result = await AddAsync(NewTank, 5000);

		// Assert.
		Assert.AreEqual(HofEntryStatus.EditFailed, result.Status);
		AssertScores(8, ["Tiger II: Alice 4000", "Tiger II: Alice 4000"]);
	}

	[TestMethod]
	public async Task AddEntry_LogsTheTierLengthAndLimit_WhenTheMessageIsAlmostFull()
	{
		// Arrange.
		_hallOfFame.Add(CreateTier(8, tanks: 14, length: 5700));

		// Act.
		await AddAsync(NewTank, 5000);

		// Assert.
		int length = FakeHallOfFameChannel.GetLength(_hallOfFame.Read().Single().Embeds[0]);
		AssertLogged(LogLevel.Information, $"tier 8 is almost full: {length} of 6000 characters");
	}

	[TestMethod]
	public async Task AddEntry_LogsTheTierLengthAndLimit_WhenATankIsMoved()
	{
		// Arrange.
		_hallOfFame.Add(CreateTier(8, tanks: 14, length: 5990, entriesOfFirstTank: 2));

		// Act.
		await AddAsync(FirstTank(8), 9000);

		// Assert.
		AssertLogged(LogLevel.Information, "of tier 8 would get 6097 of 6000 characters");
	}

	[TestMethod]
	public async Task UpdateTanksAndTitles_KeepsEveryScore_WhenALongerNameDoesNotFit()
	{
		// Arrange. Both tiers need a new message, which moves the tiers below it.
		foreach (int tier in Tiers9And8)
		{
			_hallOfFame.Add(CreateTier(tier, tanks: 14, length: 5995));
		}

		_hallOfFame.Add(CreateTier(7, tanks: 2, length: 900));
		string tank9 = FirstTank(9);
		string tank8 = FirstTank(8);
		_vehiclesRepositoryMock.GetAllAsync().Returns(new Dictionary<string, WotbVehicle>
		{
			["1"] = new() { TankId = 1, Name = "Longer " + tank9, Tier = 9, Aliases = [tank9] },
			["2"] = new() { TankId = 2, Name = "Longer " + tank8, Tier = 8, Aliases = [tank8] }
		});
		List<string> tier9 = [.. ReadScores(9).Select(score => score.Replace(tank9 + ":", $"Longer {tank9}:"))];
		List<string> tier8 = [.. ReadScores(8).Select(score => score.Replace(tank8 + ":", $"Longer {tank8}:"))];
		List<string> tier7 = ReadScores(7);

		// Act.
		HofUpdateResult result = await _service.UpdateTanksAndTitles(_guildMock);

		// Assert.
		Assert.AreEqual(0, result.Failed);
		Assert.AreEqual(2, result.Messages);
		CollectionAssert.AreEqual(Tiers9And8, result.Renames.Select(rename => rename.Tier).ToArray());
		AssertTiers(9, 9, 8, 8, 7);
		AssertScores(9, tier9);
		AssertScores(8, tier8);
		AssertScores(7, tier7);
	}

	[TestMethod]
	[DataRow("Lion", DisplayName = "Nothing to rename")]
	[DataRow("Löwe", DisplayName = "Both have the old name")]
	public async Task UpdateTanksAndTitles_RemovesTheTanksThatAreListedTwice_WithoutWaitingForAReplay(string name)
	{
		// Arrange.
		ArrangeTanksInTwoMessages(name);

		// Act.
		HofUpdateResult preview = await _service.UpdateTanksAndTitles(_guildMock, preview: true);
		List<string> afterPreview = ReadScores(8);
		HofUpdateResult result = await _service.UpdateTanksAndTitles(_guildMock);
		HofUpdateResult again = await _service.UpdateTanksAndTitles(_guildMock);

		// Assert.
		HofDoubleTank[] expected = [new(8, "Tiger II"), new(8, "Lion")];
		Assert.HasCount(10, afterPreview, "The preview changed something.");
		AssertScores(8, ["Lion: Alice 4000", "Lion: Bob 3000", "Lion: Carol 2000", "Tiger II: Dave 1500", "T34: Frank 1200", "Panther II: Grace 1100", "Panther II: Heidi 1050"]);
		CollectionAssert.AreEquivalent(expected, preview.DoubleTanks);
		CollectionAssert.AreEquivalent(expected, result.DoubleTanks);
		Assert.AreEqual("Erin", preview.DroppedEntries.Single().Speler);
		Assert.AreEqual("Erin", result.DroppedEntries.Single().Speler);
		Assert.AreEqual(2, result.Messages);
		Assert.AreEqual(0, again.Messages);
		AssertLogged(LogLevel.Information, "Removed the double tank Lion of tier 8");
	}

	[TestMethod]
	[DataRow(0)]
	[DataRow(1)]
	public async Task UpdateTanksAndTitles_LosesNoScoreAndFinishesLater_WhenRemovingADoubleTankFails(int writesBefore)
	{
		// Arrange.
		ArrangeTanksInTwoMessages("Löwe");
		string[] best = ["Alice 4000", "Bob 3000", "Carol 2000", "Dave 1500", "Frank 1200", "Grace 1100", "Heidi 1050"];
		_hallOfFame.FailWrite(writesBefore);

		// Act.
		HofUpdateResult failed = await _service.UpdateTanksAndTitles(_guildMock);
		List<string> afterFailure = [.. ReadScores(8).Select(score => score.Split(": ")[1])];
		await _service.UpdateTanksAndTitles(_guildMock);

		// Assert.
		Assert.AreEqual(1, failed.Failed);
		Assert.HasCount(1, failed.DoubleTanks);
		Assert.IsEmpty(best.Except(afterFailure), "Scores were lost.");
		AssertScores(8, ["Lion: Alice 4000", "Lion: Bob 3000", "Lion: Carol 2000", "Tiger II: Dave 1500", "T34: Frank 1200", "Panther II: Grace 1100", "Panther II: Heidi 1050"]);
	}

	[TestMethod]
	[DataRow("Löwe", "Lion")]
	[DataRow("Lion", "Löwe")]
	public async Task UpdateTanksAndTitles_RemovesADoubleTank_ThatHasAnotherNameInTheOtherMessage(string completeName, string copyName)
	{
		// Arrange.
		ArrangeOtherNames();
		_hallOfFame.Add(CreateEmbed(8, (completeName, [("Alice", 1, 4000), ("Bob", 2, 3000)])));
		_hallOfFame.Add(CreateEmbed(8, (copyName, [("Bob", 2, 3000)])));

		// Act.
		HofUpdateResult result = await _service.UpdateTanksAndTitles(_guildMock);

		// Assert.
		Assert.AreEqual(new HofDoubleTank(8, "Lion"), result.DoubleTanks.Single());
		Assert.IsEmpty(result.NotRenamed);
		AssertScores(8, ["Lion: Alice 4000", "Lion: Bob 3000"]);
	}

	[TestMethod]
	public async Task UpdateTanksAndTitles_LeavesATankThatIsListedTwice_WhenBothHaveTheirOwnScores()
	{
		// Arrange.
		ArrangeOtherNames();
		_hallOfFame.Add(CreateEmbed(8, ("Tiger II", [("Alice", 1, 4000)])));
		_hallOfFame.Add(CreateEmbed(8, ("Tiger II", [("Bob", 2, 3000)])));

		// Act.
		HofUpdateResult result = await _service.UpdateTanksAndTitles(_guildMock);

		// Assert.
		Assert.AreEqual(0, result.Messages);
		Assert.IsEmpty(result.DoubleTanks);
		AssertScores(8, ["Tiger II: Alice 4000", "Tiger II: Bob 3000"]);
	}

	[TestMethod]
	public async Task RestoreBackup_PutsBackTheLongLinks_OfAFullMessageInAnOldBackup()
	{
		// Arrange.
		DiscordEmbedWrapper old = CreateTier(8, tanks: 9, length: 6000, query: LongQuery);
		HofBackup backup = new(DateTimeOffset.UnixEpoch, "test",
			[new HofBackupMessage(1, old.Title, string.Empty, [.. old.Fields.Select(field => new HofBackupField(field.Name, field.Value, field.Inline))])]);
		_hallOfFame.Add(old);
		await AddAsync(NewTank, 5000); // Shortens the links.

		// Act.
		HofBackupResult result = await _service.RestoreBackup(_guildMock, backup);
		HofBackupResult again = await _service.RestoreBackup(_guildMock, backup);
		HofEntryResult added = await AddAsync(NewTank, 5000);

		// Assert.
		Assert.AreEqual(0, result.Failed);
		Assert.AreEqual(1, result.Messages);
		Assert.AreEqual("Newcomer", result.LostEntries.Single().Speler);
		Assert.AreEqual(0, again.Messages);
		Assert.AreEqual(HofEntryStatus.Added, added.Status);
	}

	[TestMethod]
	public async Task RestoreBackup_LogsTheTierLengthAndLimit_WhenDiscordRefusesTheMessage()
	{
		// Arrange.
		_hallOfFame.Add(CreateTier(8, tanks: 1, length: 500));
		_hallOfFame.RefusedMessages.Add(1);
		HofBackup backup = new(DateTimeOffset.UnixEpoch, "test", [new HofBackupMessage(1, "Tier VIII", "Text", [])]);

		// Act.
		HofBackupResult result = await _service.RestoreBackup(_guildMock, backup);

		// Assert.
		Assert.AreEqual(1, result.Failed);
		AssertLogged(LogLevel.Error, "(Tier VIII, 13 of 6000 characters)");
	}

	[TestMethod]
	public async Task RenamePlayer_KeepsEveryScore_WhenTheLongerNameDoesNotFit()
	{
		// Arrange.
		foreach (int tier in Tiers9And8)
		{
			_hallOfFame.Add(CreateTier(tier, tanks: 14, length: 5995, player: "Alice"));
		}

		_hallOfFame.Add(CreateTier(7, tanks: 2, length: 900));
		List<string> tier9 = [.. ReadScores(9).Select(score => score.Replace("Alice", "AliceWithALongerName"))];
		List<string> tier8 = [.. ReadScores(8).Select(score => score.Replace("Alice", "AliceWithALongerName"))];
		List<string> tier7 = ReadScores(7);

		// Act.
		HofPlayerChange change = await _service.RenamePlayer(_hallOfFame.Channel, "Alice", "AliceWithALongerName");

		// Assert.
		Assert.IsEmpty(change.FailedTiers);
		CollectionAssert.AreEqual(Tiers8And9, change.ChangedTiers.ToArray());
		AssertTiers(9, 9, 8, 8, 7);
		AssertScores(9, tier9);
		AssertScores(8, tier8);
		AssertScores(7, tier7);
	}

	[TestMethod]
	public async Task RenamePlayer_ListsEveryScoreOnce_WhenItRunsAgainAfterAFailureHalfway()
	{
		// Arrange. The writes are: create a message, add the moved tank to it, and change the full message.
		_hallOfFame.Add(CreateTier(8, tanks: 14, length: 5995, player: "Alice"));
		List<string> expected = [.. ReadScores(8).Select(score => score.Replace("Alice", "AliceWithALongerName"))];
		_hallOfFame.FailWrite(writesBefore: 2);

		// Act.
		HofPlayerChange failed = await _service.RenamePlayer(_hallOfFame.Channel, "Alice", "AliceWithALongerName");
		HofPlayerChange retried = await _service.RenamePlayer(_hallOfFame.Channel, "Alice", "AliceWithALongerName");

		// Assert.
		CollectionAssert.AreEqual(Tier8, failed.FailedTiers.ToArray());
		CollectionAssert.AreEqual(Tier8, retried.ChangedTiers.ToArray());
		AssertScores(8, expected);
	}

	[TestMethod]
	[DataRow(true)]
	[DataRow(false)]
	public async Task RemovePlayerAndRenamePlayer_ReportTheTierThatFailed_WhenDiscordRefusesOneOfTheEdits(bool isRemoval)
	{
		// Arrange. Tier VIII has two messages, of which one fails.
		_hallOfFame.Add(CreateEmbed(9, ("E 50", [("Alice", 1, 4000)])));
		_hallOfFame.Add(CreateEmbed(8, ("Tiger II", [("Alice", 2, 3000)])));
		_hallOfFame.Add(CreateEmbed(8, ("Lion", [("Alice", 3, 2000)])));
		_hallOfFame.RefusedMessages.Add(2);

		// Act.
		HofPlayerChange change = isRemoval
			? await _service.RemovePlayer(_hallOfFame.Channel, "Alice")
			: await _service.RenamePlayer(_hallOfFame.Channel, "Alice", "Eve");

		// Assert.
		CollectionAssert.AreEqual(Tier9, change.ChangedTiers.ToArray());
		CollectionAssert.AreEqual(Tier8, change.FailedTiers.ToArray());
		AssertScores(9, isRemoval ? [] : ["E 50: Eve 4000"]);
		AssertScores(8, isRemoval ? ["Tiger II: Alice 3000"] : ["Tiger II: Alice 3000", "Lion: Eve 2000"]);
		AssertLogged(LogLevel.Error, "of 6000 characters");
	}

	[TestMethod]
	public async Task EditHOFMessage_ReportsTheFailure_WhenTheMaintenanceReactionFailsToo()
	{
		// Arrange.
		_hallOfFame.Add(CreateTier(8, tanks: 1, length: 500));
		_hallOfFame.RefusedMessages.Add(1);
		IDiscordMessage message = _hallOfFame.Read().Single();
		message.CreateReactionAsync(Arg.Any<IDiscordEmoji>()).ThrowsAsync(new HttpRequestException("offline"));

		// Act.
		bool isEdited = await _service.EditHOFMessage(message, HallOfFameService.ConvertHOFMessageToTupleListAsync(message, 8));

		// Assert.
		Assert.IsFalse(isEdited);
		AssertLogged(LogLevel.Warning, "maintenance reaction");
	}

	private void ArrangeFullTier8AboveOtherTiers()
	{
		_hallOfFame.Add(CreateTier(8, tanks: 14, length: 5950, entriesOfFirstTank: 2));
		_hallOfFame.Add(CreateTier(7, tanks: 14, length: 5950));
		_hallOfFame.Add(CreateTier(6, tanks: 3, length: 1500));
	}

	/// <summary>
	/// The second message has an old copy of the first two tanks: one without the scores that were added since, and one that is the same.
	/// </summary>
	private void ArrangeTanksInTwoMessages(string name)
	{
		ArrangeOtherNames();
		_hallOfFame.Add(CreateEmbed(8, (name, [("Alice", 1, 4000), ("Bob", 2, 3000), ("Carol", 3, 2000)]), ("Tiger II", [("Dave", 4, 1500)]), ("Panther II", [("Grace", 7, 1100), ("Heidi", 8, 1050)])));
		_hallOfFame.Add(CreateEmbed(8, (name, [("Alice", 1, 4000), ("Erin", 5, 1000)]), ("Tiger II", [("Dave", 4, 1500)]), ("T34", [("Frank", 6, 1200)])));
	}

	private void ArrangeOtherNames()
	{
		_vehiclesRepositoryMock.GetAllAsync().Returns(new Dictionary<string, WotbVehicle>
		{
			["1"] = new() { TankId = 1, Name = "Lion", Tier = 8, Aliases = ["Löwe"] }
		});
	}

	private Task<HofEntryResult> AddAsync(string tank, int damage)
	{
		return AddAsync(CreateEntry(tank, damage));
	}

	private Task<HofEntryResult> AddAsync(TankHof entry)
	{
		return _service.AddEntry(_guildMock, entry, entry.Link.Split('/')[^2]);
	}

	private TankHof CreateEntry(string tank, int damage)
	{
		return new TankHof(CreateLink(++_lastReplay), "Newcomer", tank, damage, 8);
	}

	private string FirstTank(int tier)
	{
		return _service.GetTierMessages(tier, _hallOfFame.Read())[0].Embeds[0].Fields[0].Name;
	}

	/// <summary>
	/// Every score in the messages of the tier, as <c>tank: player damage</c>.
	/// </summary>
	private List<string> ReadScores(int tier)
	{
		return [.. _service.GetTierMessages(tier, _hallOfFame.Read())
			.SelectMany(message => HallOfFameService.ConvertHOFMessageToTupleListAsync(message, tier) ?? [])
			.SelectMany(tank => tank.Item2.Select(entry => $"{tank.Item1}: {entry.Speler} {entry.Damage}"))];
	}

	private async Task<List<string>> ReadScoresPerPlayer()
	{
		return [.. (await _service.GetTankHofsPerPlayer(_guildMock)).SelectMany(player => player.Item2).Select(entry => entry.Link)];
	}

	private void AssertScores(int tier, IEnumerable<string> expected)
	{
		List<string> actual = ReadScores(tier);
		CollectionAssert.AreEquivalent(expected.ToList(), actual, $"Tier {tier} has: {string.Join(", ", actual)}.");
	}

	private void AssertTiers(params int[] expected)
	{
		string[] actual = [.. _hallOfFame.Read().Reverse().Select(message => message.Embeds[0].Title)];
		CollectionAssert.AreEqual(expected.Select(TierText.Format).ToArray(), actual, $"The channel has: {string.Join(", ", actual)}.");
	}

	private void AssertLogged(LogLevel level, string text)
	{
		string[] entries = [.. _loggerMock.ReceivedCalls()
			.Where(call => call.GetMethodInfo().Name == nameof(ILogger.Log) && Equals(call.GetArguments()[0], level))
			.Select(call => call.GetArguments()[2]!.ToString()!)];
		Assert.IsTrue(entries.Any(entry => entry.Contains(text, StringComparison.Ordinal)), $"Not logged: {text}. Logged: {string.Join(" | ", entries)}");
	}

	/// <summary>
	/// A tier message of exactly the given length; the names of the tanks are made longer to reach it.
	/// </summary>
	private DiscordEmbedWrapper CreateTier(int tier, int tanks, int length, string query = "", int entriesOfFirstTank = 3, string? player = null, string name = "Tank")
	{
		List<(string Name, string Value)> fields = [];

		for (int tank = 1; tank <= tanks; tank++)
		{
			int entries = tank == 1 ? entriesOfFirstTank : 3;
			IEnumerable<string> lines = Enumerable.Range(1, entries)
				.Select(place => CreateLine(place, player ?? $"Player{tier:00}{tank:00}{place}", CreateLink(++_lastReplay) + query, 5000 - (place * 1000) + tank));
			fields.Add(($"{name} {tier}-{tank:00}", string.Join('\n', lines)));
		}

		int missing = length - TierText.Format(tier).Length - fields.Sum(field => field.Name.Length + field.Value.Length);
		DiscordEmbedBuilder builder = new()
		{
			Title = TierText.Format(tier)
		};

		for (int i = 0; i < fields.Count; i++)
		{
			int padding = (missing / fields.Count) + (i < missing % fields.Count ? 1 : 0);
			builder.AddField(fields[i].Name + new string('x', padding), fields[i].Value);
		}

		DiscordEmbedWrapper embed = new(builder.Build());
		Assert.AreEqual(length, FakeHallOfFameChannel.GetLength(embed), "The test data has another length.");
		return embed;
	}

	private static DiscordEmbedWrapper CreateEmbed(int tier, params (string Tank, (string Player, int Replay, int Damage)[] Entries)[] tanks)
	{
		DiscordEmbedBuilder builder = new()
		{
			Title = TierText.Format(tier)
		};

		foreach ((string tank, (string Player, int Replay, int Damage)[] entries) in tanks)
		{
			builder.AddField(tank, string.Join('\n', entries.Select((entry, index) => CreateLine(index + 1, entry.Player, CreateLink(entry.Replay + 1000), entry.Damage))));
		}

		return new DiscordEmbedWrapper(builder.Build());
	}

	private static string CreateLine(int place, string player, string link, int damage)
	{
		return $"{place}. [{player}]({link}) `{damage} dmg`";
	}

	private static string CreateLink(int replay)
	{
		return $"{LinkBase}{replay:x32}/";
	}
}
