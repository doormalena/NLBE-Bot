namespace NLBE_Bot.Interfaces;

using NLBE_Bot.Models;
using System.Threading.Tasks;
using WorldOfTanksBlitzApi.Models;

internal interface IAttachmentService
{
	/// <summary>
	/// Downloads the replay attachment and has WotInspector read it.
	/// </summary>
	/// <returns>The battle, or <c>null</c> when it could not be read (logged); trying again later may work.</returns>
	/// <exception cref="ReplayRefusedException">The replay is too large, not a replay, not readable for WotInspector, or the member posted too many.</exception>
	public Task<WotInspectorBattle?> ReadReplayAsync(IDiscordAttachment attachment, IDiscordMember member, string title);
}
