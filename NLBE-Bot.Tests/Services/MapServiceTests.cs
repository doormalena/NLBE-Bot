namespace NLBE_Bot.Tests.Services;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NLBE_Bot.Configuration;
using NLBE_Bot.Services;
using NSubstitute;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using WorldOfTanksBlitzApi.Interfaces;
using WorldOfTanksBlitzApi.Models;
using WorldOfTanksBlitzApi.Repositories;

[TestClass]
public class MapServiceTests
{
	private const string BaseUri = "https://raw.githubusercontent.test/maps/";

	private ILogger<MapService> _loggerMock = null!;
	private IOptions<BotOptions> _options = null!;
	private IMapsRepository _mapRepositoryMock = null!;
	private MapService _mapService = null!;

	[TestInitialize]
	public void Setup()
	{
		_loggerMock = Substitute.For<ILogger<MapService>>();
		_options = Options.Create(new BotOptions
		{
			MapImages = new()
			{
				BaseUri = BaseUri,
				PageBaseUri = "https://maps.example/maps"
			}
		});
		_mapRepositoryMock = Substitute.For<IMapsRepository>();
		_mapService = new MapService(_options, _loggerMock, _mapRepositoryMock);
	}

	[TestMethod]
	public async Task GetAllMaps_LinksEachMapToItsImage()
	{
		// Arrange.
		_mapRepositoryMock.GetAllAsync().Returns(new Dictionary<string, MapInfo>
		{
			["9"] = new MapInfo { Id = 9, Name = "Himmelsdorf", Image = "himmelsdorf.png" },
			["60"] = new MapInfo { Id = 60, Name = "Mines - Hill", Image = "rudniki.png" }
		});

		// Act.
		Dictionary<string, MapInfo> result = await _mapService.GetAllMaps();

		// Assert.
		Assert.AreEqual("https://raw.githubusercontent.test/maps/himmelsdorf.png", result["9"].ImageUrl);
		Assert.AreEqual("https://raw.githubusercontent.test/maps/rudniki.png", result["60"].ImageUrl);
		Assert.IsFalse(_loggerMock.ReceivedCalls().Any(call => call.GetMethodInfo().Name == nameof(ILogger.Log)));
	}

	[TestMethod]
	public async Task GetAllMaps_LogsTheMapsWithoutAnImageOnceAtDebug()
	{
		// Arrange.
		_mapRepositoryMock.GetAllAsync().Returns(new Dictionary<string, MapInfo>
		{
			["9"] = new MapInfo { Id = 9, Name = "Himmelsdorf", Image = "himmelsdorf.png" },
			["70"] = new MapInfo { Id = 70, Name = "Sea of Tranquility" },
			["71"] = new MapInfo { Id = 71, Name = "Wasteland" }
		});

		// Act.
		Dictionary<string, MapInfo> result = await _mapService.GetAllMaps();

		// Assert.
		Assert.IsNull(result["70"].ImageUrl);
		_loggerMock.Received(1).Log(
			LogLevel.Debug,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString() == "2 of 3 maps have no image: Sea of Tranquility, Wasteland."),
			null,
			Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task GetAllMaps_ReturnsNoMaps_WhenRepositoryReturnsNull()
	{
		// Arrange.
		_mapRepositoryMock.GetAllAsync().Returns((Dictionary<string, MapInfo>?) null);

		// Act.
		Dictionary<string, MapInfo> result = await _mapService.GetAllMaps();

		// Assert.
		Assert.IsEmpty(result);
		_loggerMock.Received(1).Log(
			LogLevel.Warning,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o.ToString() == "The map data could not be loaded; replays are shown without map images."),
			null,
			Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task GetAllMaps_LinksEachMapToItsPage()
	{
		// Arrange.
		_mapRepositoryMock.GetAllAsync().Returns(new Dictionary<string, MapInfo>
		{
			["60"] = new MapInfo { Id = 60, Key = "rudniki_01", Name = "Mines - Hill" },
			["99"] = new MapInfo { Id = 99, Name = "Without a key" }
		});

		// Act.
		Dictionary<string, MapInfo> result = await _mapService.GetAllMaps();

		// Assert.
		Assert.AreEqual("https://maps.example/maps/rudniki_01/", result["60"].PageUrl);
		Assert.AreEqual(string.Empty, result["99"].PageUrl);
	}

	[TestMethod]
	public async Task GetAllMaps_HasAnImageForEveryMapInTheResources()
	{
		// Arrange.
		_mapService = new MapService(_options, _loggerMock, new MapsRepository());

		// Act.
		Dictionary<string, MapInfo> result = await _mapService.GetAllMaps();

		// Assert.
		Assert.IsEmpty(result.Values.Where(map => map.ImageUrl == null).Select(map => map.Name), "Maps without an image in Maps.json.");
		Assert.AreEqual(BaseUri + "himmelsdorf.png", result["9"].ImageUrl);
		Assert.AreEqual(BaseUri + "moon.jpg", result["70"].ImageUrl);
		Assert.AreEqual(BaseUri + "rudniki.png", result["60"].ImageUrl, "Mines - Hill uses the image of Mines.");
	}

	[TestMethod]
	public void Constructor_ThrowsArgumentNullException_WhenAnyDependencyIsNull()
	{
		// Act & Assert.
		Assert.ThrowsExactly<ArgumentNullException>(() => new MapService(null!, _loggerMock, _mapRepositoryMock));
		Assert.ThrowsExactly<ArgumentNullException>(() => new MapService(_options, null!, _mapRepositoryMock));
		Assert.ThrowsExactly<ArgumentNullException>(() => new MapService(_options, _loggerMock, null!));
	}
}
