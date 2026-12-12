namespace WorldOfTanksBlitzApi.Interfaces;

using System.Collections.Generic;
using System.Threading.Tasks;
using WorldOfTanksBlitzApi.Models;

public interface IBlitzstarsRepository
{
	/// <summary>
	/// Gets the statistics history Blitzstars keeps of every tank of the account.
	/// </summary>
	/// <returns>The histories, or <c>null</c> when Blitzstars doesn't track the account (yet).</returns>
	public Task<IReadOnlyList<BlitzstarsTankHistory>?> GetTankHistoriesAsync(long accountId);
}
