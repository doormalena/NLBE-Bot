namespace NLBE_Bot.Models;

using System;
using System.Collections.Generic;

/// <summary>
/// The outcome of restoring the Hall of Fame from the mastery replays channel, or of its preview.
/// </summary>
internal sealed class HofRestoreResult
{
	/// <summary>Results with a Hall of Fame position that were (or, in a preview, would be) added to the Hall of Fame.</summary>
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

	/// <summary>Replay uploads the bot never finished, checked (or, in a preview, to check) for the Hall of Fame.</summary>
	public int UploadsProcessed
	{
		get; set;
	}

	/// <summary>Replay uploads the bot never finished, skipped because the author is no longer an NLBE member.</summary>
	public int UploadsSkipped
	{
		get; set;
	}

	/// <summary>The entries counted in <see cref="Restored"/>, oldest first.</summary>
	public List<HofRestoredEntry> RestoredEntries
	{
		get;
	} = [];

	/// <summary>The uploads counted in <see cref="UploadsProcessed"/>, oldest first.</summary>
	public List<HofMissedUpload> MissedUploads
	{
		get;
	} = [];
}

/// <param name="Position">The position of the entry for its tank when it was added.</param>
internal sealed record HofRestoredEntry(TankHof Entry, int Position);

/// <param name="PlayerName">The in-game name (with the clan tag) of the member who posted the upload.</param>
internal sealed record HofMissedUpload(string PlayerName, DateTimeOffset Posted, string FileName);

/// <param name="TierMessages">The tier messages in the Hall of Fame channel.</param>
/// <param name="ForeignMessages">The tier messages another bot posted; when there are any, all tier messages are reposted.</param>
internal sealed record HofMigrationPreview(int TierMessages, int ForeignMessages);
