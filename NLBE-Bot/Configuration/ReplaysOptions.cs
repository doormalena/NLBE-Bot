namespace NLBE_Bot.Configuration;

using System.ComponentModel.DataAnnotations;

/// <summary>
/// Limits for the replays members post (section <c>NLBEBot:Replays</c>). A replay is untrusted input: it is downloaded
/// and uploaded to WotInspector (or, for a link, looked up there), so its size and the number of replays read at the same time are limited.
/// </summary>
internal class ReplaysOptions
{
	/// <summary>
	/// The largest attachment read as a replay. Real replays are well under 1 MB.
	/// </summary>
	[Range(1, 100 * 1024 * 1024)]
	public int MaxSizeInBytes
	{
		get; set;
	} = 5 * 1024 * 1024;

	/// <summary>
	/// How many replays are downloaded and read by WotInspector at the same time; further replays wait their turn.
	/// </summary>
	[Range(1, 20)]
	public int MaxConcurrentReads
	{
		get; set;
	} = 2;

	/// <summary>
	/// How many replays one member can have read per minute.
	/// </summary>
	[Range(1, 100)]
	public int MaxPerMemberPerMinute
	{
		get; set;
	} = 5;

	[Range(1, 600)]
	public int DownloadTimeoutInSeconds
	{
		get; set;
	} = 30;

	/// <summary>
	/// The timeout of a request to WotInspector: an upload, which reads the replay, or getting a linked replay.
	/// </summary>
	[Range(1, 600)]
	public int UploadTimeoutInSeconds
	{
		get; set;
	} = 60;
}
