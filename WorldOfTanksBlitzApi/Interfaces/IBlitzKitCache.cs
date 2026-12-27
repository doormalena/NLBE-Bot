namespace WorldOfTanksBlitzApi.Interfaces;

using System.Threading.Tasks;
using WorldOfTanksBlitzApi.Models;

/// <summary>
/// Keeps the last downloaded BlitzKit tank definitions, also after a restart.
/// </summary>
public interface IBlitzKitCache
{
	/// <returns>The kept definitions, or <c>null</c> when there are none or they can't be read.</returns>
	public Task<BlitzKitCacheEntry?> ReadAsync();

	/// <summary>
	/// Replaces the kept definitions. A failure is logged, not thrown: the bot also works without the copy.
	/// </summary>
	public Task WriteAsync(byte[] data);
}
