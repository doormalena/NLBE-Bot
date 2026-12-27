namespace WorldOfTanksBlitzApi.Tools;

using System.Text.RegularExpressions;

/// <summary>
/// The links to the replay pages of WotInspector.
/// </summary>
public static partial class ReplayLink
{
	/// <summary>
	/// Leaves out the query of a replay link. WotInspector adds details of the battle to it (about 80 characters) that its page does not
	/// need, while a field of a Discord embed holds at most 1024 characters, links included.
	/// </summary>
	public static string WithoutQuery(string url)
	{
		int query = url.IndexOf('?');
		return query < 0 ? url : url[..query];
	}

	/// <summary>
	/// The ID of the first replay linked to in a text, or <c>null</c> when there is none. The text is untrusted: only <c>https</c> links
	/// to the replay pages of WotInspector count, and only the ID is returned, so the posted link itself is never opened.
	/// </summary>
	public static string? FindReplayId(string? text)
	{
		Match match = ReplayPageRegex().Match(text ?? string.Empty);
		return match.Success ? match.Groups["id"].Value.ToLowerInvariant() : null;
	}

	// E.g. https://replays.wotinspector.com/en/blitz/view/<id>/?map_id=2, or the older /en/view/<id>. The start rules out a link inside the address of another site.
	[GeneratedRegex(@"(?<![\w/=&?#%.:@-])https://replays\.wotinspector\.com/[a-z]{2,3}(-[a-z]{2,4})?/(blitz/)?view/(?<id>[0-9a-f]{32})(?![\w-])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 1000)]
	private static partial Regex ReplayPageRegex();
}
