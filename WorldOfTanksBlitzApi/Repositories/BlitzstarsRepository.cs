namespace WorldOfTanksBlitzApi.Repositories;

using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading.Tasks;
using WorldOfTanksBlitzApi.Interfaces;
using WorldOfTanksBlitzApi.Models;

public class BlitzstarsRepository(IBlitzstarsConnection connection) : IBlitzstarsRepository
{
	internal const string TankHistoriesRequest = "tank histories";

	private readonly IBlitzstarsConnection _connection = connection ?? throw new ArgumentNullException(nameof(connection));

	public async Task<IReadOnlyList<BlitzstarsTankHistory>?> GetTankHistoriesAsync(long accountId)
	{
		string json = await _connection.GetAsync(TankHistoriesRequest, $"tankhistories/for/{accountId}");

		// The API returns an array of snapshots, or "null" for an account it doesn't track (yet).
		return JsonSerializer.Deserialize<List<BlitzstarsTankHistory>>(json);
	}
}
