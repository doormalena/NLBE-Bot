namespace NLBE_Bot.Tests.Jobs;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NLBE_Bot.Configuration;
using NLBE_Bot.Helpers;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Jobs;
using NLBE_Bot.Models;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using System.Net.Http;
using WorldOfTanksBlitzApi.Interfaces;
using WorldOfTanksBlitzApi.Models;

[TestClass]
public class MoveHallOfFameTanksJobTests
{
	private const ulong BotNotificationsChannelId = 1234;
	private static readonly DateTime Now = new(2026, 12, 31, 17, 0, 0, DateTimeKind.Local);
	private static readonly HofListedTank Uncertain = new("T-34-3", 8, 9, 8);

	private IHallOfFameService _hallOfFameServiceMock = null!;
	private IVehiclesRepository _vehiclesRepositoryMock = null!;
	private IBlitzKitRepository _blitzKitRepositoryMock = null!;
	private IBotState _botStateMock = null!;
	private ILogger<MoveHallOfFameTanksJob> _loggerMock = null!;
	private IDiscordGuild _guildMock = null!;
	private IDiscordChannel _channelMock = null!;
	private IOptions<BotOptions> _options = null!;
	private List<IDiscordEmbed> _posted = null!;
	private bool _isPostFailing;
	private MoveHallOfFameTanksJob _job = null!;

	[TestInitialize]
	public void Setup()
	{
		_options = Options.Create(new BotOptions { ChannelIds = new() { BotNotifications = BotNotificationsChannelId } });
		_hallOfFameServiceMock = Substitute.For<IHallOfFameService>();
		_vehiclesRepositoryMock = Substitute.For<IVehiclesRepository>();
		_vehiclesRepositoryMock.GetAllAsync().Returns(CreateVehicles(inBoth: 5, inBlitzKitOnly: 5));
		_blitzKitRepositoryMock = Substitute.For<IBlitzKitRepository>();
		_botStateMock = Substitute.For<IBotState>();
		_botStateMock.ReportedHofTierProblems.Returns((string?) null);
		_loggerMock = Substitute.For<ILogger<MoveHallOfFameTanksJob>>();
		_posted = [];
		_isPostFailing = false;
		_channelMock = Substitute.For<IDiscordChannel>();
		_channelMock.SendMessageAsync(Arg.Any<IDiscordEmbed>()).Returns(call =>
		{
			if (_isPostFailing)
			{
				throw new HttpRequestException("Discord did not answer.");
			}

			_posted.Add(call.Arg<IDiscordEmbed>());
			return Substitute.For<IDiscordMessage>();
		});
		_guildMock = Substitute.For<IDiscordGuild>();
		_guildMock.GetChannel(BotNotificationsChannelId).Returns(_channelMock);
		SetupResult(new HofTierCheckResult());
		_job = CreateJob();
	}

	[TestMethod]
	public void Constructor_ThrowsArgumentNullException_WhenADependencyIsNull()
	{
		// Act & Assert.
		Assert.ThrowsExactly<ArgumentNullException>(() => new MoveHallOfFameTanksJob(null!, _vehiclesRepositoryMock, _blitzKitRepositoryMock, _options, _botStateMock, _loggerMock));
		Assert.ThrowsExactly<ArgumentNullException>(() => new MoveHallOfFameTanksJob(_hallOfFameServiceMock, null!, _blitzKitRepositoryMock, _options, _botStateMock, _loggerMock));
		Assert.ThrowsExactly<ArgumentNullException>(() => new MoveHallOfFameTanksJob(_hallOfFameServiceMock, _vehiclesRepositoryMock, null!, _options, _botStateMock, _loggerMock));
		Assert.ThrowsExactly<ArgumentNullException>(() => new MoveHallOfFameTanksJob(_hallOfFameServiceMock, _vehiclesRepositoryMock, _blitzKitRepositoryMock, null!, _botStateMock, _loggerMock));
		Assert.ThrowsExactly<ArgumentNullException>(() => new MoveHallOfFameTanksJob(_hallOfFameServiceMock, _vehiclesRepositoryMock, _blitzKitRepositoryMock, _options, null!, _loggerMock));
		Assert.ThrowsExactly<ArgumentNullException>(() => new MoveHallOfFameTanksJob(_hallOfFameServiceMock, _vehiclesRepositoryMock, _blitzKitRepositoryMock, _options, _botStateMock, null!));
	}

	[TestMethod]
	public async Task Execute_ChecksAtTheStart_AndThenOncePerDay()
	{
		// Act.
		await RunAsync(Now);
		await RunAsync(Now.Date.AddDays(1).AddMinutes(-1));

		// Assert.
		await AssertChecksAsync(1);

		// Act: the next day.
		await RunAsync(Now.Date.AddDays(1));

		// Assert.
		await AssertChecksAsync(2);
		Assert.IsEmpty(_posted, "Nothing to move, so nothing to tell.");
	}

	[TestMethod]
	public async Task Execute_TriesAgainAfterAnHour_WhenTheHallOfFameCannotBeRead()
	{
		// Arrange.
		_hallOfFameServiceMock.MoveTanksToCurrentTier(default!, default!, default).ReturnsForAnyArgs(
			_ => Task.FromException<HofTierCheckResult>(new HttpRequestException("down")), _ => Task.FromResult(new HofTierCheckResult()));

		// Act.
		await Assert.ThrowsExactlyAsync<HttpRequestException>(() => RunAsync(Now));
		await RunAsync(Now.AddMinutes(59));
		await AssertChecksAsync(1);
		await RunAsync(Now.AddHours(1));

		// Assert.
		await AssertChecksAsync(2);
	}

	[TestMethod]
	[DataRow("failure")]
	[DataRow("no data")]
	[DataRow("empty")]
	[DataRow("no BlitzKit")]
	[DataRow("half of Wargaming")]
	[DataRow("no age")]
	[DataRow("old")]
	[DataRow("from the future")]
	public async Task Execute_MovesNothingAndTriesAgain_WhenTheTankDataCannotBeTrusted(string problem)
	{
		// Arrange.
		Dictionary<string, WotbVehicle>? vehicles = problem switch
		{
			"no data" => null,
			"empty" => [],
			"no BlitzKit" => CreateVehicles(inBoth: 0, inBlitzKitOnly: 0, inWargamingOnly: 5),
			"half of Wargaming" => CreateVehicles(inBoth: 4, inBlitzKitOnly: 5),
			_ => CreateVehicles(inBoth: 5, inBlitzKitOnly: 5)
		};
		DateTimeOffset now = new(Now);
		DateTimeOffset? loadedAt = problem switch
		{
			"no age" => null,
			"old" => now.AddDays(-2).AddMinutes(-1),
			"from the future" => now.AddDays(1),
			_ => now
		};
		_vehiclesRepositoryMock.GetAllAsync().Returns(vehicles);
		_blitzKitRepositoryMock.LoadedAt.Returns(loadedAt);

		if (problem == "failure")
		{
			_vehiclesRepositoryMock.GetAllAsync().ThrowsAsync(new HttpRequestException("down"));
		}

		// Act.
		await _job.Execute(_guildMock, Now);
		await _job.Execute(_guildMock, Now.AddHours(1));

		// Assert.
		await AssertChecksAsync(0);
		await _vehiclesRepositoryMock.Received(2).GetAllAsync();
		Assert.IsEmpty(_posted);
		Assert.AreEqual(1, CountLogged(LogLevel.Warning), "One warning for the whole outage.");

		// Act: the data is back.
		_vehiclesRepositoryMock.GetAllAsync().Returns(CreateVehicles(inBoth: 5, inBlitzKitOnly: 5));
		_blitzKitRepositoryMock.LoadedAt.Returns(now);
		await _job.Execute(_guildMock, Now.AddHours(2));

		// Assert.
		await AssertChecksAsync(1);
	}

	[TestMethod]
	public async Task Execute_ReportsTheMovesAndTheDroppedScores()
	{
		// Arrange.
		SetupResult(new HofTierCheckResult
		{
			Moves = [new(8, 9, "T-34-3", IsMerged: true)],
			DroppedEntries = [new TankHof("https://example.com/a", "Player_One", "T-34-3", 2000, 8)]
		});

		// Act.
		await RunAsync(Now);

		// Assert.
		IDiscordEmbed embed = _posted.Single();
		Assert.AreEqual(MessageStyle.InformationColor.Value, embed.Inner.Color.Value.Value);
		Assert.Contains("- T-34-3: Tier VIII → Tier IX (samengevoegd)", embed.Description);
		Assert.Contains("- Player\\_One: T-34-3 (tier VIII), 2000 dmg", embed.Description);
		await _hallOfFameServiceMock.Received(1).MoveTanksToCurrentTier(_guildMock, Arg.Is<IReadOnlyCollection<WotbVehicle>>(vehicles => vehicles.Count == 10), 5);
	}

	[TestMethod]
	public async Task Execute_ReportsTheSameProblemOnce_AlsoAfterARestart()
	{
		// Arrange.
		SetupResult(new HofTierCheckResult { NotMoved = [Uncertain] });

		// Act.
		await RunAsync(Now);
		await RunAsync(Now.AddDays(1));
		_job = CreateJob();
		await RunAsync(Now.AddDays(1));

		// Assert.
		IDiscordEmbed embed = _posted.Single();
		Assert.AreEqual(MessageStyle.WarningColor.Value, embed.Inner.Color.Value.Value);
		Assert.Contains("nlbe updatehof", embed.Description);

		// Act: another tank, which is a new situation. Then it is solved, and comes back.
		SetupResult(new HofTierCheckResult { NotMoved = [Uncertain, new("Lion", 8, 9, null)] });
		await RunAsync(Now.AddDays(2));
		SetupResult(new HofTierCheckResult());
		await RunAsync(Now.AddDays(3));
		string? afterSolved = _botStateMock.ReportedHofTierProblems;
		SetupResult(new HofTierCheckResult { NotMoved = [Uncertain] });
		await RunAsync(Now.AddDays(4));

		// Assert.
		Assert.HasCount(3, _posted);
		Assert.IsNull(afterSolved);
	}

	[TestMethod]
	public async Task Execute_DoesNotRepeatAProblem_WhenOnlyAnotherOneChanged()
	{
		// Arrange. A move fails one day, and the next day it succeeds.
		HofTankMove move = new(9, 10, "Kpz 70", IsMerged: false);
		SetupResult(new HofTierCheckResult { NotMoved = [Uncertain], FailedMoves = [move] });

		// Act.
		await RunAsync(Now);
		SetupResult(new HofTierCheckResult { NotMoved = [Uncertain], Moves = [move] });
		await RunAsync(Now.AddDays(1));

		// Assert.
		int[] expected = [MessageStyle.WarningColor.Value, MessageStyle.ErrorColor.Value, MessageStyle.InformationColor.Value];
		CollectionAssert.AreEqual(expected, _posted.Select(embed => embed.Inner.Color.Value.Value).ToArray());
	}

	[TestMethod]
	public async Task Execute_ReportsThatTheBackupFailed_AsAnError()
	{
		// Arrange.
		SetupResult(new HofTierCheckResult { Status = HofTierCheckStatus.BackupFailed, NotMoved = [new("T-34-3", 8, 9, 9)] });

		// Act.
		await RunAsync(Now);

		// Assert.
		Assert.AreEqual(MessageStyle.ErrorColor.Value, _posted.Single().Inner.Color.Value.Value);
		Assert.Contains("back-up", _posted.Single().Description);
	}

	[TestMethod]
	public async Task Execute_PostsTheReportLater_WhenThatFails()
	{
		// Arrange.
		SetupResult(new HofTierCheckResult { Moves = [new(9, 10, "Kpz 70", IsMerged: false)], NotMoved = [Uncertain] });
		_isPostFailing = true;

		// Act.
		await RunAsync(Now);
		await RunAsync(Now.AddMinutes(1));
		string? whileFailing = _botStateMock.ReportedHofTierProblems;
		_isPostFailing = false;
		await RunAsync(Now.AddMinutes(2));
		await RunAsync(Now.AddMinutes(3));

		// Assert.
		Assert.IsNull(whileFailing);
		Assert.HasCount(2, _posted);
		Assert.IsNotNull(_botStateMock.ReportedHofTierProblems);
		await AssertChecksAsync(1);
		Assert.AreEqual(1, CountLogged(LogLevel.Warning, "could not be posted"));
	}

	[TestMethod]
	public async Task Execute_PostsOnlyTheLatestProblem_WhenTheChannelWasMissing()
	{
		// Arrange.
		_guildMock.GetChannel(BotNotificationsChannelId).Returns((IDiscordChannel?) null);
		SetupResult(new HofTierCheckResult { NotMoved = [Uncertain], Moves = [new(9, 10, "Kpz 70", IsMerged: false)] });

		// Act.
		await RunAsync(Now);
		SetupResult(new HofTierCheckResult { NotMoved = [Uncertain, new("Lion", 8, 9, null)] });
		await RunAsync(Now.AddDays(1));
		_guildMock.GetChannel(BotNotificationsChannelId).Returns(_channelMock);
		await RunAsync(Now.AddDays(1).AddMinutes(1));

		// Assert.
		Assert.HasCount(2, _posted);
		Assert.Contains("Kpz 70", _posted[0].Description);
		Assert.Contains("Lion", _posted[1].Description);
	}

	/// <summary>
	/// Runs the job with tank data that is just recent enough.
	/// </summary>
	private Task RunAsync(DateTime now)
	{
		_blitzKitRepositoryMock.LoadedAt.Returns(new DateTimeOffset(now) - MoveHallOfFameTanksJob.MaxTankDataAge);
		return _job.Execute(_guildMock, now);
	}

	private MoveHallOfFameTanksJob CreateJob()
	{
		return new MoveHallOfFameTanksJob(_hallOfFameServiceMock, _vehiclesRepositoryMock, _blitzKitRepositoryMock, _options, _botStateMock, _loggerMock);
	}

	private void SetupResult(HofTierCheckResult result)
	{
		_hallOfFameServiceMock.MoveTanksToCurrentTier(default!, default!, default).ReturnsForAnyArgs(result);
	}

	private async Task AssertChecksAsync(int count)
	{
		await _hallOfFameServiceMock.ReceivedWithAnyArgs(count).MoveTanksToCurrentTier(default!, default!, default);
	}

	private int CountLogged(LogLevel level, string text = "")
	{
		return _loggerMock.ReceivedCalls().Count(call => call.GetMethodInfo().Name == nameof(ILogger.Log) && Equals(call.GetArguments()[0], level) &&
														 call.GetArguments()[2]!.ToString()!.Contains(text, StringComparison.Ordinal));
	}

	private static Dictionary<string, WotbVehicle> CreateVehicles(int inBoth, int inBlitzKitOnly, int inWargamingOnly = 0)
	{
		return Enumerable.Range(1, inBoth + inBlitzKitOnly + inWargamingOnly).ToDictionary(id => $"{id}", id => new WotbVehicle
		{
			TankId = id,
			Name = $"Tank {id}",
			Tier = 8,
			WargamingTier = id <= inBoth || id > inBoth + inBlitzKitOnly ? 8 : null,
			BlitzKitTier = id <= inBoth + inBlitzKitOnly ? 8 : null
		});
	}
}
