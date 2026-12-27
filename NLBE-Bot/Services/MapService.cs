namespace NLBE_Bot.Services;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NLBE_Bot.Configuration;
using NLBE_Bot.Interfaces;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using WorldOfTanksBlitzApi.Interfaces;
using WorldOfTanksBlitzApi.Models;

internal class MapService(IOptions<BotOptions> options, ILogger<MapService> logger, IMapsRepository mapsRepository) : IMapService
{
	private readonly BotOptions _options = options?.Value ?? throw new ArgumentNullException(nameof(options));
	private readonly ILogger<MapService> _logger = logger ?? throw new ArgumentNullException(nameof(logger));
	private readonly IMapsRepository _mapsRepository = mapsRepository ?? throw new ArgumentNullException(nameof(mapsRepository));

	public async Task<Dictionary<string, MapInfo>> GetAllMaps()
	{
		Dictionary<string, MapInfo>? maps = await _mapsRepository.GetAllAsync();

		if (maps == null)
		{
			_logger.LogWarning("The map data could not be loaded; replays are shown without map images.");
			return [];
		}

		// Ends with a slash, so a relative URI is added to the folder instead of replacing its last segment.
		Uri baseUri = new(_options.MapImages.BaseUri.TrimEnd('/') + '/');

		string pageBase = _options.MapImages.PageBaseUri.TrimEnd('/');

		foreach (MapInfo map in maps.Values)
		{
			map.PageUrl = pageBase.Length > 0 && map.Key.Length > 0 ? pageBase + "/" + Uri.EscapeDataString(map.Key) + "/" : string.Empty;
			map.ImageUrl = string.IsNullOrEmpty(map.Image) ? null : new Uri(baseUri, Uri.EscapeDataString(map.Image)).AbsoluteUri;
		}

		// The maps are loaded for every replay, so a map without an image would otherwise be reported again and again.
		List<string> withoutImage = [.. maps.Values.Where(map => map.ImageUrl == null).Select(map => map.Name)];

		if (withoutImage.Count > 0)
		{
			_logger.LogDebug("{Count} of {Total} maps have no image: {MapNames}.", withoutImage.Count, maps.Count, string.Join(", ", withoutImage));
		}

		return maps;
	}
}
