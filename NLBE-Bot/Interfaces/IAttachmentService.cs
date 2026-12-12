namespace NLBE_Bot.Interfaces;

using System.Threading.Tasks;
using WorldOfTanksBlitzApi.Models;

internal interface IAttachmentService
{
	/// <summary>
	/// Downloads the replay attachment and has WotInspector read it.
	/// </summary>
	public Task<WotInspectorBattle?> ReadReplayAsync(IDiscordAttachment attachment, string title);
}
