namespace WorldOfTanksBlitzApi.Repositories;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using WorldOfTanksBlitzApi.Interfaces;
using WorldOfTanksBlitzApi.Models;

public class TournamentsRepository(IWotbConnection connection) : ITournamentsRepository
{
	private readonly IWotbConnection _connection = connection ?? throw new ArgumentNullException(nameof(connection));

	public async Task<IReadOnlyList<WotbTournament>> GetAllAsync()
	{
		using MultipartFormDataContent form = [];
		string json = await _connection.PostAsync("tournaments/list/", form);

		return ReadList<WotbTournament>(json);
	}

	public async Task<WotbTournamentInfo?> GetByIdAsync(long tournamentId)
	{
		using MultipartFormDataContent infoForm = [];
		infoForm.Add(new StringContent(tournamentId.ToString()), "tournament_id");
		string json = await _connection.PostAsync("tournaments/info/", infoForm);

		// The API returns: { "status": "...", "data": { "tournament_id": { ...tournament fields... } } }
		JsonNode? tournamentNode = JsonNode.Parse(json)?["data"]?[tournamentId.ToString()];

		if (tournamentNode == null)
		{
			return null;
		}

		WotbTournamentInfo? tournament = tournamentNode.Deserialize<WotbTournamentInfo>();

		if (tournament != null)
		{
			using MultipartFormDataContent stagesForm = [];
			stagesForm.Add(new StringContent(tournamentId.ToString()), "tournament_id");
			string stagesJson = await _connection.PostAsync("tournaments/stages/", stagesForm);
			tournament.Stages = [.. ReadList<WotbTournamentStage>(stagesJson)];
		}

		return tournament;
	}

	/// <summary>
	/// Reads the items of the "data" node, which is either an array or an object keyed by ID.
	/// </summary>
	private static List<T> ReadList<T>(string json)
		where T : class
	{
		JsonNode? dataNode = JsonNode.Parse(json)?["data"];

		IEnumerable<JsonNode?> items = dataNode switch
		{
			JsonArray array => array,
			JsonObject obj => obj.Select(property => property.Value),
			_ => []
		};

		return [.. items.Where(item => item != null).Select(item => item!.Deserialize<T>()!).Where(item => item != null)];
	}
}
