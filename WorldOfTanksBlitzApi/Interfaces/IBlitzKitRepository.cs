namespace WorldOfTanksBlitzApi.Interfaces;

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
}
