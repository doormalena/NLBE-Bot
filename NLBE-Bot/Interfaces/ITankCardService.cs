namespace NLBE_Bot.Interfaces;

using NLBE_Bot.Models;
using System.Threading.Tasks;
using WorldOfTanksBlitzApi.Models;

internal interface ITankCardService
{
	/// <summary>
	/// The card of the tank with this name in the WotB vehicle list. A tank that is not found gets a card with only its name.
	/// </summary>
	public Task<TankCard> GetCardAsync(string tankName);

	/// <summary>
	/// The card of a tank that is already known.
	/// </summary>
	public Task<TankCard> GetCardAsync(WotbVehicle vehicle);

	/// <summary>
	/// The address of the BlitzKit picture of a tank, or empty without a tank ID. It is not checked whether the picture exists.
	/// </summary>
	public string GetImageUrl(long tankId);
}
