namespace WorldOfTanksBlitzApi.Interfaces;

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using WorldOfTanksBlitzApi.Models;

public interface IBlitzKitRepository
{
	/// <summary>
	/// Gets a tank from the BlitzKit tank definitions. Only the ID, name, tier, nation and class are filled in.
	/// </summary>
	/// <returns>The tank, or <c>null</c> when BlitzKit doesn't know it or can't be reached.</returns>
	public Task<WotbVehicle?> GetVehicleAsync(long tankId);

	/// <summary>
	/// Looks a tank up in the BlitzKit tank definitions to complete what the WotB API tells: its page address
	/// (<see cref="WotbVehicle.Slug"/>) and whether it is a collector tank. Unlike <see cref="GetVehicleAsync"/> it is quiet
	/// when the tank is not there.
	/// </summary>
	/// <returns>The tank, or <c>null</c> when BlitzKit doesn't know it or can't be reached.</returns>
	public Task<WotbVehicle?> FindVehicleAsync(long tankId);

	/// <summary>
	/// Gets every tank of the BlitzKit tank definitions by its ID, including test tanks and tanks removed from the game.
	/// </summary>
	/// <returns>The tanks, or <c>null</c> when BlitzKit can't be reached and there is no earlier copy.</returns>
	public Task<IReadOnlyDictionary<long, WotbVehicle>?> GetAllVehiclesAsync();

	/// <summary>
	/// When the tank definitions in use were downloaded, or <c>null</c> when none were loaded yet. They get older than a day when
	/// <see cref="RefreshAsync"/> cannot download them.
	/// </summary>
	public DateTimeOffset? LoadedAt
	{
		get;
	}

	/// <summary>
	/// Downloads the tank definitions again when the last copy is a day old. Lookups keep using that copy in the meantime, and
	/// also when the download fails.
	/// </summary>
	public Task RefreshAsync();
}
