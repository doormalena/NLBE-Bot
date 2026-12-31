namespace NLBE_Bot.Models;

/// <summary>
/// An open request in the Deputies channel to confirm a new member. The bot only acts on the requests it stored itself, and reads
/// who it is about from here, never from the text of the message: a member chooses their own player name.
/// </summary>
internal sealed record ClanRoleRequest
{
	/// <summary>The message in the Deputies channel.</summary>
	public ulong MessageId
	{
		get; init;
	}

	public ulong MemberId
	{
		get; init;
	}

	public string PlayerName
	{
		get; init;
	} = string.Empty;

	/// <summary>The WoTB account of the player, which stays the same when the player changes their name.</summary>
	public long AccountId
	{
		get; init;
	}

	public long ClanId
	{
		get; init;
	}

	public string ClanTag
	{
		get; init;
	} = string.Empty;

	/// <summary>
	/// Whether deputies gave both answers while the bot was offline: it then waits until only one answer is left.
	/// </summary>
	public bool HasConflict
	{
		get; init;
	}
}
