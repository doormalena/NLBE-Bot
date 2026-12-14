namespace NLBE_Bot.Helpers;

using NLBE_Bot.Interfaces;
using System.Globalization;
using System.Linq;

/// <summary>
/// Checks on replay attachments, which members post and the bot must treat as untrusted.
/// </summary>
internal static class ReplayFile
{
	internal const string Extension = ".wotbreplay";
	internal const string DefaultFileName = "replay" + Extension;
	internal const int MaxFileNameLength = 100;

	/// <summary>
	/// Whether the attachment is named like a replay, in any letter case.
	/// </summary>
	public static bool IsReplay(IDiscordAttachment attachment)
	{
		return attachment.FileName?.EndsWith(Extension, System.StringComparison.OrdinalIgnoreCase) == true;
	}

	/// <summary>
	/// Whether the content starts like a zip archive (<c>PK\x03\x04</c>), which a replay is.
	/// </summary>
	public static bool HasZipSignature(byte[] content)
	{
		return content.Length >= 4 && content[0] == 'P' && content[1] == 'K' && content[2] == 3 && content[3] == 4;
	}

	/// <summary>
	/// The file name without control and formatting characters (such as newlines or right-to-left marks), and at most
	/// <see cref="MaxFileNameLength"/> characters, so it can be logged and sent on safely.
	/// </summary>
	public static string CleanFileName(string? fileName)
	{
		string cleaned = CleanText(fileName);
		return cleaned.Length > 0 ? cleaned : DefaultFileName;
	}

	/// <summary>
	/// Text from a replay (a file name, or the player name or title WotInspector read from it) without control and formatting
	/// characters, and at most <see cref="MaxFileNameLength"/> characters (the end is kept), so it can be logged safely.
	/// </summary>
	public static string CleanText(string? text)
	{
		string cleaned = new string([.. (text ?? string.Empty).Where(c => !char.IsControl(c) && char.GetUnicodeCategory(c) != UnicodeCategory.Format)]).Trim();
		return cleaned.Length > MaxFileNameLength ? cleaned[^MaxFileNameLength..] : cleaned;
	}
}
