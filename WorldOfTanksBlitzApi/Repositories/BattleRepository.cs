namespace WorldOfTanksBlitzApi.Repositories;

using System;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using WorldOfTanksBlitzApi.Interfaces;
using WorldOfTanksBlitzApi.Models;

public class BattleRepository(IWotInspectorConnection connection) : IBattleRepository
{
	private const string ReplaysUrl = "/v2/blitz/replays/";
	private const string PlayersDataProperty = "players_data";

	private readonly IWotInspectorConnection _connection = connection ?? throw new ArgumentNullException(nameof(connection));

	public async Task<WotInspectorBattle?> GetBattleAsync(string fileName, byte[] fileContent, string title)
	{
		string json = await _connection.UploadReplayAsync(ReplaysUrl, fileName, fileContent, title);
		return ReadBattle(json);
	}

	public async Task<WotInspectorBattle?> GetBattleByIdAsync(string replayId)
	{
		return ReadBattle(await _connection.GetReplayAsync(ReplaysUrl + replayId + "/", replayId));
	}

	private static WotInspectorBattle? ReadBattle(string json)
	{
		// The API returns: { "id": "833df4545fg45246b4e31038f539f5", "map_id": 23, ..., "battle": { "players_data": [ ... ] } }
		if (JsonNode.Parse(json) is not JsonObject root)
		{
			return null;
		}

		MovePlayersDataToRoot(root);
		return root.Deserialize<WotInspectorBattle>();
	}

	/// <summary>
	/// WotInspector used to return <c>players_data</c> at the root, and now nests it in <c>battle</c>. Both are accepted.
	/// </summary>
	private static void MovePlayersDataToRoot(JsonObject root)
	{
		if (root.ContainsKey(PlayersDataProperty) || root["battle"] is not JsonObject battle || battle[PlayersDataProperty] is not JsonArray playersData)
		{
			return;
		}

		battle.Remove(PlayersDataProperty);
		root[PlayersDataProperty] = playersData;
	}
}
