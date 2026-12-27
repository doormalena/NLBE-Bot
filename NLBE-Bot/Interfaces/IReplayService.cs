namespace NLBE_Bot.Interfaces;

using NLBE_Bot.Helpers;
using NLBE_Bot.Models;
using System.Threading.Tasks;
using WorldOfTanksBlitzApi.Models;

internal interface IReplayService
{
	/// <summary>
	/// The card of a replay: the tank card, with the player, the scores and the battle below it. Scores the replay for the weekly event.
	/// </summary>
	/// <param name="result">What the Hall of Fame did with the replay (see <see cref="HofResultText"/>), or empty when it was not checked.</param>
	public Task<EmbedOptions> GetReplayCard(IDiscordGuild guild, WotInspectorBattle battle, string result = "");

	public Task<WotInspectorBattle?> GetReplayInfo(string title, IDiscordAttachment attachment, IDiscordMember member);
}
