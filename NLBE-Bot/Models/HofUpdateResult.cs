namespace NLBE_Bot.Models;

using NLBE_Bot.Interfaces;
using System;
using System.Collections.Generic;

/// <summary>
/// Why the Hall of Fame could not be updated or put back. Nothing was changed then.
/// </summary>
internal enum HofUpdateProblem
{
	None,
	ChannelMissing,
	/// <summary>Another bot posted some of the tier messages, which this bot cannot edit.</summary>
	ForeignMessages,
	/// <summary>The tanks, or their other names, could not be loaded.</summary>
	TanksUnknown,
	NoBackup,
	/// <summary>There is no backup with the number that was asked for.</summary>
	UnknownBackup
}

/// <summary>
/// What updating the tank names and tiers, tier titles and double tanks of the Hall of Fame changed or, in a preview, would change.
/// </summary>
internal sealed class HofUpdateResult
{
	public HofUpdateProblem Problem
	{
		get; init;
	}

	/// <summary>The messages that were (or would be) edited.</summary>
	public int Messages
	{
		get; set;
	}

	/// <summary>The messages whose title gets the current tier format.</summary>
	public int Titles
	{
		get; set;
	}

	/// <summary>The messages that could not be read or edited; the log says why.</summary>
	public int Failed
	{
		get; set;
	}

	public List<HofTankRename> Renames { get; } = [];

	/// <summary>Tanks that keep their old name, because another message of the tier already has the current one.</summary>
	public List<HofTankRename> NotRenamed { get; } = [];

	/// <summary>Tanks that were (or would be) removed from a message, because another message of the tier has them too.</summary>
	public List<HofDoubleTank> DoubleTanks { get; } = [];

	/// <summary>Tanks that were (or would be) moved to the tier they have in the game now.</summary>
	public List<HofTankMove> Moves { get; } = [];

	/// <summary>Entries that are not in the best ones of a tank that was listed twice, in one tier or in two.</summary>
	public List<TankHof> DroppedEntries { get; } = [];

	public void Add(TierMessageUpdate update)
	{
		Messages++;
		Titles += update.HasOldTitle ? 1 : 0;
		Renames.AddRange(update.Renames);
		DoubleTanks.AddRange(update.DoubleTanks);
		DroppedEntries.AddRange(update.DroppedEntries);
	}
}

/// <summary>
/// What changes in one tier message.
/// </summary>
/// <param name="Tanks">The tanks of the message, with their current names.</param>
internal sealed record TierMessageUpdate(IDiscordMessage Message, List<Tuple<string, List<TankHof>>> Tanks, bool HasOldTitle)
{
	public List<HofTankRename> Renames { get; } = [];
	public List<HofDoubleTank> DoubleTanks { get; } = [];
	public List<TankHof> DroppedEntries { get; } = [];

	/// <summary>Whether the message gets scores of a tank that was in another tier.</summary>
	public bool HasMovedTanks
	{
		get; set;
	}

	public bool HasChanges => HasOldTitle || HasMovedTanks || Renames.Count > 0 || DoubleTanks.Count > 0;
}

/// <summary>
/// A tank that is in two messages of its tier.
/// </summary>
internal sealed record HofDoubleTank(int Tier, string Tank);

/// <param name="Tank">The current name of the tank.</param>
/// <param name="IsMerged">Whether the tank was listed more than once, so its scores were put together.</param>
internal sealed record HofTankMove(int OldTier, int NewTier, string Tank, bool IsMerged);

/// <param name="IsMerged">Whether the message had the tank under both names.</param>
internal sealed record HofTankRename(int Tier, string OldName, string NewName, bool IsMerged);

/// <summary>
/// What putting back a backup of the Hall of Fame changed or, in a preview, would change.
/// </summary>
internal sealed class HofBackupResult
{
	public HofUpdateProblem Problem
	{
		get; init;
	}

	public HofBackup? Backup
	{
		get; init;
	}

	/// <summary>The backups to choose from in the preview, newest first; the first one has number 1.</summary>
	public IReadOnlyList<HofBackup> RecentBackups { get; set; } = [];

	/// <summary>The messages that were (or would be) edited, posted or deleted.</summary>
	public int Messages
	{
		get; set;
	}

	/// <summary>The messages that could not be changed; the log says why.</summary>
	public int Failed
	{
		get; set;
	}

	/// <summary>Entries that are in the Hall of Fame now, but not in the backup.</summary>
	public List<TankHof> LostEntries { get; } = [];
}
