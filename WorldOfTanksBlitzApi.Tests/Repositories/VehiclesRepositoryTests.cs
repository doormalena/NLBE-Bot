namespace WorldOfTanksBlitzApi.Tests.Repositories;

using NSubstitute;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using WorldOfTanksBlitzApi.Interfaces;
using WorldOfTanksBlitzApi.Models;
using WorldOfTanksBlitzApi.Repositories;

[TestClass]
public class VehiclesRepositoryTests
{
	private IWotbConnection? _connectionMock;
	private IBlitzKitRepository? _blitzKitRepositoryMock;
	private VehiclesRepository? _repository;

	[TestInitialize]
	public void Setup()
	{
		_connectionMock = Substitute.For<IWotbConnection>();
		_blitzKitRepositoryMock = Substitute.For<IBlitzKitRepository>();
		_repository = new VehiclesRepository(_connectionMock, _blitzKitRepositoryMock);
	}

	#region GetByIdAsync Tests

	[TestMethod]
	public async Task GetByIdAsync_ReturnsVehicle_WhenApiReturnsData()
	{
		// Arrange
		long tankId = 123;
		string json = $$"""
		{
			"data": {
				"{{tankId}}": {
					"tank_id": {{tankId}},
					"name": "Tank A",
					"description": "Desc A",
					"tier": 7,
					"type": "medium",
					"nation": "usa",
					"is_premium": false,
					"engines": [1,2],
					"guns": [3,4],
					"suspensions": [5],
					"turrets": [6]
				}
			}
		}
		""";

		_connectionMock!.PostAsync(Arg.Any<string>(), Arg.Any<MultipartFormDataContent>())
			.Returns(Task.FromResult(json));

		// Act
		WotbVehicle? vehicle = await _repository!.GetByIdAsync(tankId);

		// Assert
		Assert.IsNotNull(vehicle);
		Assert.AreEqual(tankId, vehicle.TankId);
		Assert.AreEqual("Tank A", vehicle.Name);
		Assert.AreEqual(7, vehicle.Tier);
		Assert.AreEqual("medium", vehicle.Type);
		Assert.AreEqual("usa", vehicle.Nation);
		Assert.IsFalse(vehicle.IsPremium);
		Assert.HasCount(2, vehicle.Engines);
		Assert.HasCount(2, vehicle.Guns);
		Assert.HasCount(1, vehicle.Suspensions);
		Assert.HasCount(1, vehicle.Turrets);
		await _blitzKitRepositoryMock!.DidNotReceiveWithAnyArgs().GetVehicleAsync(default);
	}

	[TestMethod]
	[DataRow("{\"data\": null}")]
	[DataRow("{\"data\":{}}")]
	public async Task GetByIdAsync_ReturnsNull_WhenNeitherTheApiNorBlitzKitKnowTheTank(string json)
	{
		// Arrange
		long tankId = 123;
		_connectionMock!.PostAsync(Arg.Any<string>(), Arg.Any<MultipartFormDataContent>())
			.Returns(Task.FromResult(json));

		// Act
		WotbVehicle? vehicle = await _repository!.GetByIdAsync(tankId);

		// Assert
		Assert.IsNull(vehicle);
		await _blitzKitRepositoryMock!.Received(1).GetVehicleAsync(tankId);
	}

	[TestMethod]
	public async Task GetByIdAsync_ReturnsTheSameNameAsTheList_WhenBothKnowTheTank()
	{
		// Arrange
		SetupObject140FromWargaming();
		SetupBlitzKit(new WotbVehicle { TankId = 16897, Name = "Obj. 140", FullName = "Object 140" });

		// Act
		WotbVehicle? vehicle = await _repository!.GetByIdAsync(16897);

		// Assert
		Assert.IsNotNull(vehicle);
		Assert.AreEqual("Obj. 140", vehicle.Name);
		Assert.Contains("Object 140", vehicle.Aliases);
		await _blitzKitRepositoryMock!.DidNotReceiveWithAnyArgs().GetVehicleAsync(default);
	}

	[TestMethod]
	public async Task GetByIdAsync_ReturnsTheBlitzKitTank_WhenTheApiDoesNotKnowIt()
	{
		// Arrange
		const long lionId = 18049;
		_connectionMock!.PostAsync(Arg.Any<string>(), Arg.Any<MultipartFormDataContent>())
			.Returns(Task.FromResult("""{"status":"ok","meta":{"count":1},"data":{"18049":null}}"""));
		WotbVehicle lion = new()
		{
			TankId = lionId,
			Name = "Lion",
			Tier = 10
		};
		_blitzKitRepositoryMock!.GetVehicleAsync(lionId).Returns(lion);

		// Act
		WotbVehicle? vehicle = await _repository!.GetByIdAsync(lionId);

		// Assert
		Assert.AreSame(lion, vehicle);
	}

	[TestMethod]
	public void Constructor_ThrowsArgumentNullException_WhenAnyDependencyIsNull()
	{
		// Act & Assert
		Assert.ThrowsExactly<ArgumentNullException>(() => new VehiclesRepository(null!, _blitzKitRepositoryMock!));
		Assert.ThrowsExactly<ArgumentNullException>(() => new VehiclesRepository(_connectionMock!, null!));
	}

	#endregion

	#region GetAllAsync Tests

	[TestMethod]
	public async Task GetAllAsync_ReturnsVehicles_WhenApiReturnsData()
	{
		// Arrange.
		string vehiclesJson = """
    {
        "101": {
            "tank_id": 101,
            "name": "Tank A",
            "description": "Desc A",
            "tier": 5,
            "type": "medium",
            "nation": "usa",
            "is_premium": false,
            "engines": [1],
            "guns": [2],
            "suspensions": [3],
            "turrets": [4]
        },
        "202": {
            "tank_id": 202,
            "name": "Tank B",
            "description": "Desc B",
            "tier": 8,
            "type": "heavy",
            "nation": "germany",
            "is_premium": true,
            "engines": [10, 11],
            "guns": [20],
            "suspensions": [30],
            "turrets": [40, 41]
        }
    }
    """;

		string apiResponse = $"{{\"data\": {vehiclesJson} }}";

		_connectionMock!.PostAsync(Arg.Any<string>(), Arg.Any<MultipartFormDataContent>())
			.Returns(Task.FromResult(apiResponse));

		// Act.
		Dictionary<string, WotbVehicle>? vehicles = await _repository!.GetAllAsync();

		// Assert.
		Assert.IsNotNull(vehicles);
		Assert.HasCount(2, vehicles);

		Assert.IsTrue(vehicles.ContainsKey("101"));
		Assert.AreEqual(101, vehicles["101"].TankId);
		Assert.AreEqual("Tank A", vehicles["101"].Name);
		Assert.AreEqual(5, vehicles["101"].Tier);
		Assert.AreEqual("medium", vehicles["101"].Type);
		Assert.AreEqual("usa", vehicles["101"].Nation);
		Assert.IsFalse(vehicles["101"].IsPremium);
		Assert.HasCount(1, vehicles["101"].Engines);
		Assert.HasCount(1, vehicles["101"].Guns);
		Assert.HasCount(1, vehicles["101"].Suspensions);
		Assert.HasCount(1, vehicles["101"].Turrets);

		Assert.IsTrue(vehicles.ContainsKey("202"));
		Assert.AreEqual(202, vehicles["202"].TankId);
		Assert.AreEqual("Tank B", vehicles["202"].Name);
		Assert.AreEqual(8, vehicles["202"].Tier);
		Assert.AreEqual("heavy", vehicles["202"].Type);
		Assert.AreEqual("germany", vehicles["202"].Nation);
		Assert.IsTrue(vehicles["202"].IsPremium);
		Assert.HasCount(2, vehicles["202"].Engines);
		Assert.HasCount(1, vehicles["202"].Guns);
		Assert.HasCount(1, vehicles["202"].Suspensions);
		Assert.HasCount(2, vehicles["202"].Turrets);
	}

	[TestMethod]
	public async Task GetAllAsync_ReturnsNull_WhenApiReturnsNullData()
	{
		// Arrange.
		string apiResponse = "{\"data\": null}";

		_connectionMock!.PostAsync(Arg.Any<string>(), Arg.Any<MultipartFormDataContent>())
			.Returns(Task.FromResult(apiResponse));

		// Act.
		Dictionary<string, WotbVehicle>? vehicles = await _repository!.GetAllAsync();

		// Assert.
		Assert.IsNull(vehicles);
	}

	[TestMethod]
	public async Task GetAllAsync_ReturnsNull_WhenDataNodeMissing()
	{
		// Arrange.
		string apiResponse = """
    {
        "meta": {},
        "status": "ok"
    }
    """;

		_connectionMock!.PostAsync(Arg.Any<string>(), Arg.Any<MultipartFormDataContent>())
			.Returns(Task.FromResult(apiResponse));

		// Act.
		Dictionary<string, WotbVehicle>? vehicles = await _repository!.GetAllAsync();

		// Assert.
		Assert.IsNull(vehicles);
	}

	[TestMethod]
	public async Task GetAllAsync_ReturnsEmptyDictionary_WhenDataIsEmptyObject()
	{
		// Arrange.
		string apiResponse = "{\"data\": {}}";

		_connectionMock!.PostAsync(Arg.Any<string>(), Arg.Any<MultipartFormDataContent>())
			.Returns(Task.FromResult(apiResponse));

		// Act.
		Dictionary<string, WotbVehicle>? vehicles = await _repository!.GetAllAsync();

		// Assert.
		Assert.IsNotNull(vehicles);
		Assert.IsEmpty(vehicles);
	}

	[TestMethod]
	public async Task GetAllAsync_AddsTheTank_WhenOnlyBlitzKitKnowsIt()
	{
		// Arrange.
		SetupObject140FromWargaming();
		WotbVehicle is7 = new()
		{
			TankId = 7169,
			Name = "IS-7",
			Tier = 10
		};
		SetupBlitzKit(is7);

		// Act.
		Dictionary<string, WotbVehicle>? vehicles = await _repository!.GetAllAsync();

		// Assert.
		Assert.IsNotNull(vehicles);
		Assert.HasCount(2, vehicles);
		Assert.AreSame(is7, vehicles["7169"]);
	}

	[TestMethod]
	public async Task GetAllAsync_ReturnsTheTankOnceWithTheNameOfBlitzKitAndTheDataOfWargaming_WhenBothKnowIt()
	{
		// Arrange.
		SetupObject140FromWargaming();
		SetupBlitzKit(new WotbVehicle { TankId = 16897, Name = "Obj. 140", FullName = "Object 140", Tier = 9 });

		// Act.
		Dictionary<string, WotbVehicle>? vehicles = await _repository!.GetAllAsync();

		// Assert.
		Assert.IsNotNull(vehicles);
		Assert.HasCount(1, vehicles);
		Assert.AreEqual("Obj. 140", vehicles["16897"].Name);
		Assert.AreEqual(10, vehicles["16897"].Tier);
		string[] expectedAliases = ["Object 140"];
		CollectionAssert.AreEqual(expectedAliases, vehicles["16897"].Aliases.ToArray());
	}

	[TestMethod]
	public async Task GetAllAsync_GivesTheTierOfEachSource_SoADifferenceCanBeSeen()
	{
		// Arrange.
		SetupObject140FromWargaming();
		SetupBlitzKit(new WotbVehicle { TankId = 16897, Name = "Obj. 140", Tier = 9 }, new WotbVehicle { TankId = 7169, Name = "IS-7", Tier = 10 });

		// Act. BlitzKit gives the same objects every time.
		await _repository!.GetAllAsync();
		Dictionary<string, WotbVehicle>? vehicles = await _repository!.GetAllAsync();

		// Assert.
		Assert.AreEqual((10, 9), (vehicles!["16897"].WargamingTier, vehicles["16897"].BlitzKitTier));
		Assert.AreEqual((null, 10), (vehicles["7169"].WargamingTier, vehicles["7169"].BlitzKitTier));
	}

	[TestMethod]
	public async Task GetAllAsync_GivesOnlyTheTierOfWargaming_WhenBlitzKitIsUnavailable()
	{
		// Arrange.
		SetupObject140FromWargaming();
		_blitzKitRepositoryMock!.GetAllVehiclesAsync().Returns((IReadOnlyDictionary<long, WotbVehicle>?) null);

		// Act.
		Dictionary<string, WotbVehicle>? vehicles = await _repository!.GetAllAsync();

		// Assert.
		Assert.AreEqual((10, null), (vehicles!["16897"].WargamingTier, vehicles["16897"].BlitzKitTier));
	}

	[TestMethod]
	public async Task GetAllAsync_KeepsTheNameOfWargaming_WhenBlitzKitGivesTwoTanksTheSameName()
	{
		// Arrange.
		_connectionMock!.PostAsync(Arg.Any<string>(), Arg.Any<MultipartFormDataContent>())
			.Returns("""{"data": {"2145": {"tank_id": 2145, "name": "Type 97 Chi-Ha"}, "4401": {"tank_id": 4401, "name": "Type 2597 Chi-Ha"}}}""");
		SetupBlitzKit(new WotbVehicle { TankId = 2145, Name = "Chi-Ha" }, new WotbVehicle { TankId = 4401, Name = "Chi-Ha" });

		// Act.
		Dictionary<string, WotbVehicle>? vehicles = await _repository!.GetAllAsync();

		// Assert.
		Assert.IsNotNull(vehicles);
		Assert.AreEqual("Type 97 Chi-Ha", vehicles["2145"].Name);
		Assert.AreEqual("Type 2597 Chi-Ha", vehicles["4401"].Name);
		Assert.Contains("Chi-Ha", vehicles["2145"].Aliases);
	}

	[TestMethod]
	public async Task GetAllAsync_UsesTheNameOfBlitzKit_WhenOnlyATankThatWasRemovedHasTheSameName()
	{
		// Arrange.
		SetupObject140FromWargaming();
		SetupBlitzKit(new WotbVehicle { TankId = 16897, Name = "Obj. 140" }, new WotbVehicle { TankId = 1, Name = "Obj. 140", IsDeprecated = true });

		// Act.
		Dictionary<string, WotbVehicle>? vehicles = await _repository!.GetAllAsync();

		// Assert.
		Assert.IsNotNull(vehicles);
		Assert.AreEqual("Obj. 140", vehicles["16897"].Name);
	}

	[TestMethod]
	public async Task GetAllAsync_KeepsTheNameOfWargaming_WhenBlitzKitHasNoName()
	{
		// Arrange.
		SetupObject140FromWargaming();
		SetupBlitzKit(new WotbVehicle { TankId = 16897 });

		// Act.
		Dictionary<string, WotbVehicle>? vehicles = await _repository!.GetAllAsync();

		// Assert.
		Assert.IsNotNull(vehicles);
		Assert.AreEqual("Object 140", vehicles["16897"].Name);
		Assert.IsEmpty(vehicles["16897"].Aliases);
	}

	[TestMethod]
	public async Task GetAllAsync_GivesTheFullNameAsAlias_WhenOnlyBlitzKitKnowsTheTank()
	{
		// Arrange.
		SetupObject140FromWargaming();
		SetupBlitzKit(new WotbVehicle { TankId = 1, Name = "Obj. 777 II", FullName = "Object 777 Version II", Tier = 10 });

		// Act.
		Dictionary<string, WotbVehicle>? vehicles = await _repository!.GetAllAsync();

		// Assert.
		Assert.IsNotNull(vehicles);
		Assert.AreEqual("Obj. 777 II", vehicles["1"].Name);
		Assert.Contains("Object 777 Version II", vehicles["1"].Aliases);
	}

	[TestMethod]
	public async Task GetAllAsync_LeavesOutTestTanksAndRemovedTanks_WhenOnlyBlitzKitKnowsThem()
	{
		// Arrange.
		SetupObject140FromWargaming();
		SetupBlitzKit(new WotbVehicle { TankId = 1, Name = "Zmije", IsTesting = true },
					  new WotbVehicle { TankId = 2, Name = "WarDuck", IsDeprecated = true });

		// Act.
		Dictionary<string, WotbVehicle>? vehicles = await _repository!.GetAllAsync();

		// Assert.
		Assert.IsNotNull(vehicles);
		Assert.HasCount(1, vehicles);
	}

	[TestMethod]
	public async Task GetAllAsync_ReturnsTheTanksOfWargaming_WhenBlitzKitIsUnavailable()
	{
		// Arrange.
		SetupObject140FromWargaming();
		_blitzKitRepositoryMock!.GetAllVehiclesAsync().Returns((IReadOnlyDictionary<long, WotbVehicle>?) null);

		// Act.
		Dictionary<string, WotbVehicle>? vehicles = await _repository!.GetAllAsync();

		// Assert.
		Assert.IsNotNull(vehicles);
		Assert.HasCount(1, vehicles);
	}

	private void SetupObject140FromWargaming()
	{
		_connectionMock!.PostAsync(Arg.Any<string>(), Arg.Any<MultipartFormDataContent>())
			.Returns("""{"data": {"16897": {"tank_id": 16897, "name": "Object 140", "tier": 10}}}""");
	}

	private void SetupBlitzKit(params WotbVehicle[] tanks)
	{
		_blitzKitRepositoryMock!.GetAllVehiclesAsync().Returns(tanks.ToDictionary(tank => tank.TankId));
	}

	#endregion
}
