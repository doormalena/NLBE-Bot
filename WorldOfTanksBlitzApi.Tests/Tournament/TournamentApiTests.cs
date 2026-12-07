namespace WorldOfTanksBlitzApi.Tests.Tournament;

using Microsoft.VisualStudio.TestTools.UnitTesting;
using NSubstitute;
using System.Net.Http;
using System.Threading.Tasks;
using WorldOfTanksBlitzApi.Interfaces;
using WorldOfTanksBlitzApi.Tournament;

[TestClass]
public class TournamentApiTests
{
	private const string ListJson = "{\"status\":\"ok\",\"data\":[]}";
	private const string InfoJson = "{\"status\":\"ok\",\"data\":{\"123\":{\"tournament_id\":123,\"title\":\"Blitz Cup\"}}}";

	private IWotbConnection? _connectionMock;

	[TestInitialize]
	public void Setup()
	{
		_connectionMock = Substitute.For<IWotbConnection>();
		_connectionMock.PostAsync(Arg.Any<string>(), Arg.Any<MultipartFormDataContent>()).Returns(ListJson);
		_connectionMock.PostAsync("tournaments/info/", Arg.Any<MultipartFormDataContent>()).Returns(InfoJson);
	}

	[TestMethod]
	public async Task ListAsync_PostsToTournamentsList_ThroughConnection()
	{
		// Act.
		string result = await Tournaments.ListAsync(_connectionMock!);

		// Assert.
		Assert.AreEqual(ListJson, result);
		await _connectionMock!.Received(1).PostAsync("tournaments/list/", Arg.Any<MultipartFormDataContent>());
	}

	[TestMethod]
	public async Task StageListAsync_PostsToTournamentsStages_ThroughConnection()
	{
		// Act.
		string result = await Stage.ListAsync(_connectionMock!, 123);

		// Assert.
		Assert.AreEqual(ListJson, result);
		await _connectionMock!.Received(1).PostAsync("tournaments/stages/", Arg.Any<MultipartFormDataContent>());
	}

	[TestMethod]
	public async Task LoadAsync_LoadsInfoAndStages_ThroughConnection()
	{
		// Act.
		WGTournament tournament = await WGTournament.LoadAsync(_connectionMock!, 123);

		// Assert.
		Assert.IsNotNull(tournament);
		await _connectionMock!.Received(1).PostAsync("tournaments/info/", Arg.Any<MultipartFormDataContent>());
		await _connectionMock!.Received(1).PostAsync("tournaments/stages/", Arg.Any<MultipartFormDataContent>());
	}
}
