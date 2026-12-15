namespace NLBE_Bot;

using DSharpPlus.Entities;
using System.Reflection;

public static class Constants
{
	public const char LOG_SPLIT_CHAR = '|';
	public const string Prefix = "nlbe ";
	public const string ERROR_REACTION = ":x:";
	public const string RETRY_REACTION = ":repeat:";
	public const string IN_PROGRESS_REACTION = ":hourglass_flowing_sand:";
	public const string COMMANDS_IGNORED_REACTION = ":pause_button:";
	public const string ACTION_COMPLETED_REACTION = ":white_check_mark:";
	public const string MAINTENANCE_REACTION = ":tool_logo:";
	public const int HOF_AMOUNT_PER_TANK = 3;
	public const string REPLAY_NOT_READ_MESSAGE = "Ik kon de replay niet lezen: WotInspector reageerde niet of gaf geen resultaat. Dit is meestal tijdelijk. Probeer het later opnieuw door de replay nog een keer te posten.";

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
