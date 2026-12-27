namespace NLBE_Bot.Models;

using NLBE_Bot.Helpers;
using NLBE_Bot.Interfaces;
using System.Linq;
using WorldOfTanksBlitzApi.Tools;

/// <summary>
/// The replay in a message: an attached file, or a link to a replay that is already on WotInspector.
/// </summary>
internal sealed record ReplaySource
{
	private ReplaySource(IDiscordAttachment? attachment, string? replayId)
	{
		Attachment = attachment;
		ReplayId = replayId;
	}

	/// <summary>
	/// The attached file, or <c>null</c> for a link.
	/// </summary>
	public IDiscordAttachment? Attachment
	{
		get;
	}

	/// <summary>
	/// The WotInspector ID of the linked replay, or <c>null</c> for a file.
	/// </summary>
	public string? ReplayId
	{
		get;
	}

	/// <summary>
	/// The file name (safe to log), or the ID of a linked replay.
	/// </summary>
	public string Name => ReplayId ?? ReplayFile.CleanFileName(Attachment?.FileName);

	public static ReplaySource OfFile(IDiscordAttachment attachment)
	{
		return new(attachment, null);
	}

	public static ReplaySource OfLink(string replayId)
	{
		return new(null, replayId);
	}

	/// <summary>
	/// The first replay of a message, or <c>null</c> when it has none. A file goes before a link.
	/// </summary>
	public static ReplaySource? Find(IDiscordMessage message)
	{
		if (message.Attachments?.FirstOrDefault(ReplayFile.IsReplay) is IDiscordAttachment attachment)
		{
			return OfFile(attachment);
		}

		return ReplayLink.FindReplayId(message.Content) is string replayId ? OfLink(replayId) : null;
	}
}
