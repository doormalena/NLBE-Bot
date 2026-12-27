namespace NLBE_Bot.Services;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NLBE_Bot.Configuration;
using NLBE_Bot.Helpers;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Models;
using System;
using System.Collections.Generic;
using System.IO;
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
							 ITankCardService tankCardService,
							 IOptions<BotOptions> options) : IReplayService
{
	private const string UnknownTank = "Onbekende tank";
	private const string Separator = TankCard.DetailsSeparator;
	private const int MaxFieldValueLength = 1024; // The limit of Discord.
	private const string ScoresFieldName = "\uD83C\uDF96\uFE0F Scores";
	private const string BattleFieldName = "\u2694\uFE0F Battle";
	private const string AchievementsFieldName = "\uD83C\uDFC5 Achievements";
	internal const string DefaultLinkText = "Bekijk de replay op WotInspector";

	private readonly ILogger<ReplayService> _logger = logger ?? throw new ArgumentNullException(nameof(logger));
	private readonly IWeeklyEventService _weeklyEventHandler = weeklyEventHandler ?? throw new ArgumentNullException(nameof(weeklyEventHandler));
	private readonly IAchievementsRepository _achievementsRepository = achievementsRepository ?? throw new ArgumentNullException(nameof(achievementsRepository));
	private readonly IVehiclesRepository _vehiclesRepository = vehiclesRepository ?? throw new ArgumentNullException(nameof(vehiclesRepository));
	private readonly IClansRepository _clanRepository = clanRepository ?? throw new ArgumentNullException(nameof(clanRepository));
	private readonly IMapService _mapService = mapService ?? throw new ArgumentNullException(nameof(mapService));
	private readonly IAttachmentService _attachmentService = attachmentService ?? throw new ArgumentNullException(nameof(attachmentService));
	private readonly ITankCardService _tankCardService = tankCardService ?? throw new ArgumentNullException(nameof(tankCardService));
	private readonly BotOptions _options = options?.Value ?? throw new ArgumentNullException(nameof(options));

	// The achievements do not change while the bot runs, so they are loaded once (again when loading failed).
	private Dictionary<string, WotbAchievement>? _achievements;

	public async Task<EmbedOptions> GetReplayCard(IDiscordGuild guild, WotInspectorBattle battle, string result = "")
	{
		TankCard tank = await GetTankCard(battle);
		// ReplayResultParser reads the tier from the first line and the player and damage from the last one to restore the Hall of Fame.
		string[] lines = [tank.Details, result, await GetWeeklyEventText(guild, battle), await GetScoreLine(battle)];

		return new EmbedOptions
		{
			Title = tank.Name.Replace("\\", string.Empty),
			Url = tank.Url,
			Thumbnail = tank.ImageUrl,
			Description = string.Join('\n', lines.Where(line => line.Length > 0)),
			Fields = await GetFields(battle)
		};
	}

	public async Task<WotInspectorBattle?> GetReplayInfo(string title, IDiscordAttachment attachment, IDiscordMember member)
	{
		return await _attachmentService.ReadReplayAsync(attachment, member, title);
	}

	private async Task<string> GetWeeklyEventText(IDiscordGuild guild, WotInspectorBattle battle)
	{
		try
		{
			return (await _weeklyEventHandler.GetStringForWeeklyEvent(guild, battle)).Trim();
		}
		catch (Exception ex)
		{
			// The replay is still shown without its weekly event score, so this is not an error.
			_logger.LogWarning(ex, "Could not check replay {BattleId} of {PlayerName} for the weekly event; it is shown without its weekly event score.", battle.Id, ReplayFile.CleanText(battle.PlayerName));
			return string.Empty;
		}
	}

	/// <summary>
	/// The tank card of the replay, with what is known of the tank: the replay is always shown.
	/// </summary>
	private async Task<TankCard> GetTankCard(WotInspectorBattle battle)
	{
		WotbVehicle? vehicle = await _vehiclesRepository.GetByIdAsync(battle.VehicleDescr);

		if (vehicle == null)
		{
			_logger.LogWarning("Vehicle {VehicleId} of replay {BattleId} of {PlayerName} not found; the replay is shown without its tank.", battle.VehicleDescr, battle.Id, ReplayFile.CleanText(battle.PlayerName));
			return TankCard.Unknown(UnknownTank);
		}

		try
		{
			return await _tankCardService.GetCardAsync(vehicle);
		}
		catch (Exception ex)
		{
			_logger.LogWarning(ex, "The tank card of {TankName} could not be built; the replay only shows the name and the tier.", vehicle.Name);
			return TankCard.Unknown(vehicle.Name) with { Details = TierText.Format(vehicle.Tier) };
		}
	}

	/// <summary>
	/// The player, linking to the replay, and the damage, like a line of the top 10 of the weekly event.
	/// </summary>
	private async Task<string> GetScoreLine(WotInspectorBattle battle)
	{
		WotbAccountClanInfo? accountClanInfo = await _clanRepository.GetAccountClanInfoAsync(battle.Protagonist);

		if (accountClanInfo == null)
		{
			// The WotB API returns no clan information for a player who never joined a clan.
			_logger.LogDebug("No clan information for account {AccountId} ({PlayerName}) of replay {BattleId}; shown without a clan.", battle.Protagonist, ReplayFile.CleanText(battle.PlayerName), battle.Id);
		}

		string? clanTag = accountClanInfo?.Clan?.Tag;
		string player = string.IsNullOrWhiteSpace(battle.PlayerName) ? DefaultLinkText : battle.PlayerName;
		string name = InGameName.Format(string.IsNullOrEmpty(clanTag) ? player : "[" + clanTag + "] " + player);
		return "[" + name + "](" + battle.DetailsUrl + ") `" + battle.DamageMade + "` damage";
	}

	private async Task<List<EmbedField>> GetFields(WotInspectorBattle battle)
	{
		List<EmbedField> fields = [];

		if (!Guard.ReturnIfNull(battle.ProtagonistPlayerData, _logger, "protagonist's player data", out WotInspectorPlayerData player))
		{
			fields.Add(new EmbedField { Name = ScoresFieldName, Value = GetScores(battle, player) });
		}

		fields.Add(new EmbedField { Name = BattleFieldName, Value = await GetBattleInfo(battle) });
		string achievements = await GetAchievements(battle.ProtagonistPlayerData?.Achievements);

		if (achievements.Length > 0)
		{
			fields.Add(new EmbedField { Name = AchievementsFieldName, Value = achievements });
		}

		return fields;
	}

	private static string GetScores(WotInspectorBattle battle, WotInspectorPlayerData player)
	{
		(WeeklyEventType Type, int Value)[] scores =
		[
			(WeeklyEventType.Most_exp, battle.ExpBase),
			(WeeklyEventType.Most_assist_damage, player.DamageAssistedCombined),
			(WeeklyEventType.Most_damage_bounced, player.DamageBlocked),
			(WeeklyEventType.Most_destroyed, player.EnemiesDestroyed),
			(WeeklyEventType.Most_hits, player.ShotsPen)
		];
		return string.Join(Separator, scores.Select(score => WeeklyEventItem.GetRecordLabel(score.Type) + ": `" + score.Value + "`"));
	}

	private async Task<string> GetBattleInfo(WotInspectorBattle battle)
	{
		Dictionary<string, MapInfo> maps = await _mapService.GetAllMaps();
		maps.TryGetValue(battle.MapId.ToString(), out MapInfo? map);

		(string Label, string Value)[] info =
		[
			("Map", FormatMap(map)),
			("Type", battle.BattleTypeAsString),
			("Mode", battle.RoomTypeAsString),
			("Resultaat", battle.BattleResultAsString),
			("Gestart", FormatStartTime(battle.BattleStartTime, TimeZoneInfo.Local))
		];
		return string.Join(Separator, info.Where(item => item.Value.Length > 0).Select(item => item.Label + ": " + item.Value));
	}

	/// <summary>
	/// The map name, linking to its picture, with the picture as a small application emoji in front of it when that is configured.
	/// </summary>
	private string FormatMap(MapInfo? map)
	{
		if (map == null || string.IsNullOrEmpty(map.ImageUrl))
		{
			return map?.Name ?? string.Empty;
		}

		string imageName = Path.GetFileNameWithoutExtension(map.Image) ?? string.Empty;
		string emoji = _options.MapImages.Emojis.TryGetValue(imageName, out ulong emojiId) && emojiId != 0 ? "<:" + imageName + ":" + emojiId + "> " : string.Empty;
		return emoji + "[" + map.Name + "](" + map.ImageUrl + ")";
	}

	/// <summary>
	/// The start time of a battle, which WotInspector returns in UTC, in <paramref name="timeZone"/>.
	/// </summary>
	internal static string FormatStartTime(DateTime startTime, TimeZoneInfo timeZone)
	{
		return TimeZoneInfo.ConvertTime(startTime, timeZone).ToString("dd-MM-yyyy HH:mm");
	}

	private async Task<string> GetAchievements(Dictionary<string, int>? achievements)
	{
		List<WotbAchievement> known = [];

		foreach (string key in achievements?.Keys ?? Enumerable.Empty<string>())
		{
			if (int.TryParse(key, out int achievementId) && await GetAchievement(achievementId) is WotbAchievement achievement)
			{
				known.Add(achievement);
			}
		}

		StringBuilder sb = new();
		int shown = 0;

		foreach (string name in known.OrderBy(achievement => achievement.Order).Select(FormatAchievement))
		{
			string separator = shown > 0 ? Separator : string.Empty;
			string rest = Separator + "en " + (known.Count - shown) + " meer";

			// Always leaves room for the text that says how many are left out.
			if (sb.Length + separator.Length + name.Length + rest.Length > MaxFieldValueLength)
			{
				return sb.Append(rest).ToString();
			}

			sb.Append(separator).Append(name);
			shown++;
		}

		return sb.ToString();
	}

	private static string FormatAchievement(WotbAchievement achievement)
	{
		return achievement.Name.Replace("\n", string.Empty).Replace("(" + achievement.AchievementId + ")", string.Empty).Trim();
	}

	private async Task<WotbAchievement?> GetAchievement(int id)
	{
		return Guard.ReturnIfNull(_achievements ??= await _achievementsRepository.GetAllAsync(), _logger, "achievements", out Dictionary<string, WotbAchievement> achievements)
			? null
			: achievements.FirstOrDefault(x => x.Value.WotInspectorId == id).Value;
	}
}
