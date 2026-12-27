namespace WorldOfTanksBlitzApi.Interfaces;

using System.Threading.Tasks;
using WorldOfTanksBlitzApi.Models;

public interface IBattleRepository
{
	public Task<WotInspectorBattle?> GetBattleAsync(string fileName, byte[] fileContent, string title);

	/// <summary>
	/// Gets the battle of a replay that is already on WotInspector.
	/// </summary>
	/// <exception cref="System.Net.Http.HttpRequestException">With status 404: WotInspector does not have the replay.</exception>
	public Task<WotInspectorBattle?> GetBattleByIdAsync(string replayId);
}
