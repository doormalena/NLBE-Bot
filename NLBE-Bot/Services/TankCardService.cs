namespace NLBE_Bot.Services;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NLBE_Bot.Configuration;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using WorldOfTanksBlitzApi.Interfaces;
using WorldOfTanksBlitzApi.Models;

/// <summary>
/// Builds the <see cref="TankCard"/> of a tank. Nation, class and type are shown in English, as in the game.
/// </summary>
internal class TankCardService(IVehiclesRepository vehiclesRepository,
							   IBlitzKitRepository blitzKitRepository,
							   IOptions<BotOptions> options,
							   ILogger<TankCardService> logger) : ITankCardService
{
	private const string Separator = " · ";
	private const char UrlSeparator = '/';

	private readonly IVehiclesRepository _vehiclesRepository = vehiclesRepository ?? throw new ArgumentNullException(nameof(vehiclesRepository));
	private readonly IBlitzKitRepository _blitzKitRepository = blitzKitRepository ?? throw new ArgumentNullException(nameof(blitzKitRepository));
	private readonly BotOptions _options = options?.Value ?? throw new ArgumentNullException(nameof(options));
	private readonly ILogger<TankCardService> _logger = logger ?? throw new ArgumentNullException(nameof(logger));

	// The nation key of the WotB API, how it is shown, and the country of its flag emoji (none for Other).
	private static readonly Dictionary<string, (string Name, string? FlagCountry)> Nations = new()
	{
		["china"] = ("China", "CN"),
		["ussr"] = ("USSR", "RU"),
		["germany"] = ("Germany", "DE"),
		["usa"] = ("USA", "US"),
		["uk"] = ("UK", "GB"),
		["france"] = ("France", "FR"),
		["japan"] = ("Japan", "JP"),
		["european"] = ("European", "EU"),
		["other"] = ("Other", null),
	};

	private static readonly Dictionary<string, string> Classes = new()
	{
		["lightTank"] = "Light Tank",
		["mediumTank"] = "Medium Tank",
		["heavyTank"] = "Heavy Tank",
		["AT-SPG"] = "Tank Destroyer",
	};

	private static readonly string[] RomanTiers = ["I", "II", "III", "IV", "V", "VI", "VII", "VIII", "IX", "X"];

	/// <summary>
	/// The name of the application emoji of a nation (e.g. <c>nation_china</c>) that the bot expects in the Discord Developer Portal.
	/// </summary>
	internal static string NationEmojiName(string nation)
	{
		return "nation_" + nation;
	}

	public async Task<TankCard> GetCardAsync(string tankName)
	{
		Dictionary<string, WotbVehicle>? vehicles = await _vehiclesRepository.GetAllAsync();
		WotbVehicle? vehicle = vehicles?.Values.FirstOrDefault(candidate => string.Equals(candidate.Name, tankName, StringComparison.OrdinalIgnoreCase));

		if (vehicle == null)
		{
			_logger.LogWarning("Tank {TankName} not found in the WotB vehicle list ({VehiclesLoaded}); its weekly event card only shows the name.", tankName, vehicles != null ? "loaded" : "not loaded");
			return TankCard.Unknown(tankName);
		}

		return await GetCardAsync(vehicle);
	}

	public async Task<TankCard> GetCardAsync(WotbVehicle vehicle)
	{
		WotbVehicle? blitzKitVehicle = await _blitzKitRepository.FindVehicleAsync(vehicle.TankId);
		string slug = blitzKitVehicle?.Slug ?? string.Empty;
		bool collector = blitzKitVehicle?.IsCollector ?? false;

		if (blitzKitVehicle == null)
		{
			_logger.LogWarning("Tank {TankName} ({TankId}) not found in the BlitzKit tank definitions; its weekly event card has no link and is not checked for being a collector tank.", vehicle.Name, vehicle.TankId);
		}

		string imageBase = _options.BlitzKitApi.BaseUri.TrimEnd('/');
		string pageBase = _options.BlitzKitApi.TankPageBaseUri.TrimEnd('/');

		return new TankCard(vehicle.Name,
							slug.Length > 0 ? pageBase + UrlSeparator + slug : string.Empty,
							vehicle.TankId > 0 ? imageBase + "/tanks/" + vehicle.TankId + "/icons/big.webp" : string.Empty,
							FormatDetails(vehicle, collector));
	}

	internal string FormatDetails(WotbVehicle vehicle, bool collector)
	{
		List<string> parts = [];
		string nation = FormatNation(vehicle.Nation);

		if (nation.Length > 0)
		{
			parts.Add(nation);
		}

		if (Classes.TryGetValue(vehicle.Type, out string? tankClass))
		{
			parts.Add(tankClass);
		}

		if (vehicle.Tier is >= 1 and <= 10)
		{
			parts.Add("Tier " + RomanTiers[vehicle.Tier - 1]);
		}

		string kind = "Tech tree";

		if (collector)
		{
			kind = "Collector";
		}
		else if (vehicle.IsPremium)
		{
			kind = "Premium";
		}

		parts.Add(kind);
		return string.Join(Separator, parts);
	}

	/// <summary>
	/// The nation icon and name: the application emoji when its ID is configured, a flag emoji otherwise.
	/// </summary>
	private string FormatNation(string nation)
	{
		if (!Nations.TryGetValue(nation, out (string Name, string? FlagCountry) known))
		{
			return nation.Length > 0 ? nation : string.Empty;
		}

		string icon = string.Empty;

		if (_options.WeeklyEvent.NationEmojis.TryGetValue(nation, out ulong emojiId) && emojiId != 0)
		{
			icon = "<:" + NationEmojiName(nation) + ":" + emojiId + ">";
		}
		else if (known.FlagCountry != null)
		{
			icon = string.Concat(known.FlagCountry.Select(letter => char.ConvertFromUtf32(0x1F1E6 + letter - 'A')));
		}

		return icon.Length > 0 ? icon + " " + known.Name : known.Name;
	}
}
