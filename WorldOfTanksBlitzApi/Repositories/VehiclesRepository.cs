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
	/// IS-7). A tank both know has the data of Wargaming and the name of BlitzKit, which is the name in the game, and its other
	/// names as aliases.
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

		if (vehicles == null)
		{
			return null;
		}

		foreach (WotbVehicle vehicle in vehicles.Values)
		{
			vehicle.WargamingTier = vehicle.Tier;
		}

		if (await _blitzKitRepository.GetAllVehiclesAsync() is { } blitzKitVehicles)
		{
			AddBlitzKitVehicles(vehicles, blitzKitVehicles);
		}

		return vehicles;
	}

	private static void AddBlitzKitVehicles(Dictionary<string, WotbVehicle> vehicles, IReadOnlyDictionary<long, WotbVehicle> blitzKitVehicles)
	{
		HashSet<string> sharedNames = GetSharedNames(blitzKitVehicles.Values);

		foreach (WotbVehicle blitzKitVehicle in blitzKitVehicles.Values)
		{
			string key = blitzKitVehicle.TankId.ToString(CultureInfo.InvariantCulture);

			if (!vehicles.TryGetValue(key, out WotbVehicle? vehicle))
			{
				if (!IsPlayable(blitzKitVehicle))
				{
					continue;
				}

				vehicle = blitzKitVehicle;
				vehicles.Add(key, vehicle);
			}

			vehicle.BlitzKitTier = blitzKitVehicle.Tier;
			SetNames(vehicle, blitzKitVehicle, sharedNames);
		}
	}

	private static bool IsPlayable(WotbVehicle blitzKitVehicle)
	{
		return !blitzKitVehicle.IsTesting && !blitzKitVehicle.IsDeprecated;
	}

	/// <summary>
	/// The names BlitzKit gives to more than one tank (the two Chi-Ha tanks).
	/// </summary>
	private static HashSet<string> GetSharedNames(IEnumerable<WotbVehicle> blitzKitVehicles)
	{
		return blitzKitVehicles
			.Where(IsPlayable)
			.GroupBy(vehicle => vehicle.Name, StringComparer.OrdinalIgnoreCase)
			.Where(group => group.Count() > 1)
			.Select(group => group.Key)
			.ToHashSet(StringComparer.OrdinalIgnoreCase);
	}

	/// <summary>
	/// Gives the tank the name of BlitzKit, unless that does not tell it apart from another tank. All its other names become aliases.
	/// </summary>
	private static void SetNames(WotbVehicle vehicle, WotbVehicle blitzKitVehicle, HashSet<string> sharedNames)
	{
		string[] names = [blitzKitVehicle.Name, vehicle.Name, blitzKitVehicle.FullName];

		if (blitzKitVehicle.Name.Length > 0 && !sharedNames.Contains(blitzKitVehicle.Name))
		{
			vehicle.Name = blitzKitVehicle.Name;
		}

		vehicle.Aliases = [.. names.Where(name => name.Length > 0 && name != vehicle.Name).Distinct()];
	}

	/// <summary>
	/// Gets a tank from the Wargaming encyclopedia, or from BlitzKit when the encyclopedia doesn't know it. It has the same names as
	/// in <see cref="GetAllAsync"/>.
	/// </summary>
	public async Task<WotbVehicle?> GetByIdAsync(long tankId)
	{
		WotbVehicle? vehicle = await GetFromEncyclopediaAsync(tankId) ?? await _blitzKitRepository.GetVehicleAsync(tankId);

		if (vehicle != null &&
			await _blitzKitRepository.GetAllVehiclesAsync() is { } blitzKitVehicles &&
			blitzKitVehicles.TryGetValue(tankId, out WotbVehicle? blitzKitVehicle))
		{
			SetNames(vehicle, blitzKitVehicle, GetSharedNames(blitzKitVehicles.Values));
		}

		return vehicle;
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
