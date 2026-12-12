namespace WorldOfTanksBlitzApi.Tests.Repositories;

using Microsoft.VisualStudio.TestTools.UnitTesting;
using NSubstitute;
using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading.Tasks;
using WorldOfTanksBlitzApi.Interfaces;
using WorldOfTanksBlitzApi.Models;
using WorldOfTanksBlitzApi.Repositories;

[TestClass]
public class BlitzstarsRepositoryTests
{
	private const long AccountId = 123;
	private const string RelativeUrl = "tankhistories/for/123";

	private IBlitzstarsConnection? _connectionMock;
	private BlitzstarsRepository? _repository;

	[TestInitialize]
	public void Setup()
	{
		_connectionMock = Substitute.For<IBlitzstarsConnection>();
		_repository = new BlitzstarsRepository(_connectionMock);
	}

	[TestMethod]
	public void Constructor_ThrowsArgumentNullException_WhenConnectionIsNull()
	{
		// Act & Assert.
		Assert.ThrowsExactly<ArgumentNullException>(() => new BlitzstarsRepository(null!));
	}

	[TestMethod]
	public async Task GetTankHistoriesAsync_ReturnsHistories_WhenBlitzstarsTracksTheAccount()
	{
		// Arrange.
		const string json = """
			[{"_id":"5aeb6c98","account_id":123,"tank_id":2817,"last_battle_time":1525392024,"region":"eu","update_type":30,"wn8":1234.5,"all":{"battles":150,"wins":80}},
			 {"_id":"5aeb6c99","account_id":123,"tank_id":3329,"last_battle_time":1525392100,"all":{"battles":7}}]
			""";
		_connectionMock!.GetAsync(BlitzstarsRepository.TankHistoriesRequest, RelativeUrl).Returns(json);

		// Act.
		IReadOnlyList<BlitzstarsTankHistory>? result = await _repository!.GetTankHistoriesAsync(AccountId);

		// Assert.
		Assert.IsNotNull(result);
		Assert.HasCount(2, result);
		BlitzstarsTankHistory first = result[0];
		Assert.AreEqual("5aeb6c98", first.Id);
		Assert.AreEqual(AccountId, first.AccountId);
		Assert.AreEqual(2817, first.TankId);
		Assert.AreEqual(new DateTime(2018, 5, 4, 0, 0, 24, DateTimeKind.Utc), first.LastBattleTime);
		Assert.AreEqual(DateTimeKind.Utc, first.LastBattleTime.Kind);
		Assert.AreEqual(30, first.UpdateType);
		Assert.AreEqual(150, first.All?.Battles);
		Assert.IsNull(result[1].UpdateType);
	}

	[TestMethod]
	public async Task GetTankHistoriesAsync_ReturnsNull_WhenBlitzstarsDoesNotTrackTheAccount()
	{
		// Arrange.
		_connectionMock!.GetAsync(BlitzstarsRepository.TankHistoriesRequest, RelativeUrl).Returns("null");

		// Act.
		IReadOnlyList<BlitzstarsTankHistory>? result = await _repository!.GetTankHistoriesAsync(AccountId);

		// Assert.
		Assert.IsNull(result);
	}

	[TestMethod]
	public async Task GetTankHistoriesAsync_PropagatesException_WhenConnectionFails()
	{
		// Arrange.
		_connectionMock!.GetAsync(BlitzstarsRepository.TankHistoriesRequest, RelativeUrl).Returns(Task.FromException<string>(new HttpRequestException("down")));

		// Act & Assert.
		await Assert.ThrowsExactlyAsync<HttpRequestException>(() => _repository!.GetTankHistoriesAsync(AccountId));
	}
}
