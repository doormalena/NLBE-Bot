namespace WorldOfTanksBlitzApi.Tests.Repositories;

using NSubstitute;
using WorldOfTanksBlitzApi.Interfaces;
using WorldOfTanksBlitzApi.Models;
using WorldOfTanksBlitzApi.Repositories;

[TestClass]
public class TournamentsRepositoryTests
{
	private const string ListJson = """
	{
		"status": "ok",
		"data": [
			{
				"tournament_id": 123,
				"title": "Blitz Cup",
				"status": "registration_started",
				"start_at": 1767225600,
				"registration_start_at": 1766620800,
				"registration_end_at": null,
				"award": { "amount": 1000, "currency": "gold" },
				"fee": null,
				"logo": { "original": "https://example.com/logo.png", "preview": null }
			},
			{ "tournament_id": 456, "title": "Other Cup" }
		]
	}
	""";

	private const string InfoJson = """
	{
		"status": "ok",
		"data": {
			"123": {
				"tournament_id": 123,
				"title": "Blitz Cup",
				"description": "Description",
				"rules": "Rules",
				"other_rules": null,
				"prize_description": "Gold",
				"min_players_count": 5,
				"max_players_count": 7,
				"winner_award": { "amount": 500, "currency": "gold" },
				"teams": { "confirmed": 3, "max": 64, "min": 8, "total": 10 },
				"media_links": [ { "id": "1", "kind": "twitch", "url": "https://twitch.tv/wot_blitz", "image": null } ]
			}
		}
	}
	""";

	private const string StagesJson = """
	{
		"status": "ok",
		"data": [
			{ "stage_id": 1, "tournament_id": 123, "type": "SE", "state": "draft", "min_tier": 8, "max_tier": 10, "battle_limit": 3, "rounds": [1, 2], "start_at": 1767225600 }
		]
	}
	""";

	private static readonly string[] TeamFields = ["confirmed", "max", "min", "total"];

	private IWotbConnection? _connectionMock;
	private TournamentsRepository? _repository;

	[TestInitialize]
	public void Setup()
	{
		_connectionMock = Substitute.For<IWotbConnection>();
		_connectionMock.PostAsync("tournaments/list/", Arg.Any<MultipartFormDataContent>()).Returns(ListJson);
		_connectionMock.PostAsync("tournaments/info/", Arg.Any<MultipartFormDataContent>()).Returns(InfoJson);
		_connectionMock.PostAsync("tournaments/stages/", Arg.Any<MultipartFormDataContent>()).Returns(StagesJson);
		_repository = new TournamentsRepository(_connectionMock);
	}

	[TestMethod]
	public void Constructor_ThrowsArgumentNullException_WhenConnectionIsNull()
	{
		// Act & Assert.
		Assert.ThrowsExactly<ArgumentNullException>(() => new TournamentsRepository(null!));
	}

	[TestMethod]
	public async Task GetAllAsync_ReturnsTournaments_WithUtcDatesAndAmounts()
	{
		// Act.
		IReadOnlyList<WotbTournament> result = await _repository!.GetAllAsync();

		// Assert.
		Assert.HasCount(2, result);
		WotbTournament tournament = result[0];
		Assert.AreEqual(123, tournament.TournamentId);
		Assert.AreEqual("Blitz Cup", tournament.Title);
		Assert.AreEqual("registration_started", tournament.Status);
		Assert.AreEqual(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), tournament.StartAt);
		Assert.AreEqual(DateTimeKind.Utc, tournament.StartAt!.Value.Kind);
		Assert.IsNull(tournament.RegistrationEndAt);
		Assert.AreEqual(1000, tournament.Award!.Amount);
		Assert.AreEqual("gold", tournament.Award.Currency);
		Assert.IsNull(tournament.Fee);
		Assert.AreEqual("https://example.com/logo.png", tournament.Logo!.Original);
		Assert.IsNull(result[1].StartAt);
	}

	[TestMethod]
	public async Task GetAllAsync_ReadsTournaments_WhenDataIsKeyedById()
	{
		// Arrange.
		_connectionMock!.PostAsync("tournaments/list/", Arg.Any<MultipartFormDataContent>())
			.Returns("""{ "data": { "123": { "tournament_id": 123, "title": "Blitz Cup" } } }""");

		// Act.
		IReadOnlyList<WotbTournament> result = await _repository!.GetAllAsync();

		// Assert.
		Assert.HasCount(1, result);
		Assert.AreEqual(123, result[0].TournamentId);
	}

	[TestMethod]
	[DataRow("""{ "status": "ok", "data": null }""")]
	[DataRow("""{ "status": "ok", "data": [] }""")]
	[DataRow("""{ "status": "ok" }""")]
	public async Task GetAllAsync_ReturnsEmpty_WhenThereIsNoData(string json)
	{
		// Arrange.
		_connectionMock!.PostAsync("tournaments/list/", Arg.Any<MultipartFormDataContent>()).Returns(json);

		// Act.
		IReadOnlyList<WotbTournament> result = await _repository!.GetAllAsync();

		// Assert.
		Assert.IsEmpty(result);
	}

	[TestMethod]
	public async Task GetByIdAsync_ReturnsDetailsAndStages()
	{
		// Act.
		WotbTournamentInfo? result = await _repository!.GetByIdAsync(123);

		// Assert.
		Assert.IsNotNull(result);
		Assert.AreEqual("Blitz Cup", result.Title);
		Assert.AreEqual("Rules", result.Rules);
		Assert.IsNull(result.OtherRules);
		Assert.AreEqual("Gold", result.PrizeDescription);
		Assert.AreEqual(5, result.MinPlayersCount);
		Assert.AreEqual(500, result.WinnerAward!.Amount);
		Assert.AreEqual(64, result.Teams!.Max);
		Assert.HasCount(1, result.MediaLinks);
		Assert.AreEqual("https://twitch.tv/wot_blitz", result.MediaLinks[0].Url);

		Assert.HasCount(1, result.Stages);
		WotbTournamentStage stage = result.Stages[0];
		Assert.AreEqual("SE", stage.Type);
		Assert.AreEqual(8, stage.MinTier);
		Assert.AreEqual(10, stage.MaxTier);
		Assert.AreEqual(3, stage.BattleLimit);
		CollectionAssert.AreEqual(new List<int> { 1, 2 }, stage.Rounds);

		await _connectionMock!.Received(1).PostAsync("tournaments/info/", Arg.Any<MultipartFormDataContent>());
		await _connectionMock!.Received(1).PostAsync("tournaments/stages/", Arg.Any<MultipartFormDataContent>());
	}

	[TestMethod]
	[DataRow("confirmed")]
	[DataRow("max")]
	[DataRow("min")]
	[DataRow("total")]
	public async Task GetByIdAsync_ReturnsTheTournament_WhenANumberOfTeamsIsNull(string emptyField)
	{
		// Arrange.
		string teams = string.Join(", ", TeamFields.Select(field => $"\"{field}\": {(field == emptyField ? "null" : "4")}"));
		_connectionMock!.PostAsync("tournaments/info/", Arg.Any<MultipartFormDataContent>())
			.Returns($$"""{ "data": { "123": { "tournament_id": 123, "title": "Blitz Cup", "teams": { {{teams}} } } } }""");

		// Act.
		WotbTournamentInfo? result = await _repository!.GetByIdAsync(123);

		// Assert.
		Assert.AreEqual("Blitz Cup", result!.Title);
		Assert.AreEqual<int?>(emptyField == "confirmed" ? null : 4, result.Teams!.Confirmed);
		Assert.AreEqual<int?>(emptyField == "max" ? null : 4, result.Teams.Max);
		Assert.AreEqual<int?>(emptyField == "min" ? null : 4, result.Teams.Min);
		Assert.AreEqual<int?>(emptyField == "total" ? null : 4, result.Teams.Total);
	}

	[TestMethod]
	public async Task GetByIdAsync_ReadsSingleMediaLink_WhenItIsAnObject()
	{
		// Arrange.
		_connectionMock!.PostAsync("tournaments/info/", Arg.Any<MultipartFormDataContent>())
			.Returns("""{ "data": { "123": { "tournament_id": 123, "media_links": { "url": "https://example.com" } } } }""");

		// Act.
		WotbTournamentInfo? result = await _repository!.GetByIdAsync(123);

		// Assert.
		Assert.HasCount(1, result!.MediaLinks);
		Assert.AreEqual("https://example.com", result.MediaLinks[0].Url);
	}

	[TestMethod]
	public async Task GetByIdAsync_ReturnsEmptyMediaLinks_WhenMediaLinksIsNull()
	{
		// Arrange.
		_connectionMock!.PostAsync("tournaments/info/", Arg.Any<MultipartFormDataContent>())
			.Returns("""{ "data": { "123": { "tournament_id": 123, "media_links": null } } }""");

		// Act.
		WotbTournamentInfo? result = await _repository!.GetByIdAsync(123);

		// Assert.
		Assert.IsNotNull(result!.MediaLinks);
		Assert.IsEmpty(result.MediaLinks);
	}

	[TestMethod]
	public async Task GetByIdAsync_ReturnsNullWithoutLoadingStages_WhenTournamentDoesNotExist()
	{
		// Arrange.
		_connectionMock!.PostAsync("tournaments/info/", Arg.Any<MultipartFormDataContent>()).Returns("""{ "data": { "123": null } }""");

		// Act.
		WotbTournamentInfo? result = await _repository!.GetByIdAsync(123);

		// Assert.
		Assert.IsNull(result);
		await _connectionMock!.DidNotReceive().PostAsync("tournaments/stages/", Arg.Any<MultipartFormDataContent>());
	}
}
