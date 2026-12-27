namespace NLBE_Bot.Models;

using NLBE_Bot.Interfaces;
using System;
using System.Collections.Generic;

/// <summary>
/// The Hall of Fame channel as read once for a series of changes, so a restore doesn't read the whole channel again for
/// every entry (Discord rate-limits that). Keeps the tanks of the tier messages up to date as entries are added.
/// </summary>
/// <param name="isPreview">When <c>true</c>, entries are only added to the snapshot: no message is edited or created.</param>
internal sealed class HofSnapshot(bool isPreview)
{
	private readonly Dictionary<ulong, List<Tuple<string, List<TankHof>>>> _tanks = [];

	public bool IsPreview
	{
		get;
	} = isPreview;

	/// <summary>
	/// The messages of the Hall of Fame channel, newest first; <c>null</c> until they are read.
	/// </summary>
	public IReadOnlyList<IDiscordMessage>? Messages
	{
		get; set;
	}

	/// <summary>
	/// The version of the Hall of Fame this snapshot matches. When the Hall of Fame has another version, something else changed
	/// it since, and the snapshot must be read again before it is written back.
	/// </summary>
	public long Version
	{
		get; set;
	}

	public bool TryGetTanks(ulong messageId, out List<Tuple<string, List<TankHof>>> tanks)
	{
		return _tanks.TryGetValue(messageId, out tanks!);
	}

	public void SetTanks(ulong messageId, List<Tuple<string, List<TankHof>>> tanks)
	{
		_tanks[messageId] = tanks;
	}

	/// <summary>
	/// Forgets what was read, so the channel is read again: after messages were created or moved, or something else changed them.
	/// </summary>
	public void Invalidate()
	{
		Messages = null;
		_tanks.Clear();
	}
}
