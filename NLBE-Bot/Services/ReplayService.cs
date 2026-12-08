namespace NLBE_Bot.Services;

using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using NLBE_Bot.Helpers;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using WorldOfTanksBlitzApi.Interfaces;
using WorldOfTanksBlitzApi.Models;

internal class ReplayService(ILogger<ReplayService> logger,
						 	 IWeeklyEventService weeklyEventHandler,
							 IBattleRepository battleRepository,
							 IAchievementsRepository achievementsRepository,
							 IVehiclesRepository vehiclesRepository,
							 IClansRepository clanRepository,
							 IMapService mapService,
							 IAttachmentService attachmentService,
							 IMemoryCache cache) : IReplayService
{
	private const string AllAchievementsCacheKey = "AllAchievements";
	internal const string DefaultLinkText = "Bekijk de replay op WotInspector";

	private readonly ILogger<ReplayService> _logger = logger ?? throw new ArgumentNullException(nameof(logger));
	private readonly IWeeklyEventService _weeklyEventHandler = weeklyEventHandler ?? throw new ArgumentNullException(nameof(weeklyEventHandler));
	private readonly IBattleRepository _battleRepository = battleRepository ?? throw new ArgumentNullException(nameof(battleRepository));
	private readonly IAchievementsRepository _achievementsRepository = achievementsRepository ?? throw new ArgumentNullException(nameof(achievementsRepository));
	private readonly IVehiclesRepository _vehiclesRepository = vehiclesRepository ?? throw new ArgumentNullException(nameof(vehiclesRepository));
	private readonly IClansRepository _clanRepository = clanRepository ?? throw new ArgumentNullException(nameof(clanRepository));
	private readonly IMapService _mapService = mapService ?? throw new ArgumentNullException(nameof(mapService));
	private readonly IAttachmentService _attachmentService = attachmentService ?? throw new ArgumentNullException(nameof(attachmentService));
	private readonly IMemoryCache _cache = cache ?? throw new ArgumentNullException(nameof(cache));

	public async Task<string> GetDescriptionForReplay(IDiscordGuild guild, WotInspectorBattle battle, int position, string preDescription = "")
	{
		StringBuilder sb = new(preDescription);

		try
		{
			string weeklyEventDescription = await _weeklyEventHandler.GetStringForWeeklyEvent(guild, battle);

			if (weeklyEventDescription.Length > 0)
			{
				sb.AppendLine(weeklyEventDescription);
			}
		}
		catch (Exception ex)
		{
			_logger.LogError(ex, "Error while getting weekly event description for replay.");
		}

		string replayInfo = await GetSomeReplayInfoAsText(guild, battle, position);
		sb.Append(replayInfo.Replace(Constants.REPLACEABLE_UNDERSCORE_CHAR, '_'));
		return sb.ToString();
	}

	public async Task<WotInspectorBattle?> GetReplayInfo(string title, IDiscordAttachment attachment)
	{
		(string fileName, byte[] fileContent) = await _attachmentService.DownloadAttachmentAsync(attachment);
		return await _battleRepository.GetBattleAsync(fileName, fileContent, title);
	}

	private async Task<string> GetSomeReplayInfoAsText(IDiscordGuild guild, WotInspectorBattle battle, int position)
	{
		StringBuilder sb = new();

		if (Guard.ReturnIfNull(battle, _logger, "battle data of the replay", out battle) ||
			Guard.ReturnIfNull(battle.ProtagonistPlayerData, _logger, "protagonist's player data", out WotInspectorPlayerData protagonistPlayerData) ||
			Guard.ReturnIfNull(await _vehiclesRepository.GetByIdAsync(battle.VehicleDescr), _logger, "vehicle information", out WotbVehicle vehicle) ||
			Guard.ReturnIfNull(await _clanRepository.GetAccountClanInfoAsync(battle.Protagonist), _logger, "account's clan information", out WotbAccountClanInfo accountClanInfo))
		{
			return string.Empty;
		}

		Dictionary<string, MapInfo> maps = await _mapService.GetAllMaps(guild);
		maps.TryGetValue(battle.MapId.ToString(), out MapInfo? map);

		string linkText = GetLinkText(battle, vehicle, map).AdaptToChat().Replace('_', Constants.UNDERSCORE_REPLACEMENT_CHAR);
		sb.AppendLine(GetInfoInFormat("Link", "[" + linkText + "](" + battle.DetailsUrl + ")", false));
		sb.AppendLine(GetInfoInFormat("Player", battle.PlayerName.AdaptToChat()));
		sb.AppendLine(GetInfoInFormat("Clan", accountClanInfo?.Clan.Tag ?? string.Empty));
		sb.AppendLine(GetInfoInFormat("Vehicle", vehicle.Name));
		sb.AppendLine(GetInfoInFormat("Tier", Emoj.GetName(vehicle.Tier), false));
		sb.AppendLine(GetInfoInFormat("Damage", battle.DamageMade.ToString()));
		sb.AppendLine(GetInfoInFormat("Damage assisted (total)", protagonistPlayerData.DamageAssistedCombined.ToString()));
		sb.AppendLine(GetInfoInFormat("Damage blocked", protagonistPlayerData.DamageBlocked.ToString()));
		sb.AppendLine(GetInfoInFormat("Exp. base", battle.ExpBase.ToString()));
		sb.AppendLine(GetInfoInFormat("Shots penned", protagonistPlayerData.ShotsPen.ToString()));
		sb.AppendLine(GetInfoInFormat("Enemies destroyed", protagonistPlayerData.EnemiesDestroyed.ToString()));
		sb.AppendLine(GetInfoInFormat("Map", map?.Name ?? string.Empty));
		sb.AppendLine(GetInfoInFormat("Type", battle.BattleTypeAsString));
		sb.AppendLine(GetInfoInFormat("Mode", battle.RoomTypeAsString));
		sb.AppendLine(GetInfoInFormat("Result", battle.BattleResultAsString));
		sb.AppendLine(GetInfoInFormat("Start Time", battle.BattleStartTime.ToString("dd-MM-yyyy HH:mm:ss")));

		if (position > 0)
		{
			sb.AppendLine(GetInfoInFormat("Hall of Fame position", position.ToString()));
		}

		await AppendAchievements(sb, protagonistPlayerData.Achievements);
		return sb.ToString();
	}

	private async Task AppendAchievements(StringBuilder sb, Dictionary<string, int>? achievements)
	{
		if (achievements == null || achievements.Count == 0)
		{
			return;
		}

		List<WotbAchievement> achievementList = [];
		foreach (string key in achievements.Keys)
		{
			if (int.TryParse(key, out int achievementId) && await GetAchievement(achievementId) is WotbAchievement achievement)
			{
				achievementList.Add(achievement);
			}
		}

		if (achievementList.Count == 0)
		{
			return;
		}

		sb.AppendLine("Achievements:");
		sb.Append("```");
		foreach (WotbAchievement achievement in achievementList.OrderBy(x => x.Order))
		{
			sb.AppendLine(achievement.Name.Replace("\n", string.Empty).Replace("(" + achievement.AchievementId + ")", string.Empty));
		}
		sb.Append("```");
	}

	private async Task<WotbAchievement?> GetAchievement(int id)
	{
		return Guard.ReturnIfNull(await _cache.GetOrCreateAsync(AllAchievementsCacheKey, entry => _achievementsRepository.GetAllAsync()), _logger, "achievements", out Dictionary<string, WotbAchievement> achievements)
			? null
			: achievements.FirstOrDefault(x => x.Value.WotInspectorId == id).Value;
	}

	/// <summary>
	/// The title of the replay, or "tank, map" (e.g. "M47 Chevalier, Himmelsdorf") like WotInspector used to make
	/// it: the bot uploads replays without a title, and WotInspector no longer makes one up.
	/// </summary>
	private static string GetLinkText(WotInspectorBattle battle, WotbVehicle vehicle, MapInfo? map)
	{
		if (!string.IsNullOrWhiteSpace(battle.Title))
		{
			return battle.Title;
		}

		string text = string.Join(", ", new[] { vehicle.Name, map?.Name }.Where(part => !string.IsNullOrWhiteSpace(part)));
		return text.Length > 0 ? text : DefaultLinkText;
	}

	private static string GetInfoInFormat(string key, string value, bool bold = true)
	{
		if (!string.IsNullOrEmpty(value) && bold)
		{
			value = $"**{value}**";
		}

		return $"{key}: {value}";
	}
}
