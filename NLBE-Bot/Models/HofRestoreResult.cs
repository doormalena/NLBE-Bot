namespace NLBE_Bot.Models;

/// <summary>
/// The outcome of restoring the Hall of Fame from the mastery replays channel.
/// </summary>
internal sealed class HofRestoreResult
{
	/// <summary>Results with a Hall of Fame position that were added to the Hall of Fame.</summary>
	public int Restored
	{
		get; set;
	}

	/// <summary>Results with a Hall of Fame position that are already in the Hall of Fame.</summary>
	public int AlreadyPresent
	{
		get; set;
	}

	/// <summary>Results with a Hall of Fame position that no longer beat the lowest entry of their tank.</summary>
	public int NotGoodEnough
	{
		get; set;
	}

	/// <summary>Results or replay uploads that could not be handled; the log says why.</summary>
	public int Failed
	{
		get; set;
	}

	/// <summary>Replay uploads the bot never finished, now checked for the Hall of Fame.</summary>
	public int UploadsProcessed
	{
		get; set;
	}

	/// <summary>Replay uploads the bot never finished, skipped because the author is no longer an NLBE member.</summary>
	public int UploadsSkipped
	{
		get; set;
	}
}
