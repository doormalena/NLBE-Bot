namespace NLBE_Bot.Tests.Services;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NLBE_Bot.Configuration;
using NLBE_Bot.Models;
using NLBE_Bot.Services;
using NSubstitute;
using System;
using System.Collections.Generic;
using WorldOfTanksBlitzApi.Interfaces;
using WorldOfTanksBlitzApi.Models;

[TestClass]
public class TankCardServiceTests
{
	private IVehiclesRepository? _vehiclesRepositoryMock;
	private IBlitzKitRepository? _blitzKitRepositoryMock;
	private ILogger<TankCardService>? _loggerMock;
	private BotOptions? _botOptions;
	private TankCardService? _service;

	[TestInitialize]
	public void Setup()
	{
		_vehiclesRepositoryMock = Substitute.For<IVehiclesRepository>();
		_blitzKitRepositoryMock = Substitute.For<IBlitzKitRepository>();
		_loggerMock = Substitute.For<ILogger<TankCardService>>();
		_botOptions = new BotOptions()
		{
			BlitzKitApi = new() { BaseUri = "https://kit.example/api/", TankPageBaseUri = "https://kit.example/tanks/" }
		};
		_service = new TankCardService(_vehiclesRepositoryMock, _blitzKitRepositoryMock, Options.Create(_botOptions), _loggerMock);
	}

	[TestMethod]
	public void Constructor_ThrowsArgumentNullException_WhenAnyDependencyIsNull()
	{
		// Act and assert.
		Assert.ThrowsExactly<ArgumentNullException>(() => new TankCardService(null!, _blitzKitRepositoryMock!, Options.Create(_botOptions!), _loggerMock!));
		Assert.ThrowsExactly<ArgumentNullException>(() => new TankCardService(_vehiclesRepositoryMock!, null!, Options.Create(_botOptions!), _loggerMock!));
		Assert.ThrowsExactly<ArgumentNullException>(() => new TankCardService(_vehiclesRepositoryMock!, _blitzKitRepositoryMock!, null!, _loggerMock!));
		Assert.ThrowsExactly<ArgumentNullException>(() => new TankCardService(_vehiclesRepositoryMock!, _blitzKitRepositoryMock!, Options.Create(_botOptions!), null!));
	}

	[TestMethod]
	public async Task GetCardAsync_ReturnsTheNameLinkPictureAndDetails_WhenTheTankIsKnown()
	{
		// Arrange.
		SetupTank(Vehicle(1841, "WZ-120", "china", "mediumTank", 9), slug: "wz-120");

		// Act.
		TankCard card = await _service!.GetCardAsync("wz-120");

		// Assert.
		Assert.AreEqual("WZ-120", card.Name);
		Assert.AreEqual("https://kit.example/tanks/wz-120", card.Url);
		Assert.AreEqual("https://kit.example/api/tanks/1841/icons/big.webp", card.ImageUrl);
		Assert.AreEqual("\uD83C\uDDE8\uD83C\uDDF3 China \u00B7 Medium Tank \u00B7 Tier IX \u00B7 Tech tree", card.Details);
	}

	[TestMethod]
	[DataRow("china", "\uD83C\uDDE8\uD83C\uDDF3 China")]
	[DataRow("ussr", "\uD83C\uDDF7\uD83C\uDDFA USSR")]
	[DataRow("germany", "\uD83C\uDDE9\uD83C\uDDEA Germany")]
	[DataRow("usa", "\uD83C\uDDFA\uD83C\uDDF8 USA")]
	[DataRow("uk", "\uD83C\uDDEC\uD83C\uDDE7 UK")]
	[DataRow("france", "\uD83C\uDDEB\uD83C\uDDF7 France")]
	[DataRow("japan", "\uD83C\uDDEF\uD83C\uDDF5 Japan")]
	[DataRow("european", "\uD83C\uDDEA\uD83C\uDDFA European")]
	[DataRow("other", "Other")]
	[DataRow("atlantis", "atlantis")]
	[DataRow("", "")]
	public void FormatDetails_ShowsTheNationInEnglishWithAFlag_WhenNoApplicationEmojiIsConfigured(string nation, string expected)
	{
		// Act.
		string details = _service!.FormatDetails(Vehicle(1, "Tank", nation, "heavyTank", 8), collector: false);

		// Assert.
		Assert.AreEqual(expected.Length > 0 ? expected + " \u00B7 Heavy Tank \u00B7 Tier VIII \u00B7 Tech tree" : "Heavy Tank \u00B7 Tier VIII \u00B7 Tech tree", details);
	}

	[TestMethod]
	public void FormatDetails_ShowsTheApplicationEmoji_WhenItsIdIsConfigured()
	{
		// Arrange.
		_botOptions!.WeeklyEvent.NationEmojis["china"] = 123456789;

		// Act.
		string details = _service!.FormatDetails(Vehicle(1, "Tank", "china", "mediumTank", 9), collector: false);

		// Assert.
		Assert.AreEqual("<:nation_china:123456789> China \u00B7 Medium Tank \u00B7 Tier IX \u00B7 Tech tree", details);
	}

	[TestMethod]
	public void FormatDetails_ShowsTheFlag_WhenTheConfiguredEmojiIdIsZero()
	{
		// Arrange.
		_botOptions!.WeeklyEvent.NationEmojis["china"] = 0;

		// Act.
		string details = _service!.FormatDetails(Vehicle(1, "Tank", "china", "mediumTank", 9), collector: false);

		// Assert.
		Assert.StartsWith("\uD83C\uDDE8\uD83C\uDDF3 China", details);
	}

	[TestMethod]
	public void FormatDetails_ShowsNoIcon_WhenTheNationHasNeitherEmojiNorFlag()
	{
		// Arrange.
		_botOptions!.WeeklyEvent.NationEmojis["other"] = 42;

		// Act.
		string withEmoji = _service!.FormatDetails(Vehicle(1, "Tank", "other", "lightTank", 1), collector: false);
		_botOptions.WeeklyEvent.NationEmojis.Clear();
		string without = _service.FormatDetails(Vehicle(1, "Tank", "other", "lightTank", 1), collector: false);

		// Assert.
		Assert.AreEqual("<:nation_other:42> Other \u00B7 Light Tank \u00B7 Tier I \u00B7 Tech tree", withEmoji);
		Assert.AreEqual("Other \u00B7 Light Tank \u00B7 Tier I \u00B7 Tech tree", without);
	}

	[TestMethod]
	[DataRow("lightTank", 1, "Light Tank \u00B7 Tier I")]
	[DataRow("mediumTank", 5, "Medium Tank \u00B7 Tier V")]
	[DataRow("heavyTank", 8, "Heavy Tank \u00B7 Tier VIII")]
	[DataRow("AT-SPG", 10, "Tank Destroyer \u00B7 Tier X")]
	[DataRow("unknown", 0, "")]
	[DataRow("", 11, "")]
	public void FormatDetails_ShowsTheClassAndTheTierAsARomanNumeral_WhenTheyAreKnown(string type, int tier, string expected)
	{
		// Act.
		string details = _service!.FormatDetails(Vehicle(1, "Tank", string.Empty, type, tier), collector: false);

		// Assert.
		Assert.AreEqual(expected.Length > 0 ? expected + " \u00B7 Tech tree" : "Tech tree", details);
	}

	[TestMethod]
	[DataRow(false, false, "Tech tree")]
	[DataRow(true, false, "Premium")]
	[DataRow(false, true, "Collector")]
	[DataRow(true, true, "Collector")]
	public void FormatDetails_ShowsTheKindOfTank_WhenItIsTechTreePremiumOrCollector(bool premium, bool collector, string expected)
	{
		// Arrange.
		WotbVehicle vehicle = Vehicle(1, "Tank", string.Empty, string.Empty, 0);
		vehicle.IsPremium = premium;

		// Act.
		string details = _service!.FormatDetails(vehicle, collector);

		// Assert.
		Assert.AreEqual(expected, details);
	}

	[TestMethod]
	public async Task GetCardAsync_ShowsCollector_WhenBlitzKitSaysSo()
	{
		// Arrange.
		SetupTank(Vehicle(5, "Lion", "european", "mediumTank", 10), slug: "lion", collector: true);

		// Act.
		TankCard card = await _service!.GetCardAsync("Lion");

		// Assert.
		Assert.EndsWith("Collector", card.Details);
	}

	[TestMethod]
	public async Task GetCardAsync_HasNoLinkAndLogsWarning_WhenBlitzKitDoesNotKnowTheTank()
	{
		// Arrange.
		SetupTank(Vehicle(1841, "WZ-120", "china", "mediumTank", 9), slug: null);

		// Act.
		TankCard card = await _service!.GetCardAsync("WZ-120");

		// Assert.
		Assert.AreEqual(string.Empty, card.Url);
		Assert.AreEqual("https://kit.example/api/tanks/1841/icons/big.webp", card.ImageUrl);
		Assert.EndsWith("Tech tree", card.Details);
		VerifyLogged(LogLevel.Warning, "Tank WZ-120 (1841) not found in the BlitzKit tank definitions");
	}

	[TestMethod]
	public async Task GetCardAsync_ReturnsTheCardWithTheCurrentName_WhenAnOldNameIsGiven()
	{
		// Arrange.
		WotbVehicle vehicle = Vehicle(16897, "Obj. 140", "ussr", "mediumTank", 10);
		vehicle.Aliases = ["Object 140"];
		SetupTank(vehicle, slug: "obj-140");

		// Act.
		TankCard card = await _service!.GetCardAsync("Object 140");

		// Assert.
		Assert.AreEqual("Obj. 140", card.Name);
	}

	[TestMethod]
	public async Task GetCardAsync_HasNoPicture_WhenTheTankHasNoId()
	{
		// Arrange.
		SetupTank(Vehicle(0, "Tank", "usa", "heavyTank", 6), slug: "tank");

		// Act.
		TankCard card = await _service!.GetCardAsync("Tank");

		// Assert.
		Assert.AreEqual(string.Empty, card.ImageUrl);
	}

	[TestMethod]
	[DataRow(false, "loaded")]
	[DataRow(true, "not loaded")]
	public async Task GetCardAsync_ReturnsTheNameOnlyAndLogsWarning_WhenTheTankIsNotInTheVehicleList(bool listMissing, string loaded)
	{
		// Arrange.
		_vehiclesRepositoryMock!.GetAllAsync().Returns(listMissing ? null : new Dictionary<string, WotbVehicle>());

		// Act.
		TankCard card = await _service!.GetCardAsync("Nonexistent");

		// Assert.
		Assert.AreEqual(TankCard.Unknown("Nonexistent"), card);
		VerifyLogged(LogLevel.Warning, "Tank Nonexistent not found in the WotB vehicle list (" + loaded + ")");
	}

	[TestMethod]
	public void NationEmojiName_ReturnsTheNameOfTheApplicationEmoji_WhenCalled()
	{
		// Act and assert.
		Assert.AreEqual("nation_china", TankCardService.NationEmojiName("china"));
	}

	private void SetupTank(WotbVehicle vehicle, string? slug, bool collector = false)
	{
		_vehiclesRepositoryMock!.GetAllAsync().Returns(new Dictionary<string, WotbVehicle> { [vehicle.TankId.ToString()] = vehicle });
		_blitzKitRepositoryMock!.FindVehicleAsync(vehicle.TankId).Returns(slug == null ? null : new WotbVehicle { TankId = vehicle.TankId, Name = vehicle.Name, Slug = slug, IsCollector = collector });
	}

	private static WotbVehicle Vehicle(long id, string name, string nation, string type, int tier)
	{
		return new WotbVehicle { TankId = id, Name = name, Nation = nation, Type = type, Tier = tier };
	}

	private void VerifyLogged(LogLevel level, string text)
	{
		_loggerMock!.Received(1).Log(
			level,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains(text)),
			null,
			Arg.Any<Func<object, Exception?, string>>());
	}
}
