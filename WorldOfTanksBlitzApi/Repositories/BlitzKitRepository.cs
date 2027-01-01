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
/// (e.g. the Lion), so this completes <see cref="VehiclesRepository"/>. The definitions are about 1 MB, so a copy is kept in
/// memory and in the <see cref="IBlitzKitCache"/>. <see cref="RefreshAsync"/> replaces it once per <see cref="CacheDuration"/>;
/// a lookup only downloads them itself when there is no copy at all.
/// </summary>
public sealed class BlitzKitRepository(IBlitzKitConnection connection, IBlitzKitCache cache, TimeProvider timeProvider, ILogger<BlitzKitRepository> logger) : IBlitzKitRepository, IDisposable
{
	internal const string TankDefinitionsRequest = "tank definitions";
	internal static readonly TimeSpan CacheDuration = TimeSpan.FromDays(1);

	private readonly IBlitzKitConnection _connection = connection ?? throw new ArgumentNullException(nameof(connection));
	private readonly IBlitzKitCache _cache = cache ?? throw new ArgumentNullException(nameof(cache));
	private readonly TimeProvider _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
	private readonly ILogger<BlitzKitRepository> _logger = logger ?? throw new ArgumentNullException(nameof(logger));
	private readonly SemaphoreSlim _loadLock = new(1, 1);

	private volatile Definitions? _definitions;
	private volatile bool _downloadFailed;

	public DateTimeOffset? LoadedAt => _definitions?.LoadedAt;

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

	public async Task<IReadOnlyDictionary<long, WotbVehicle>?> GetAllVehiclesAsync()
	{
		return await GetVehiclesAsync();
	}

	public async Task RefreshAsync()
	{
		// Without a copy this downloads one; when that just failed, the next refresh tries again.
		if (await GetVehiclesAsync() == null || IsRecent())
		{
			return;
		}

		// Outside the lock: lookups keep using the copy while this downloads.
		await DownloadAsync();
	}

	/// <summary>
	/// Whether the copy is less than a day old. A copy from the future (the clock was changed) is not.
	/// </summary>
	private bool IsRecent()
	{
		TimeSpan? age = _timeProvider.GetUtcNow() - _definitions?.LoadedAt;
		return age >= TimeSpan.Zero && age < CacheDuration;
	}

	public void Dispose()
	{
		_loadLock.Dispose();
		GC.SuppressFinalize(this);
	}

	private async Task<Dictionary<long, WotbVehicle>?> GetVehiclesAsync()
	{
		if (_definitions != null)
		{
			return _definitions.Vehicles;
		}

		await _loadLock.WaitAsync();

		try
		{
			if (_definitions == null)
			{
				await LoadSavedAsync();
			}

			if (_definitions == null)
			{
				await DownloadAsync();
			}

			return _definitions?.Vehicles;
		}
		finally
		{
			_loadLock.Release();
		}
	}

	private async Task LoadSavedAsync()
	{
		BlitzKitCacheEntry? saved = await _cache.ReadAsync();

		if (saved == null)
		{
			return;
		}

		try
		{
			_definitions = new Definitions(Read(saved.Data), saved.SavedAt);
			_logger.LogDebug("Loaded {Count} tanks from the BlitzKit tank definitions saved at {SavedAt:u}.", _definitions.Vehicles.Count, saved.SavedAt);
		}
		catch (InvalidDataException ex)
		{
			_logger.LogWarning(ex, "The saved BlitzKit tank definitions are invalid; downloading them again.");
		}
	}

	private async Task DownloadAsync()
	{
		try
		{
			byte[] data = await _connection.GetBytesAsync(TankDefinitionsRequest, "definitions/tanks.pb");
			_definitions = new Definitions(Read(data), _timeProvider.GetUtcNow());
			_downloadFailed = false;
			_logger.LogInformation("Downloaded the BlitzKit tank definitions with {Count} tanks.", _definitions.Vehicles.Count);
			await _cache.WriteAsync(data);
		}
		catch (Exception ex) when (ex is HttpRequestException or InternalServerErrorException or InvalidDataException)
		{
			// BlitzKit only completes the data of Wargaming, so nothing may break on it. One warning per outage is enough while there is a copy.
			LogLevel level = _downloadFailed && _definitions != null ? LogLevel.Debug : LogLevel.Warning;
			_downloadFailed = true;
			_logger.Log(level, ex, "The BlitzKit tank definitions could not be loaded; {Fallback}.", _definitions == null ? "the tanks only BlitzKit knows stay unknown" : "using the previous ones");
		}
	}

	private static Dictionary<long, WotbVehicle> Read(byte[] data)
	{
		Dictionary<long, WotbVehicle> vehicles = BlitzKitTankDefinitionsReader.Read(data);
		return vehicles.Count > 0 ? vehicles : throw new InvalidDataException("The BlitzKit tank definitions contain no tanks.");
	}

	private sealed record Definitions(Dictionary<long, WotbVehicle> Vehicles, DateTimeOffset LoadedAt);
}
