namespace NLBE_Bot.Tests.Services;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NLBE_Bot.Configuration;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Models;
using NLBE_Bot.Services;
using NSubstitute;
using WorldOfTanksBlitzApi.Interfaces;
using WorldOfTanksBlitzApi.Models;

[TestClass]
public class TournamentServiceTests
{
	private ITournamentsRepository? _tournamentsRepositoryMock;
	private IMessageService? _messageServiceMock;
	private ILogger<TournamentService>? _loggerMock;
	private TournamentService? _service;

	[TestInitialize]
	public void Setup()
	{
		_tournamentsRepositoryMock = Substitute.For<ITournamentsRepository>();
		_messageServiceMock = Substitute.For<IMessageService>();
		_loggerMock = Substitute.For<ILogger<TournamentService>>();
		_service = new TournamentService(_loggerMock,
										 Options.Create(new BotOptions()),
										 Substitute.For<IUserService>(),
										 _messageServiceMock,
										 Substitute.For<IDiscordMessageUtils>(),
										 Substitute.For<IDiscordClient>(),
										 _tournamentsRepositoryMock);
	}

	[TestMethod]
	public async Task InitialiseTournaments_LoadsOnlyUpcomingTournaments_WhenAllIsFalse()
	{
		// Arrange.
		SetupTournaments(Tournament(1, DateTime.UtcNow.AddDays(-1)), Tournament(2, DateTime.UtcNow.AddDays(1)), Tournament(3, null));

		// Act.
		List<WotbTournamentInfo> result = await _service!.InitialiseTournaments(false);

		// Assert.
		Assert.AreEqual(1, result.Count);
		Assert.AreEqual(2, result[0].TournamentId);
		await _tournamentsRepositoryMock!.DidNotReceive().GetByIdAsync(1);
		await _tournamentsRepositoryMock!.DidNotReceive().GetByIdAsync(3);
	}

	[TestMethod]
	public async Task InitialiseTournaments_LoadsAllTournamentsWithStartDateInReverseOrder_WhenAllIsTrue()
	{
		// Arrange.
		SetupTournaments(Tournament(1, DateTime.UtcNow.AddDays(-1)), Tournament(2, DateTime.UtcNow.AddDays(1)), Tournament(3, null));

		// Act.
		List<WotbTournamentInfo> result = await _service!.InitialiseTournaments(true);

		// Assert.
		CollectionAssert.AreEqual(new List<long> { 2, 1 }, result.Select(t => t.TournamentId).ToList());
	}

	[TestMethod]
	public async Task InitialiseTournaments_SkipsAndLogsWarning_WhenDetailsAreMissing()
	{
		// Arrange.
		SetupTournaments(Tournament(1, DateTime.UtcNow.AddDays(1)));
		_tournamentsRepositoryMock!.GetByIdAsync(1).Returns((WotbTournamentInfo?) null);

		// Act.
		List<WotbTournamentInfo> result = await _service!.InitialiseTournaments(true);

		// Assert.
		Assert.AreEqual(0, result.Count);
		_loggerMock!.Received(1).Log(
			LogLevel.Warning,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains("Wargaming returned no details for tournament 1.")),
			null,
			Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task InitialiseTournaments_LogsWarning_WhenThereAreNoTournaments()
	{
		// Arrange.
		SetupTournaments();

		// Act.
		List<WotbTournamentInfo> result = await _service!.InitialiseTournaments(true);

		// Assert.
		Assert.AreEqual(0, result.Count);
		_loggerMock!.Received(1).Log(
			LogLevel.Warning,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains("The Wargaming tournaments response contained no data.")),
			null,
			Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task ShowTournamentInfo_ShowsTiersTypeStateAndMediaLink_FromStages()
	{
		// Arrange.
		WotbTournamentInfo tournament = new()
		{
			TournamentId = 1,
			Title = "Blitz Cup",
			Status = "registration_started",
			Description = "Beschrijving",
			MediaLinks = [new WotbTournamentMediaLink { Url = "https://twitch.tv/wot_blitz" }],
			Stages =
			[
				new WotbTournamentStage { MinTier = 8, MaxTier = 8, BattleLimit = 3, Type = "SE", State = "in_progress" },
				new WotbTournamentStage { MinTier = 6, MaxTier = 10, BattleLimit = 5, Type = "RR" },
			],
		};

		// Act.
		await _service!.ShowTournamentInfo(Substitute.For<IDiscordChannel>(), tournament, "1ste toernooi");

		// Assert.
		await _messageServiceMock!.Received(1).CreateEmbed(Arg.Any<IDiscordChannel>(), Arg.Is<EmbedOptions>(options =>
			options.Title == "1ste toernooi" &&
			HasField(options, "Status", "registration started") &&
			HasField(options, "Tiers", Emoj.GetName(6) + " tot " + Emoj.GetName(10)) &&
			HasField(options, "Type", "Single elimination") &&
			HasField(options, "Staat", "in progress") &&
			HasField(options, "Best of", "3") &&
			options.Fields.Any(f => f.Value.Contains("https://twitch.tv/wot_blitz"))), Arg.Any<IDiscordMessage?>());
	}

	private static bool HasField(EmbedOptions options, string name, string value)
	{
		return options.Fields.Any(field => field.Name == name && field.Value == value);
	}

	private void SetupTournaments(params WotbTournament[] tournaments)
	{
		_tournamentsRepositoryMock!.GetAllAsync().Returns(tournaments);

		foreach (WotbTournament tournament in tournaments)
		{
			_tournamentsRepositoryMock.GetByIdAsync(tournament.TournamentId).Returns(new WotbTournamentInfo { TournamentId = tournament.TournamentId });
		}
	}

	private static WotbTournament Tournament(long id, DateTime? startAt)
	{
		return new WotbTournament { TournamentId = id, StartAt = startAt };
	}
}
