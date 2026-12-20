namespace WorldOfTanksBlitzApi.Tests.Repositories;

using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using System;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;
using WorldOfTanksBlitzApi.Exceptions;
using WorldOfTanksBlitzApi.Interfaces;
using WorldOfTanksBlitzApi.Models;
using WorldOfTanksBlitzApi.Repositories;

[TestClass]
public class BlitzKitRepositoryTests
{
	private const string TanksUrl = "definitions/tanks.pb";

	/// <summary>
	/// The tank definitions with one tank: 18049, the Lion, tier 10.
	/// </summary>
	private static readonly byte[] LionDefinitions =
	[
		0x0A, 0x19,                         // tanks (field 1), entry of 25 bytes
		0x08, 0x81, 0x8D, 0x01,             //   key (field 1): 18049
		0x12, 0x13,                         //   value (field 2), definition of 19 bytes
		0x08, 0x81, 0x8D, 0x01,             //     id (field 1): 18049
		0x62, 0x0A,                         //     name (field 12), I18nString of 10 bytes
		0x0A, 0x08,                         //       locales (field 1), entry of 8 bytes
		0x0A, 0x02, 0x65, 0x6E,             //         key: "en"
		0x12, 0x02, 0x4C, 0x69,             //         value: "Li"
		0x80, 0x01, 0x0A                    //     tier (field 16): 10
	];

	private IBlitzKitConnection _connectionMock = null!;
	private ManualTimeProvider _timeProvider = null!;
	private ILogger<BlitzKitRepository> _loggerMock = null!;
	private BlitzKitRepository _repository = null!;

	[TestInitialize]
	public void Setup()
	{
		_connectionMock = Substitute.For<IBlitzKitConnection>();
		_connectionMock.GetBytesAsync(BlitzKitRepository.TankDefinitionsRequest, TanksUrl).Returns(LionDefinitions);
		_timeProvider = new ManualTimeProvider(new DateTimeOffset(2026, 12, 8, 20, 0, 0, TimeSpan.Zero));
		_loggerMock = Substitute.For<ILogger<BlitzKitRepository>>();
		_repository = new BlitzKitRepository(_connectionMock, _timeProvider, _loggerMock);
	}

	[TestCleanup]
	public void Cleanup()
	{
		_repository.Dispose();
	}

	[TestMethod]
	public void Constructor_ThrowsArgumentNullException_WhenAnyDependencyIsNull()
	{
		// Act & Assert.
		Assert.ThrowsExactly<ArgumentNullException>(() => new BlitzKitRepository(null!, _timeProvider, _loggerMock));
		Assert.ThrowsExactly<ArgumentNullException>(() => new BlitzKitRepository(_connectionMock, null!, _loggerMock));
		Assert.ThrowsExactly<ArgumentNullException>(() => new BlitzKitRepository(_connectionMock, _timeProvider, null!));
	}

	[TestMethod]
	public async Task FindVehicleAsync_ReturnsTheTank_WhenBlitzKitKnowsIt()
	{
		// Act.
		WotbVehicle? vehicle = await _repository.FindVehicleAsync(18049);

		// Assert.
		Assert.IsNotNull(vehicle);
		Assert.AreEqual("Li", vehicle.Name);
	}

	[TestMethod]
	public async Task FindVehicleAsync_ReturnsNullAndLogsDebug_WhenBlitzKitDoesNotKnowTheTank()
	{
		// Act.
		WotbVehicle? vehicle = await _repository.FindVehicleAsync(1);

		// Assert.
		Assert.IsNull(vehicle);
		_loggerMock.Received(1).Log(LogLevel.Debug, Arg.Any<EventId>(), Arg.Is<object>(o => o.ToString()!.Contains("Tank 1 is not in the BlitzKit tank definitions")), null, Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task GetVehicleAsync_ReturnsTheTankAndLogsInformation_WhenBlitzKitKnowsIt()
	{
		// Act.
		WotbVehicle? vehicle = await _repository.GetVehicleAsync(18049);

		// Assert.
		Assert.IsNotNull(vehicle);
		Assert.AreEqual("Li", vehicle.Name);
		Assert.AreEqual(10, vehicle.Tier);
		VerifyLogged(LogLevel.Information, "using BlitzKit instead");
	}

	[TestMethod]
	public async Task GetVehicleAsync_ReturnsNullAndLogsWarning_WhenBlitzKitDoesNotKnowTheTank()
	{
		// Act.
		WotbVehicle? vehicle = await _repository.GetVehicleAsync(1);

		// Assert.
		Assert.IsNull(vehicle);
		VerifyLogged(LogLevel.Warning, "not in the BlitzKit tank definitions either");
	}

	[TestMethod]
	public async Task GetVehicleAsync_DownloadsTheDefinitionsOnce_WithinTheCacheDuration()
	{
		// Act.
		await _repository.GetVehicleAsync(18049);
		_timeProvider.Advance(BlitzKitRepository.CacheDuration - TimeSpan.FromMinutes(1));
		await _repository.GetVehicleAsync(18049);

		// Assert.
		await _connectionMock.Received(1).GetBytesAsync(Arg.Any<string>(), Arg.Any<string>());
	}

	[TestMethod]
	public async Task GetVehicleAsync_DownloadsTheDefinitionsAgain_WhenTheCacheHasExpired()
	{
		// Act.
		await _repository.GetVehicleAsync(18049);
		_timeProvider.Advance(BlitzKitRepository.CacheDuration);
		await _repository.GetVehicleAsync(18049);

		// Assert.
		await _connectionMock.Received(2).GetBytesAsync(Arg.Any<string>(), Arg.Any<string>());
	}

	[TestMethod]
	[DynamicData(nameof(LoadFailures))]
	public async Task GetVehicleAsync_ReturnsNullAndLogsWarning_WhenTheDefinitionsCannotBeLoaded(Exception failure)
	{
		// Arrange.
		_connectionMock.GetBytesAsync(BlitzKitRepository.TankDefinitionsRequest, TanksUrl).ThrowsAsync(failure);

		// Act.
		WotbVehicle? vehicle = await _repository.GetVehicleAsync(18049);

		// Assert.
		Assert.IsNull(vehicle);
		VerifyLogged(LogLevel.Warning, "the tank stays unknown");
	}

	[TestMethod]
	public async Task GetVehicleAsync_ReturnsNull_WhenTheDefinitionsAreInvalid()
	{
		// Arrange.
		_connectionMock.GetBytesAsync(BlitzKitRepository.TankDefinitionsRequest, TanksUrl).Returns(new byte[] { 0x0B });

		// Act.
		WotbVehicle? vehicle = await _repository.GetVehicleAsync(18049);

		// Assert.
		Assert.IsNull(vehicle);
		VerifyLogged(LogLevel.Warning, "could not be loaded");
	}

	[TestMethod]
	public async Task GetVehicleAsync_KeepsThePreviousDefinitions_WhenTheyCannotBeRefreshed()
	{
		// Arrange.
		await _repository.GetVehicleAsync(18049);
		_timeProvider.Advance(BlitzKitRepository.CacheDuration);
		_connectionMock.GetBytesAsync(BlitzKitRepository.TankDefinitionsRequest, TanksUrl).ThrowsAsync(new HttpRequestException("down"));

		// Act.
		WotbVehicle? vehicle = await _repository.GetVehicleAsync(18049);

		// Assert.
		Assert.IsNotNull(vehicle);
		VerifyLogged(LogLevel.Warning, "using the previous ones");
	}

	public static Exception[][] LoadFailures =>
	[
		[new HttpRequestException("down")],
		[new InternalServerErrorException("502")],
		[new InvalidDataException("broken")]
	];

	private void VerifyLogged(LogLevel level, string text)
	{
		_loggerMock.Received(1).Log(
			level,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains(text)),
			Arg.Any<Exception?>(),
			Arg.Any<Func<object, Exception?, string>>());
	}

	/// <summary>
	/// A clock that only moves when the test advances it.
	/// </summary>
	private sealed class ManualTimeProvider(DateTimeOffset start) : TimeProvider
	{
		private DateTimeOffset _now = start;

		public void Advance(TimeSpan by)
		{
			_now += by;
		}

		public override DateTimeOffset GetUtcNow()
		{
			return _now;
		}
	}
}
