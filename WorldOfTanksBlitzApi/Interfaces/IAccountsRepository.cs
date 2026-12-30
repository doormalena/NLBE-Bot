namespace WorldOfTanksBlitzApi.Interfaces;

using System.Collections.Generic;
using System.Threading.Tasks;
using WorldOfTanksBlitzApi;
using WorldOfTanksBlitzApi.Models;

public interface IAccountsRepository
{
	public Task<IReadOnlyList<WotbAccountListItem>> SearchByNameAsync(SearchType searchType, string term, int maxResults = 20);

	public Task<WotbAccountInfo?> GetByIdAsync(long accountId);

	/// <summary>
	/// Returns the accounts that exist, in the order of <paramref name="accountIds"/>. Reads up to 100 accounts per call, so use this
	/// instead of a call per account, which runs into the rate limit.
	/// </summary>
	public Task<IReadOnlyList<WotbAccountInfo>> GetByIdsAsync(IEnumerable<long> accountIds);

	/// <summary>
	/// Returns the player's statistics per tank; empty when the account has none or does not exist.
	/// </summary>
	public Task<IReadOnlyList<WotbTankStatistics>> GetTankStatisticsAsync(long accountId);
}
