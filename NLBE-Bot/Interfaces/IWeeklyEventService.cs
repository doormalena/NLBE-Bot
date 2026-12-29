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

	public Task<bool> IsRecentWeeklyEventTankAsync(WotbVehicle tank, IDiscordChannel weeklyEventChannel);

	public Task<bool> StartRandomWeeklyEvent(IDiscordGuild guild, RandomTankReason reason, string? endedTank = null);

	/// <summary>
	/// Announces a new weekly event whose tank was chosen by <paramref name="choice"/> in the General channel, with the tank card.
	/// A choice of the winner is also reported in the Bot Notifications channel. <paramref name="playerName"/> is the winner's in-game name,
	/// when known, and <paramref name="clanTag"/> their clan tag, when they have one.
	/// </summary>
	public Task AnnounceNewWeeklyEventAsync(IDiscordGuild guild, string tank, WeeklyEventChoice choice, string? playerName = null, string? clanTag = null);
}
