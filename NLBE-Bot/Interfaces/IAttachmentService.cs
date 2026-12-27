namespace NLBE_Bot.Interfaces;

using NLBE_Bot.Models;
using System.Threading.Tasks;
using WorldOfTanksBlitzApi.Models;

internal interface IAttachmentService
{
	/// <summary>
	/// Reads a replay: has WotInspector read an attached file, or gets a linked replay from WotInspector.
	/// </summary>
	/// <returns>The battle, or <c>null</c> when it could not be read (logged); trying again later may work.</returns>
	/// <exception cref="ReplayRefusedException">The replay is too large, not a replay, not readable for WotInspector, not on WotInspector, or the member posted too many.</exception>
	public Task<WotInspectorBattle?> ReadReplayAsync(ReplaySource replay, IDiscordMember member, string title);
}
