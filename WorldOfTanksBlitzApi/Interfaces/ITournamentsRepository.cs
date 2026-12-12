namespace WorldOfTanksBlitzApi.Interfaces;

using System.Collections.Generic;
using System.Threading.Tasks;
using WorldOfTanksBlitzApi.Models;

public interface ITournamentsRepository
{
	/// <summary>
	/// Returns the tournaments listed by Wargaming.
	/// </summary>
	public Task<IReadOnlyList<WotbTournament>> GetAllAsync();

	/// <summary>
	/// Returns the details and stages of a tournament, or <c>null</c> when it does not exist.
	/// </summary>
	public Task<WotbTournamentInfo?> GetByIdAsync(long tournamentId);
}
