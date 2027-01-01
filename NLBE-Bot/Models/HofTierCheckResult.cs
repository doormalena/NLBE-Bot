namespace NLBE_Bot.Models;

using System.Collections.Generic;

/// <summary>
/// What the daily tier check did with the tanks that are not in their current tier.
/// </summary>
internal enum HofTierCheckStatus
{
	/// <summary>The tanks with a certain tier were moved, or there were none.</summary>
	Checked,
	/// <summary>More tanks than the bot moves without a confirmation; nothing was moved.</summary>
	TooManyTanks,
	/// <summary>Another bot posted some of the tier messages, which this bot cannot edit; nothing was moved.</summary>
	ForeignMessages,
	/// <summary>A tier message could not be read, so it is not known what the tier has; nothing was moved.</summary>
	UnreadableMessages,
	/// <summary>The backup could not be saved; nothing was moved.</summary>
	BackupFailed
}

/// <summary>
/// The result of moving the tanks of the Hall of Fame to the tier they have in the game now, without a confirmation.
/// </summary>
internal sealed class HofTierCheckResult
{
	public HofTierCheckStatus Status
	{
		get; init;
	}

	public List<HofTankMove> Moves { get; init; } = [];

	/// <summary>Moves that are not complete: the tank is still in its old tier, and can be in the new one too.</summary>
	public List<HofTankMove> FailedMoves { get; init; } = [];

	/// <summary>Scores that are not in the Hall of Fame any more, because they are not in the best ones of a tank that was in two tiers.</summary>
	public List<TankHof> DroppedEntries { get; init; } = [];

	/// <summary>The tanks that were left where they are. With <see cref="HofTierCheckStatus.Checked"/>, their tier is not certain.</summary>
	public List<HofListedTank> NotMoved { get; init; } = [];
}

/// <summary>
/// A tank of the Hall of Fame that is not in its current tier, or whose tier is not certain.
/// </summary>
/// <param name="WargamingTier">The tier in the encyclopedia of Wargaming, or <c>null</c> when it does not have the tank.</param>
/// <param name="BlitzKitTier">The tier in the tank definitions of BlitzKit, or <c>null</c> when they do not have the tank.</param>
internal sealed record HofListedTank(string Tank, int ListedTier, int? WargamingTier, int? BlitzKitTier)
{
	/// <summary>The tier <c>nlbe updatehof</c> moves the tank to.</summary>
	public int CurrentTier => WargamingTier ?? BlitzKitTier ?? 0;

	public bool IsInWrongTier => CurrentTier is >= 1 and <= 10 && CurrentTier != ListedTier;

	/// <summary>Whether both sources have the tank, with the same tier.</summary>
	public bool HasCertainTier => WargamingTier != null && WargamingTier == BlitzKitTier;
}
