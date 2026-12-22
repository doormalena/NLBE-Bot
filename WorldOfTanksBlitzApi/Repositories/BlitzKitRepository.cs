namespace WorldOfTanksBlitzApi.Repositories;

using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using WorldOfTanksBlitzApi.Exceptions;
using WorldOfTanksBlitzApi.Interfaces;
using WorldOfTanksBlitzApi.Models;
using WorldOfTanksBlitzApi.Tools;

/// <summary>
/// Looks up tanks in the tank definitions BlitzKit publishes. The Wargaming encyclopedia doesn't know every tank
/// (e.g. the Lion), so this is the fallback of <see cref="VehiclesRepository"/>. The definitions are about 1 MB, so
/// they are downloaded at most once per <see cref="CacheDuration"/>.
/// </summary>
public sealed class BlitzKitRepository(IBlitzKitConnection connection, TimeProvider timeProvider, ILogger<BlitzKitRepository> logger) : IBlitzKitRepository, IDisposable
{
	internal const string TankDefinitionsRequest = "tank definitions";
	internal static readonly TimeSpan CacheDuration = TimeSpan.FromDays(1);

	private readonly IBlitzKitConnection _connection = connection ?? throw new ArgumentNullException(nameof(connection));
	private readonly TimeProvider _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
	private readonly ILogger<BlitzKitRepository> _logger = logger ?? throw new ArgumentNullException(nameof(logger));
	private readonly SemaphoreSlim _loadLock = new(1, 1);

	private Dictionary<long, WotbVehicle>? _vehicles;
	private DateTimeOffset _loadedAt;

	public async Task<WotbVehicle?> GetVehicleAsync(long tankId)
	{
		Dictionary<long, WotbVehicle>? vehicles = await GetVehiclesAsync();

		if (vehicles == null)
		{
			return null;
		}

		if (!vehicles.TryGetValue(tankId, out WotbVehicle? vehicle))
		{
			_logger.LogWarning("Tank {TankId} is not in the WotB API and not in the BlitzKit tank definitions either.", tankId);
			return null;
		}

		_logger.LogInformation("Tank {TankId} is not in the WotB API; using BlitzKit instead: {TankName}, tier {Tier}.", tankId, vehicle.Name, vehicle.Tier);
		return vehicle;
	}

	public async Task<WotbVehicle?> FindVehicleAsync(long tankId)
	{
		Dictionary<long, WotbVehicle>? vehicles = await GetVehiclesAsync();

		if (vehicles != null && vehicles.TryGetValue(tankId, out WotbVehicle? vehicle))
		{
			return vehicle;
		}

		_logger.LogDebug("Tank {TankId} is not in the BlitzKit tank definitions.", tankId);
		return null;
	}

	public void Dispose()
	{
		_loadLock.Dispose();
		GC.SuppressFinalize(this);
	}

	private async Task<Dictionary<long, WotbVehicle>?> GetVehiclesAsync()
	{
		await _loadLock.WaitAsync();

		try
		{
			if (_vehicles != null && _timeProvider.GetUtcNow() - _loadedAt < CacheDuration)
			{
				return _vehicles;
			}

			byte[] data = await _connection.GetBytesAsync(TankDefinitionsRequest, "definitions/tanks.pb");
			_vehicles = BlitzKitTankDefinitionsReader.Read(data);
			_loadedAt = _timeProvider.GetUtcNow();
			_logger.LogDebug("Loaded {Count} tanks from the BlitzKit tank definitions.", _vehicles.Count);
			return _vehicles;
		}
		catch (Exception ex) when (ex is HttpRequestException or InternalServerErrorException or InvalidDataException)
		{
			// The fallback must not break the lookup: keep using the previous definitions, if any.
			_logger.LogWarning(ex, "The BlitzKit tank definitions could not be loaded; {Fallback}.", _vehicles == null ? "the tank stays unknown" : "using the previous ones");
			return _vehicles;
		}
		finally
		{
			_loadLock.Release();
		}
	}
}
