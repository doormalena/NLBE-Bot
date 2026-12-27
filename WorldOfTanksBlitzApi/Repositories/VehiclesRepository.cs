namespace WorldOfTanksBlitzApi.Repositories;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using WorldOfTanksBlitzApi.Interfaces;
using WorldOfTanksBlitzApi.Models;

public class VehiclesRepository(IWotbConnection connection, IBlitzKitRepository blitzKitRepository) : IVehiclesRepository
{
	private readonly IWotbConnection _connection = connection ?? throw new ArgumentNullException(nameof(connection));
	private readonly IBlitzKitRepository _blitzKitRepository = blitzKitRepository ?? throw new ArgumentNullException(nameof(blitzKitRepository));

	/// <summary>
	/// Gets every playable tank: those of the Wargaming encyclopedia, completed with the tanks only BlitzKit knows (e.g. the
	/// IS-7). A tank both know has the data and the name of Wargaming, and the names of BlitzKit as aliases.
	/// </summary>
	public async Task<Dictionary<string, WotbVehicle>?> GetAllAsync()
	{
		string relativeUrl = "/encyclopedia/vehicles/";

		using MultipartFormDataContent form = [];
		string json = await _connection.PostAsync(relativeUrl, form);

		JsonNode? rootNode = JsonNode.Parse(json);
		JsonNode? dataNode = rootNode?["data"];

		Dictionary<string, WotbVehicle>? vehicles = dataNode != null && dataNode.ToJsonString() != "null"
			? JsonSerializer.Deserialize<Dictionary<string, WotbVehicle>>(dataNode.ToJsonString())
			: null;

		// Not BlitzKit alone: it names many tanks differently, so replays would not match the tank of the weekly event.
		if (vehicles != null && await _blitzKitRepository.GetAllVehiclesAsync() is { } blitzKitVehicles)
		{
			AddBlitzKitVehicles(vehicles, blitzKitVehicles.Values);
		}

		return vehicles;
	}

	private static void AddBlitzKitVehicles(Dictionary<string, WotbVehicle> vehicles, IEnumerable<WotbVehicle> blitzKitVehicles)
	{
		foreach (WotbVehicle blitzKitVehicle in blitzKitVehicles)
		{
			string key = blitzKitVehicle.TankId.ToString(CultureInfo.InvariantCulture);

			if (!vehicles.TryGetValue(key, out WotbVehicle? vehicle))
			{
				if (blitzKitVehicle.IsTesting || blitzKitVehicle.IsDeprecated)
				{
					continue;
				}

				vehicle = blitzKitVehicle;
				vehicles.Add(key, vehicle);
			}

			vehicle.Aliases = new[] { blitzKitVehicle.Name, blitzKitVehicle.FullName }
				.Where(name => name.Length > 0 && name != vehicle.Name)
				.Distinct()
				.ToList();
		}
	}

	/// <summary>
	/// Gets a tank from the Wargaming encyclopedia, or from BlitzKit when the encyclopedia doesn't know it.
	/// </summary>
	public async Task<WotbVehicle?> GetByIdAsync(long tankId)
	{
		return await GetFromEncyclopediaAsync(tankId) ?? await _blitzKitRepository.GetVehicleAsync(tankId);
	}

	private async Task<WotbVehicle?> GetFromEncyclopediaAsync(long tankId)
	{
		string relativeUrl = "encyclopedia/vehicles/";

		using MultipartFormDataContent form = [];
		form.Add(new StringContent(tankId.ToString()), "tank_id");

		string json = await _connection.PostAsync(relativeUrl, form);

		JsonNode? rootNode = JsonNode.Parse(json);
		JsonNode? dataNode = rootNode?["data"];

		if (dataNode != null)
		{
			JsonNode? vehicleNode = dataNode[tankId.ToString()];

			if (vehicleNode != null && vehicleNode.ToJsonString() != "null")
			{
				return JsonSerializer.Deserialize<WotbVehicle>(vehicleNode.ToJsonString());
			}
		}

		return null;
	}
}
