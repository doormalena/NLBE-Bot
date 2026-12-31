namespace WorldOfTanksBlitzApi.Tests.Repositories;

using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using System;
using System.Collections.Generic;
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
	private IBlitzKitCache _cacheMock = null!;
	private ManualTimeProvider _timeProvider = null!;
	private ILogger<BlitzKitRepository> _loggerMock = null!;
	private BlitzKitRepository _repository = null!;

	public TestContext TestContext { get; set; } = null!;

	[TestInitialize]
	public void Setup()
	{
		_connectionMock = Substitute.For<IBlitzKitConnection>();
		_connectionMock.GetBytesAsync(BlitzKitRepository.TankDefinitionsRequest, TanksUrl).Returns(LionDefinitions);
		_cacheMock = Substitute.For<IBlitzKitCache>();
		_cacheMock.ReadAsync().Returns((BlitzKitCacheEntry?) null);
		_timeProvider = new ManualTimeProvider(new DateTimeOffset(2026, 12, 8, 20, 0, 0, TimeSpan.Zero));
		_loggerMock = Substitute.For<ILogger<BlitzKitRepository>>();
		_repository = new BlitzKitRepository(_connectionMock, _cacheMock, _timeProvider, _loggerMock);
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
		Assert.ThrowsExactly<ArgumentNullException>(() => new BlitzKitRepository(null!, _cacheMock, _timeProvider, _loggerMock));
		Assert.ThrowsExactly<ArgumentNullException>(() => new BlitzKitRepository(_connectionMock, null!, _timeProvider, _loggerMock));
		Assert.ThrowsExactly<ArgumentNullException>(() => new BlitzKitRepository(_connectionMock, _cacheMock, null!, _loggerMock));
		Assert.ThrowsExactly<ArgumentNullException>(() => new BlitzKitRepository(_connectionMock, _cacheMock, _timeProvider, null!));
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
	public async Task GetVehicleAsync_DownloadsTheDefinitionsOnce_WhenThereIsNoCopy()
	{
		// Act.
		await _repository.GetVehicleAsync(18049);
		_timeProvider.Advance(BlitzKitRepository.CacheDuration);
		await _repository.GetVehicleAsync(18049);

		// Assert.
		await _connectionMock.Received(1).GetBytesAsync(Arg.Any<string>(), Arg.Any<string>());
		await _cacheMock.Received(1).WriteAsync(LionDefinitions);
	}

	[TestMethod]
	public async Task GetVehicleAsync_UsesTheSavedDefinitionsWithoutADownload_AfterARestart()
	{
		// Arrange.
		// Also when they are old: a lookup never waits for BlitzKit when there is a copy.
		_cacheMock.ReadAsync().Returns(new BlitzKitCacheEntry(LionDefinitions, _timeProvider.GetUtcNow().AddDays(-30)));

		// Act.
		WotbVehicle? vehicle = await _repository.GetVehicleAsync(18049);

		// Assert.
		Assert.IsNotNull(vehicle);
		await _connectionMock.DidNotReceiveWithAnyArgs().GetBytesAsync(default!, default!);
	}

	[TestMethod]
	public async Task GetVehicleAsync_DownloadsTheDefinitions_WhenTheSavedOnesAreInvalid()
	{
		// Arrange.
		_cacheMock.ReadAsync().Returns(new BlitzKitCacheEntry([0x0B], _timeProvider.GetUtcNow()));

		// Act.
		WotbVehicle? vehicle = await _repository.GetVehicleAsync(18049);

		// Assert.
		Assert.IsNotNull(vehicle);
		VerifyLogged(LogLevel.Warning, "saved BlitzKit tank definitions are invalid");
	}

	[TestMethod]
	public async Task GetAllVehiclesAsync_ReturnsEveryTank()
	{
		// Act.
		IReadOnlyDictionary<long, WotbVehicle>? vehicles = await _repository.GetAllVehiclesAsync();

		// Assert.
		Assert.IsNotNull(vehicles);
		Assert.HasCount(1, vehicles);
		Assert.AreEqual("Li", vehicles[18049].Name);
	}

	[TestMethod]
	[DataRow(23, 0, DisplayName = "Saved less than a day ago")]
	[DataRow(24, 1, DisplayName = "Saved a day ago")]
	[DataRow(-1, 1, DisplayName = "Saved in the future (the clock was changed)")]
	public async Task RefreshAsync_DownloadsAndSavesTheDefinitions_WhenTheCopyIsADayOld(int ageInHours, int downloads)
	{
		// Arrange.
		_cacheMock.ReadAsync().Returns(new BlitzKitCacheEntry(LionDefinitions, _timeProvider.GetUtcNow().AddHours(-ageInHours)));

		// Act.
		await _repository.RefreshAsync();
		await _repository.RefreshAsync();

		// Assert.
		await _connectionMock.Received(downloads).GetBytesAsync(Arg.Any<string>(), Arg.Any<string>());
		await _cacheMock.Received(downloads).WriteAsync(LionDefinitions);
	}

	[TestMethod]
	public async Task LoadedAt_IsTheTimeOfTheCopy_UntilItIsDownloadedAgain()
	{
		// Arrange.
		DateTimeOffset now = _timeProvider.GetUtcNow();
		_cacheMock.ReadAsync().Returns(new BlitzKitCacheEntry(LionDefinitions, now.AddDays(-3)));
		_connectionMock.GetBytesAsync(BlitzKitRepository.TankDefinitionsRequest, TanksUrl).Returns(_ => throw new HttpRequestException("down"), _ => LionDefinitions);

		// Act.
		DateTimeOffset? before = _repository.LoadedAt;
		await _repository.GetAllVehiclesAsync();
		await _repository.RefreshAsync();
		DateTimeOffset? afterFailure = _repository.LoadedAt;
		await _repository.RefreshAsync();

		// Assert.
		Assert.IsNull(before);
		Assert.AreEqual(now.AddDays(-3), afterFailure);
		Assert.AreEqual(now, _repository.LoadedAt);
	}

	[TestMethod]
	public async Task RefreshAsync_DownloadsTheDefinitionsOnce_WhenThereIsNoCopy()
	{
		// Act.
		await _repository.RefreshAsync();

		// Assert.
		await _connectionMock.Received(1).GetBytesAsync(Arg.Any<string>(), Arg.Any<string>());
	}

	[TestMethod]
	public async Task RefreshAsync_DoesNotHoldUpALookup_WhileItDownloads()
	{
		// Arrange.
		_cacheMock.ReadAsync().Returns(new BlitzKitCacheEntry(LionDefinitions, _timeProvider.GetUtcNow().AddDays(-2)));
		TaskCompletionSource<byte[]> download = new();
		_connectionMock.GetBytesAsync(BlitzKitRepository.TankDefinitionsRequest, TanksUrl).Returns(download.Task);

		// Act.
		Task refresh = _repository.RefreshAsync();
		WotbVehicle? vehicle = await _repository.GetVehicleAsync(18049).WaitAsync(TimeSpan.FromSeconds(10), TestContext.CancellationToken);

		// Assert.
		Assert.IsNotNull(vehicle);
		Assert.IsFalse(refresh.IsCompleted);
		download.SetResult(LionDefinitions);
		await refresh;
	}

	[TestMethod]
	[DataRow(new byte[] { 0x0B }, DisplayName = "Invalid data")]
	[DataRow(new byte[0], DisplayName = "No tanks")]
	public async Task RefreshAsync_KeepsTheCopy_WhenTheDownloadIsNotUsable(byte[] data)
	{
		// Arrange.
		_cacheMock.ReadAsync().Returns(new BlitzKitCacheEntry(LionDefinitions, _timeProvider.GetUtcNow().AddDays(-2)));
		_connectionMock.GetBytesAsync(BlitzKitRepository.TankDefinitionsRequest, TanksUrl).Returns(data);

		// Act.
		await _repository.RefreshAsync();

		// Assert.
		Assert.IsNotNull(await _repository.GetVehicleAsync(18049));
		await _cacheMock.DidNotReceiveWithAnyArgs().WriteAsync(default!);
		VerifyLogged(LogLevel.Warning, "using the previous ones");
	}

	[TestMethod]
	public async Task RefreshAsync_LogsOneWarningPerOutage_WhenBlitzKitStaysDown()
	{
		// Arrange.
		_cacheMock.ReadAsync().Returns(new BlitzKitCacheEntry(LionDefinitions, _timeProvider.GetUtcNow().AddDays(-2)));
		_connectionMock.GetBytesAsync(BlitzKitRepository.TankDefinitionsRequest, TanksUrl).ThrowsAsync(new HttpRequestException("down"));

		// Act.
		await _repository.RefreshAsync();
		await _repository.RefreshAsync();

		// Assert.
		await _connectionMock.Received(2).GetBytesAsync(Arg.Any<string>(), Arg.Any<string>());
		VerifyLogged(LogLevel.Warning, "using the previous ones");
		VerifyLogged(LogLevel.Debug, "using the previous ones");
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
		VerifyLogged(LogLevel.Warning, "the tanks only BlitzKit knows stay unknown");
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
