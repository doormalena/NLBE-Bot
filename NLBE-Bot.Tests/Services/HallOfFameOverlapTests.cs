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
/// Changes of the Hall of Fame that overlap must not undo each other. Every test holds one change halfway, starts another
/// one, and checks what is in the channel when both are done.
/// </summary>
[TestClass]
public class HallOfFameOverlapTests
{
	private const ulong BotUserId = 1;
	private const ulong OtherBotUserId = 2;
	private const ulong FormerMemberId = 3;
	private const ulong HallOfFameChannelId = 100;
	private const ulong MasteryReplaysChannelId = 200;
	private const long ClanId = 865;
	private const long AccountId = 42;
	private const int VehicleId = 4242;
	private const string Tank = "Tiger II";
	private const string ReplayBaseUrl = "https://replays.wotinspector.com/en/view/";
	private static readonly List<int> Tier8 = [8];
	private static readonly DateTimeOffset BotJoinedAt = new(2026, 8, 1, 0, 0, 0, TimeSpan.Zero);

	private DiscordClient _realDiscordClient = null!;
	private IDiscordGuild _guildMock = null!;
	private IDiscordChannel _masteryReplaysChannelMock = null!;
	private IReplayService _replayServiceMock = null!;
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
		_masteryReplaysChannelMock.Id.Returns(MasteryReplaysChannelId);

		IDiscordMember bot = Substitute.For<IDiscordMember>();
		bot.JoinedAt.Returns(BotJoinedAt);
		_guildMock = Substitute.For<IDiscordGuild>();
		_guildMock.CurrentMember.Returns(bot);
		_guildMock.GetChannel(HallOfFameChannelId).Returns(_hallOfFame.Channel);
		_guildMock.GetChannel(MasteryReplaysChannelId).Returns(_masteryReplaysChannelMock);

		IMessageService messageServiceMock = Substitute.For<IMessageService>();
		messageServiceMock.CreateStandardEmbed(default!, default!, default).ReturnsForAnyArgs(call => CreateTierEmbed(call.ArgAt<string>(0)));
		_replayServiceMock = Substitute.For<IReplayService>();
		_replayServiceMock.GetReplayCard(default!, default!).ReturnsForAnyArgs(_ => new EmbedOptions());
		IVehiclesRepository vehiclesRepositoryMock = Substitute.For<IVehiclesRepository>();
		vehiclesRepositoryMock.GetByIdAsync(VehicleId).Returns(new WotbVehicle { TankId = VehicleId, Name = Tank, Tier = 8 });

		IHofBackupStore backupStoreMock = Substitute.For<IHofBackupStore>();
		backupStoreMock.SaveAsync(Arg.Any<HofBackup>()).Returns(true);

		BotOptions options = new()
		{
			BotUserId = BotUserId,
			ClanIds = [ClanId],
			ChannelIds = new()
			{
				HallOfFame = HallOfFameChannelId,
				MasteryReplays = MasteryReplaysChannelId
			}
		};
		_service = new HallOfFameService(Substitute.For<ILogger<HallOfFameService>>(), Options.Create(options), new DiscordMessageUtils(discordClientMock),
										 messageServiceMock, _replayServiceMock, vehiclesRepositoryMock, backupStoreMock);
	}

	[TestCleanup]
	public void Cleanup()
	{
		_realDiscordClient.Dispose();
	}

	[TestMethod]
	public async Task Handle_KeepsBothEntries_WhenTwoUploadsForTheSameTierOverlap()
	{
		// Arrange.
		_hallOfFame.Add(CreateTierEmbed(TierText.Format(8), (Tank, "Alice", 4000)));
		TaskCompletionSource release = new();
		Task held = _hallOfFame.HoldWrite(release);

		// Act.
		Task first = UploadAsync("Bob", 4500);
		await held;
		Task second = UploadAsync("Carol", 5000);
		release.SetResult();
		await Task.WhenAll(first, second);

		// Assert.
		AssertPlayers("Carol", "Bob", "Alice");
	}

	[TestMethod]
	public async Task RestoreMissingEntries_KeepsTheUpload_ThatWasAddedBetweenTwoRestoredEntries()
	{
		// Arrange.
		_hallOfFame.Add(CreateTierEmbed(TierText.Format(8), (Tank, "Alice", 4000)));
		IDiscordMessage[] messagesNewestFirst =
		[
			CreateResult("Dave", 4200, BotJoinedAt.AddDays(3)),
			CreateUploadOfFormerMember(BotJoinedAt.AddDays(2)),
			CreateResult("Carol", 5000, BotJoinedAt.AddDays(1))
		];
		_masteryReplaysChannelMock.GetMessagesAsync(100).Returns(messagesNewestFirst);
		// The restore looks up the author of the upload between the two results; Bob's upload comes in at that moment.
		_guildMock.GetMemberAsync(FormerMemberId).Returns(async _ =>
		{
			await UploadAsync("Bob", 4500);
			return null;
		});

		// Act.
		HofRestoreResult? result = await _service.RestoreMissingEntries(_guildMock);

		// Assert.
		Assert.AreEqual(2, result!.Restored);
		AssertPlayers("Carol", "Bob", "Dave"); // A tank keeps three entries, so the lowest one is gone.
	}

	[TestMethod]
	public async Task MigrateHOFMessages_KeepsTheUpload_ThatComesInWhileTheOldMessagesAreDeleted()
	{
		// Arrange.
		_hallOfFame.Add(CreateTierEmbed(TierText.Format(9)), OtherBotUserId);
		_hallOfFame.Add(CreateTierEmbed(TierText.Format(8), (Tank, "Alice", 4000)));
		TaskCompletionSource release = new();
		Task held = _hallOfFame.HoldWrite(release, writesBefore: 3); // Two reposts and the delete of the other bot's message.

		// Act.
		Task<int?> migration = _service.MigrateHOFMessages(_guildMock);
		await held;
		Task upload = UploadAsync("Bob", 4500);
		release.SetResult();
		await Task.WhenAll(migration, upload);

		// Assert.
		Assert.AreEqual(2, await migration);
		AssertPlayers("Bob", "Alice");
	}

	[TestMethod]
	public async Task RemovePlayer_KeepsTheUpload_ThatComesInAtTheSameTime()
	{
		// Arrange.
		_hallOfFame.Add(CreateTierEmbed(TierText.Format(8), (Tank, "Alice", 4000), ("Lion", "Dave", 3000)));
		TaskCompletionSource release = new();
		Task held = _hallOfFame.HoldWrite(release);

		// Act.
		Task<HofPlayerChange> removal = _service.RemovePlayer(_hallOfFame.Channel, "Alice");
		await held;
		Task upload = UploadAsync("Bob", 4500);
		release.SetResult();
		await Task.WhenAll(removal, upload);

		// Assert.
		CollectionAssert.AreEqual(Tier8, (await removal).ChangedTiers.ToList());
		AssertPlayers("Dave", "Bob");
	}

	[TestMethod]
	public async Task RenamePlayer_KeepsTheUpload_ThatComesInAtTheSameTime()
	{
		// Arrange.
		_hallOfFame.Add(CreateTierEmbed(TierText.Format(8), (Tank, "Alice", 4000)));
		_hallOfFame.Add(CreateTierEmbed(TierText.Format(7))); // A tier without entries is skipped.
		TaskCompletionSource release = new();
		Task held = _hallOfFame.HoldWrite(release);

		// Act.
		Task<HofPlayerChange> renaming = _service.RenamePlayer(_hallOfFame.Channel, "Alice", "Eve");
		await held;
		Task upload = UploadAsync("Bob", 4500);
		release.SetResult();
		await Task.WhenAll(renaming, upload);

		// Assert.
		CollectionAssert.AreEqual(Tier8, (await renaming).ChangedTiers.ToList());
		AssertPlayers("Bob", "Eve");
	}

	[TestMethod]
	[DataRow("alice")] // Names are case-sensitive.
	[DataRow("Bob")]
	public async Task RemovePlayerAndRenamePlayer_ChangeNothing_WhenThePlayerHasNoEntries(string playerName)
	{
		// Arrange.
		_hallOfFame.Add(CreateTierEmbed(TierText.Format(8), (Tank, "Alice", 4000)));

		// Act.
		HofPlayerChange removed = await _service.RemovePlayer(_hallOfFame.Channel, playerName);
		HofPlayerChange renamed = await _service.RenamePlayer(_hallOfFame.Channel, playerName, "Eve");

		// Assert.
		Assert.IsEmpty(removed.ChangedTiers);
		Assert.IsEmpty(removed.FailedTiers);
		Assert.IsEmpty(renamed.ChangedTiers);
		Assert.IsEmpty(renamed.FailedTiers);
		AssertPlayers("Alice");
	}

	[TestMethod]
	public async Task CreateOrCleanHOFMessages_KeepsTheUpload_ThatComesInDuringTheReset()
	{
		// Arrange.
		_hallOfFame.Add(CreateTierEmbed(TierText.Format(8), (Tank, "Alice", 4000)));
		TaskCompletionSource release = new();
		Task held = _hallOfFame.HoldWrite(release, writesBefore: 2); // The messages of tier X and IX.

		// Act.
		Task<bool> reset = _service.CreateOrCleanHOFMessages(_hallOfFame.Channel);
		await held;
		Task upload = UploadAsync("Bob", 4500);
		release.SetResult();
		await Task.WhenAll(reset, upload);

		// Assert.
		Assert.IsTrue(await reset);
		AssertPlayers("Bob");
	}

	/// <summary>
	/// Posts a replay in the mastery replays channel.
	/// </summary>
	private Task UploadAsync(string player, int damage)
	{
		WotInspectorBattle battle = new()
		{
			Id = player,
			DetailsUrl = ReplayBaseUrl + player,
			PlayerName = player,
			DamageMade = damage,
			VehicleDescr = VehicleId,
			BattleType = 0,
			RoomType = 1,
			MasteryBadge = MasteryBadge.AceTanker,
			Protagonist = AccountId,
			PlayersData = [new WotInspectorPlayerData { DbId = AccountId, ClanId = ClanId }]
		};
		IDiscordAttachment attachment = Substitute.For<IDiscordAttachment>();
		_replayServiceMock.GetReplayInfo(Arg.Any<string>(), ReplaySource.OfFile(attachment), Arg.Any<IDiscordMember>()).Returns(battle);
		return _service.Handle(string.Empty, ReplaySource.OfFile(attachment), _masteryReplaysChannelMock, _guildMock, Substitute.For<IDiscordMember>(), Substitute.For<IDiscordMessage>());
	}

	/// <summary>
	/// The players in the only tier VIII message of the channel, highest damage first.
	/// </summary>
	private void AssertPlayers(params string[] expected)
	{
		IDiscordMessage message = _service.GetTierMessages(8, _hallOfFame.Read()).Single();
		string[] actual = [.. HallOfFameService.ConvertHOFMessageToTupleListAsync(message, 8).SelectMany(tank => tank.Item2).Select(entry => entry.Speler)];
		CollectionAssert.AreEqual(expected, actual, $"The Hall of Fame has: {string.Join(", ", actual)}.");
	}

	private static IDiscordMessage CreateResult(string player, int damage, DateTimeOffset posted)
	{
		string description = $"Link: [{Tank}, train]({ReplayBaseUrl}{player})\n" +
							 $"Speler: **{player}**\n" +
							 "Clan: **NLBE**\n" +
							 $"Tank: **{Tank}**\n" +
							 "Tier: VIII\n" +
							 $"Damage: **{damage}**\n" +
							 "Positie in HOF: **1**";
		IDiscordMessage message = CreateMessage(BotUserId, posted);
		message.Embeds.Returns([new DiscordEmbedWrapper(new DiscordEmbedBuilder { Title = "Resultaat", Description = description }.Build())]);
		return message;
	}

	private static IDiscordMessage CreateUploadOfFormerMember(DateTimeOffset posted)
	{
		IDiscordAttachment attachment = Substitute.For<IDiscordAttachment>();
		attachment.FileName.Returns("battle.wotbreplay");
		IDiscordMessage message = CreateMessage(FormerMemberId, posted);
		message.Attachments.Returns([attachment]);
		message.Reactions.Returns([]);
		return message;
	}

	private static IDiscordMessage CreateMessage(ulong authorId, DateTimeOffset posted)
	{
		IDiscordUser author = Substitute.For<IDiscordUser>();
		author.Id.Returns(authorId);
		IDiscordMessage message = Substitute.For<IDiscordMessage>();
		message.Author.Returns(author);
		message.CreationTimestamp.Returns(posted);
		return message;
	}

	private static DiscordEmbedWrapper CreateTierEmbed(string title, params (string Tank, string Player, int Damage)[] entries)
	{
		DiscordEmbedBuilder builder = new()
		{
			Title = title
		};

		foreach ((string tank, string player, int damage) in entries)
		{
			builder.AddField(tank, $"1. [{player}]({ReplayBaseUrl}{player}) `{damage} dmg`");
		}

		return new DiscordEmbedWrapper(builder.Build());
	}
}
