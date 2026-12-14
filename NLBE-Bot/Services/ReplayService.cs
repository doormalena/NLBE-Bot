namespace NLBE_Bot.Services;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NLBE_Bot.Configuration;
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
							 IAchievementsRepository achievementsRepository,
							 IVehiclesRepository vehiclesRepository,
							 IClansRepository clanRepository,
							 IMapService mapService,
							 IAttachmentService attachmentService,
							 IOptions<BotOptions> options) : IReplayService
{
	internal const string DefaultLinkText = "Bekijk de replay op WotInspector";

	private readonly ILogger<ReplayService> _logger = logger ?? throw new ArgumentNullException(nameof(logger));
	private readonly IWeeklyEventService _weeklyEventHandler = weeklyEventHandler ?? throw new ArgumentNullException(nameof(weeklyEventHandler));
	private readonly IAchievementsRepository _achievementsRepository = achievementsRepository ?? throw new ArgumentNullException(nameof(achievementsRepository));
	private readonly IVehiclesRepository _vehiclesRepository = vehiclesRepository ?? throw new ArgumentNullException(nameof(vehiclesRepository));
	private readonly IClansRepository _clanRepository = clanRepository ?? throw new ArgumentNullException(nameof(clanRepository));
	private readonly IMapService _mapService = mapService ?? throw new ArgumentNullException(nameof(mapService));
	private readonly IAttachmentService _attachmentService = attachmentService ?? throw new ArgumentNullException(nameof(attachmentService));

	private readonly BotOptions _options = options?.Value ?? throw new ArgumentNullException(nameof(options));

	// The achievements do not change while the bot runs, so they are loaded once (again when loading failed).
	private Dictionary<string, WotbAchievement>? _achievements;

	public async Task<string> GetDescriptionForReplay(IDiscordGuild guild, WotInspectorBattle battle, int position, string preDescription = "")
	{
		StringBuilder sb = new(preDescription);

		if (_options.Features.WeeklyEvent)
		{
			try
			{
				// The weekly event description already ends with a new line.
				sb.Append(await _weeklyEventHandler.GetStringForWeeklyEvent(guild, battle));
			}
			catch (Exception ex)
			{
				// The replay is still shown without its weekly event score, so this is not an error.
				_logger.LogWarning(ex, "Could not check replay {BattleId} of {PlayerName} for the weekly event; it is shown without its weekly event score.", battle.Id, ReplayFile.CleanText(battle.PlayerName));
			}
		}
		else
		{
			_logger.LogDebug("Weekly event is disabled; replay {BattleId} is not scored.", battle.Id);
		}

		string replayInfo = await GetSomeReplayInfoAsText(battle, position);
		sb.Append(replayInfo.Replace(Constants.REPLACEABLE_UNDERSCORE_CHAR, '_'));
		return sb.ToString();
	}

	public async Task<WotInspectorBattle?> GetReplayInfo(string title, IDiscordAttachment attachment, IDiscordMember member)
	{
		return await _attachmentService.ReadReplayAsync(attachment, member, title);
	}

	private async Task<string> GetSomeReplayInfoAsText(WotInspectorBattle battle, int position)
	{
		StringBuilder sb = new();

		if (Guard.ReturnIfNull(battle, _logger, "battle data of the replay", out battle) ||
			Guard.ReturnIfNull(battle.ProtagonistPlayerData, _logger, "protagonist's player data", out WotInspectorPlayerData protagonistPlayerData))
		{
			return string.Empty;
		}

		WotbVehicle? vehicle = await _vehiclesRepository.GetByIdAsync(battle.VehicleDescr);

		if (vehicle == null)
		{
			_logger.LogWarning("Vehicle {VehicleId} of replay {BattleId} of {PlayerName} not found; the replay details are not shown.", battle.VehicleDescr, battle.Id, ReplayFile.CleanText(battle.PlayerName));
			return string.Empty;
		}

		WotbAccountClanInfo? accountClanInfo = await _clanRepository.GetAccountClanInfoAsync(battle.Protagonist);

		if (accountClanInfo == null)
		{
			// The WotB API returns no clan information for a player who never joined a clan.
			_logger.LogDebug("No clan information for account {AccountId} ({PlayerName}) of replay {BattleId}; shown without a clan.", battle.Protagonist, ReplayFile.CleanText(battle.PlayerName), battle.Id);
		}

		Dictionary<string, MapInfo> maps = await _mapService.GetAllMaps();
		maps.TryGetValue(battle.MapId.ToString(), out MapInfo? map);

		string linkText = GetLinkText(battle, vehicle, map).AdaptToChat().Replace('_', Constants.UNDERSCORE_REPLACEMENT_CHAR);
		sb.AppendLine(GetInfoInFormat("Link", "[" + linkText + "](" + battle.DetailsUrl + ")", false));
		sb.AppendLine(GetInfoInFormat("Player", battle.PlayerName.EscapeUserText().AdaptToChat()));
		sb.AppendLine(GetInfoInFormat("Clan", accountClanInfo?.Clan?.Tag ?? string.Empty));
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
		return Guard.ReturnIfNull(_achievements ??= await _achievementsRepository.GetAllAsync(), _logger, "achievements", out Dictionary<string, WotbAchievement> achievements)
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
			return battle.Title.EscapeUserText();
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
