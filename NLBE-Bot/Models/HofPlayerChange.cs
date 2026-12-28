namespace NLBE_Bot.Models;

using System.Collections.Generic;

/// <summary>
/// What removing or renaming a player changed in the Hall of Fame. Both lists are empty when the player has no entries.
/// </summary>
/// <param name="ChangedTiers">The tiers in which the player was changed in every message.</param>
/// <param name="FailedTiers">The tiers with a message that could not be changed, so the player can still be in it; the log says why.</param>
internal sealed record HofPlayerChange(IReadOnlyList<int> ChangedTiers, IReadOnlyList<int> FailedTiers);
