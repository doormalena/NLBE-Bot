namespace NLBE_Bot;

using DSharpPlus.Entities;
using System.Reflection;

public static class Constants
{
	public const char LOG_SPLIT_CHAR = '|';
	public const string Prefix = "nlbe ";
	public const string ERROR_REACTION = ":x:";
	public const string IN_PROGRESS_REACTION = ":hourglass_flowing_sand:";
	public const string ACTION_COMPLETED_REACTION = ":white_check_mark:";
	public const string MAINTENANCE_REACTION = ":tool_logo:";
	public const int HOF_AMOUNT_PER_TANK = 3;

	public const long NLBE_CLAN_ID = 865;
	public const long NLBE2_CLAN_ID = 48814;
	public const char UNDERSCORE_REPLACEMENT_CHAR = 'ˍ';
	public const char REPLACEABLE_UNDERSCORE_CHAR = '＿';

	public static readonly DiscordColor WEEKLY_EVENT_COLOR = DiscordColor.Gold;
	public static readonly DiscordColor HOF_COLOR = DiscordColor.Blurple;
	public static readonly DiscordColor BOT_COLOR = DiscordColor.Red;

	public static string Version =>
			Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
			?? Assembly.GetExecutingAssembly().GetName().Version?.ToString()
			?? "Unknown";
}
