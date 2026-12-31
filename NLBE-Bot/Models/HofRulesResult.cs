namespace NLBE_Bot.Models;

/// <summary>
/// What reading or writing the post with the Hall of Fame rules came to.
/// </summary>
internal enum HofRulesStatus
{
	/// <summary>There is a post; <see cref="HofRulesResult.Text"/> has its text.</summary>
	Found,
	Missing,
	Placed,
	Changed,
	/// <summary>The post could not be placed. No scores are lost, but a tier can be in the channel twice.</summary>
	PlaceFailed,
	/// <summary>The text of the post could not be changed.</summary>
	ChangeFailed,
	ChannelMissing,
	/// <summary>Another bot posted some of the tier messages, which this bot cannot edit. Nothing was changed.</summary>
	ForeignMessages
}

internal sealed record HofRulesResult(HofRulesStatus Status, string? Text = null);
