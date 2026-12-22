namespace NLBE_Bot.Interfaces;

using NLBE_Bot.Models;
using System.Threading.Tasks;
using WorldOfTanksBlitzApi.Models;

internal interface IWeeklyEventService
{
	public WeeklyEvent? WeeklyEvent
	{
		get; set;
	}

	public Task<bool> WeHaveAWinner(IDiscordGuild guild, WeeklyEventItem weeklyEventItemMostDMG, string tank);

	public Task ReadWeeklyEvent(IDiscordGuild guild);

	public Task<string> GetStringForWeeklyEvent(IDiscordGuild guild, WotInspectorBattle battle);

	public Task<bool> CreateNewWeeklyEvent(string tank, IDiscordChannel weeklyEventChannel);

	public Task<bool> IsRecentWeeklyEventTankAsync(string tank, IDiscordChannel weeklyEventChannel);

	public Task<bool> StartRandomWeeklyEvent(IDiscordGuild guild, RandomTankReason reason, string? endedTank = null);

	public Task AnnounceChosenTankAsync(IDiscordGuild guild, string tank, string? playerName);
}
