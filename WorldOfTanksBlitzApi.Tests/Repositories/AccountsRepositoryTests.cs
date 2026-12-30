namespace WorldOfTanksBlitzApi.Tests.Repositories;

using Microsoft.VisualStudio.TestTools.UnitTesting;
using NSubstitute;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using WorldOfTanksBlitzApi;
using WorldOfTanksBlitzApi.Exceptions;
using WorldOfTanksBlitzApi.Interfaces;
using WorldOfTanksBlitzApi.Models;
using WorldOfTanksBlitzApi.Repositories;

[TestClass]
public class AccountsRepositoryTests
{
	private IWotbConnection? _mockConnection;
	private AccountsRepository? _repository;

	[TestInitialize]
	public void Setup()
	{
		_mockConnection = Substitute.For<IWotbConnection>();
		_repository = new AccountsRepository(_mockConnection);
	}

	[TestMethod]
	public async Task SearchByNameAsync_ReturnsList_WhenDataIsPresent()
	{
		// Arrange.
		string json = "{\"data\":[{\"nickname\":\"Test\",\"account_id\":123}]}";
		_mockConnection!.PostAsync(Arg.Any<string>(), Arg.Any<MultipartFormDataContent>()).Returns(json);

		// Act.
		IReadOnlyList<WotbAccountListItem> result = await _repository!.SearchByNameAsync(SearchType.Exact, "Test");

		// Assert.
		Assert.HasCount(1, result);
		Assert.AreEqual("Test", result[0].Nickname);
		Assert.AreEqual(123, result[0].AccountId);
	}

	[TestMethod]
	public async Task SearchByNameAsync_ReturnsEmpty_WhenDataIsNull()
	{
		// Arrange.
		string json = "{\"data\":null}";
		_mockConnection!.PostAsync(Arg.Any<string>(), Arg.Any<MultipartFormDataContent>()).Returns(json);

		// Act.
		IReadOnlyList<WotbAccountListItem> result = await _repository!.SearchByNameAsync(SearchType.Exact, "Test");

		// Assert.
		Assert.IsEmpty(result);
	}

	[TestMethod]
	public async Task GetByIdAsync_ReturnsAccountInfo_WhenDataIsPresent()
	{
		// Arrange.
		string json = @"
		{
			""data"": {
				""123"": {
					""nickname"": ""TestUser"",
					""account_id"": 123,
					""created_at"": 1673218661,
					""last_battle_time"": 1735266208,
					""updated_at"": 1735481708,
					""statistics"": {
						""all"": {
							""battles"": 1000,
							""wins"": 600,
							""damage_dealt"": 112143528
						},
						""clan"": {
							""battles"": 400,
							""wins"": 100,
							""damage_dealt"": 43528
						},
						""rating"": {
							""battles"": 200,
							""wins"": 3500,
							""damage_dealt"": 54957945,
							""recalibration_start_time"": 1735266208
						}
					}
				}
			}
		}";
		_mockConnection!.PostAsync(Arg.Any<string>(), Arg.Any<MultipartFormDataContent>()).Returns(json);

		// Act.
		WotbAccountInfo? result = await _repository!.GetByIdAsync(123);

		// Assert.
		Assert.IsNotNull(result);
		Assert.AreEqual("TestUser", result.Nickname);
		Assert.AreEqual(123, result.AccountId);
		Assert.AreEqual(new DateTime(2023, 1, 8, 22, 57, 41, DateTimeKind.Utc), result.CreatedAt);
		Assert.AreEqual(new DateTime(2024, 12, 27, 2, 23, 28, DateTimeKind.Utc), result.LastBattleTime);
		Assert.AreEqual(new DateTime(2024, 12, 29, 14, 15, 08, DateTimeKind.Utc), result.UpdatedAt);
		Assert.AreEqual("https://www.blitzstars.com/sigs/123", result.BlitzStars);
		Assert.IsNotNull(result.Statistics);

		// Statistics: All
		Assert.IsNotNull(result.Statistics.All);
		Assert.AreEqual(1000, result.Statistics.All.Battles);
		Assert.AreEqual(600, result.Statistics.All.Wins);
		Assert.AreEqual(112143528, result.Statistics.All.DamageDealt);

		// Statistics: Clan
		Assert.IsNotNull(result.Statistics.Clan);
		Assert.AreEqual(400, result.Statistics.Clan.Battles);
		Assert.AreEqual(100, result.Statistics.Clan.Wins);
		Assert.AreEqual(43528, result.Statistics.Clan.DamageDealt);

		// Statistics: Rating
		Assert.IsNotNull(result.Statistics.Rating);
		Assert.AreEqual(200, result.Statistics.Rating.Battles);
		Assert.AreEqual(3500, result.Statistics.Rating.Wins);
		Assert.AreEqual(54957945, result.Statistics.Rating.DamageDealt);
		Assert.AreEqual(new DateTime(2024, 12, 27, 2, 23, 28, DateTimeKind.Utc), result.Statistics.Rating.RecalibrationStartTime);
	}

	[TestMethod]
	[DataRow("{\"data\": null}")]
	[DataRow("{\"data\":{}}")]
	public async Task GetByIdAsync_ReturnsNull_WhenDataIsMissing(string json)
	{
		// Arrange.
		_mockConnection!.PostAsync(Arg.Any<string>(), Arg.Any<MultipartFormDataContent>()).Returns(json);

		// Act.
		WotbAccountInfo? result = await _repository!.GetByIdAsync(123);

		// Assert.
		Assert.IsNull(result);
	}

	[TestMethod]
	public async Task GetByIdsAsync_ReadsAllAccountsInOneCall()
	{
		// Arrange.
		List<string> forms = CaptureForms("""{"data":{"3":{"account_id":3,"nickname":"C"},"1":{"account_id":1,"nickname":"A"},"2":null}}""");

		// Act.
		IReadOnlyList<WotbAccountInfo> result = await _repository!.GetByIdsAsync([1, 2, 3]);

		// Assert.
		string[] expectedNames = ["A", "C"];
		CollectionAssert.AreEqual(expectedNames, result.Select(account => account.Nickname).ToArray());
		Assert.HasCount(1, forms);
		Assert.Contains("1,2,3", forms[0]);
	}

	[TestMethod]
	[DataRow(0, 0)]
	[DataRow(100, 1)]
	[DataRow(101, 2)]
	public async Task GetByIdsAsync_AsksForAtMost100AccountsPerCall(int accounts, int expectedCalls)
	{
		// Arrange.
		List<string> forms = CaptureForms("""{"data":null}""");

		// Act.
		IReadOnlyList<WotbAccountInfo> result = await _repository!.GetByIdsAsync(Enumerable.Range(1, accounts).Select(id => (long) id));

		// Assert.
		Assert.IsEmpty(result);
		Assert.HasCount(expectedCalls, forms);
	}

	/// <summary>
	/// Answers every call with the same response and keeps what was sent: the repository disposes the form after the call.
	/// </summary>
	private List<string> CaptureForms(string response)
	{
		List<string> forms = [];
		_mockConnection!.PostAsync("/account/info/", Arg.Any<MultipartFormDataContent>()).Returns(async call =>
		{
			forms.Add(await call.Arg<MultipartFormDataContent>().ReadAsStringAsync());
			return response;
		});
		return forms;
	}

	[TestMethod]
	public async Task GetTankStatisticsAsync_ReturnsStatistics_ThroughConnection()
	{
		// Arrange.
		string json = """
		{
			"status": "ok",
			"data": {
				"123": [
					{ "tank_id": 1, "account_id": 123, "last_battle_time": 1767225600, "battle_life_time": 3600, "max_xp": 1500, "in_garage": null, "all": { "battles": 250, "wins": 120 } }
				]
			}
		}
		""";
		_mockConnection!.PostAsync("tanks/stats/", Arg.Any<MultipartFormDataContent>()).Returns(json);

		// Act.
		IReadOnlyList<WotbTankStatistics> result = await _repository!.GetTankStatisticsAsync(123);

		// Assert.
		Assert.HasCount(1, result);
		Assert.AreEqual(1, result[0].TankId);
		Assert.AreEqual(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), result[0].LastBattleTime);
		Assert.AreEqual(3600, result[0].BattleLifeTime);
		Assert.IsNull(result[0].InGarage);
		Assert.AreEqual(250, result[0].All!.Battles);
		Assert.AreEqual(120, result[0].All!.Wins);
		await _mockConnection!.Received(1).PostAsync("tanks/stats/", Arg.Any<MultipartFormDataContent>());
	}

	[TestMethod]
	[DataRow("""{ "status": "ok", "data": { "123": null } }""")]
	[DataRow("""{ "status": "ok", "data": { } }""")]
	[DataRow("""{ "status": "ok", "data": null }""")]
	public async Task GetTankStatisticsAsync_ReturnsEmpty_WhenAccountHasNoStatistics(string json)
	{
		// Arrange.
		_mockConnection!.PostAsync("tanks/stats/", Arg.Any<MultipartFormDataContent>()).Returns(json);

		// Act.
		IReadOnlyList<WotbTankStatistics> result = await _repository!.GetTankStatisticsAsync(123);

		// Assert.
		Assert.IsEmpty(result);
	}

	[TestMethod]
	public async Task SearchByNameAsync_ReturnsEmpty_WhenTheApiRefusesTheSearchTerm()
	{
		// Arrange.
		_mockConnection!.PostAsync(Arg.Any<string>(), Arg.Any<MultipartFormDataContent>())
			.Returns<Task<string>>(_ => throw new WotbApiException(407, "INVALID_SEARCH"));

		// Act.
		IReadOnlyList<WotbAccountListItem> result = await _repository!.SearchByNameAsync(SearchType.StartsWith, "Name with spaces");

		// Assert.
		Assert.IsEmpty(result);
	}

	[TestMethod]
	public async Task SearchByNameAsync_Rethrows_WhenTheApiReturnsAnotherError()
	{
		// Arrange.
		_mockConnection!.PostAsync(Arg.Any<string>(), Arg.Any<MultipartFormDataContent>())
			.Returns<Task<string>>(_ => throw new WotbApiException(504, "SOURCE_NOT_AVAILABLE"));

		// Act & Assert.
		await Assert.ThrowsExactlyAsync<WotbApiException>(() => _repository!.SearchByNameAsync(SearchType.StartsWith, "Name"));
	}
}
