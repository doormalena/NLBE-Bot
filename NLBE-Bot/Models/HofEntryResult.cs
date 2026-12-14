namespace NLBE_Bot.Models;

/// <summary>
/// What happened when an entry was offered to the Hall of Fame.
/// </summary>
internal enum HofEntryStatus
{
	/// <summary>The entry was added, possibly replacing the lowest entry of its tank.</summary>
	Added,

	/// <summary>The replay is already in the Hall of Fame.</summary>
	AlreadyPresent,

	/// <summary>The tank already has the maximum number of entries, all with at least as much damage.</summary>
	NotGoodEnough,

	/// <summary>No tier message was found or created, for example while another bot's tier messages are in the channel.</summary>
	NoTierMessage,

	/// <summary>The tier message could not be edited.</summary>
	EditFailed
}

/// <param name="Position">The position of the entry for its tank when it was added; 0 otherwise.</param>
/// <param name="LowestDamage">The damage of the lowest entry of the tank when the entry was not good enough; 0 otherwise.</param>
internal sealed record HofEntryResult(HofEntryStatus Status, int Position = 0, int LowestDamage = 0);
