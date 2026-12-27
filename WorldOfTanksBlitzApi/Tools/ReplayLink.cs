namespace WorldOfTanksBlitzApi.Tools;

/// <summary>
/// The links to the replay pages of WotInspector.
/// </summary>
public static class ReplayLink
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
}
