namespace NLBE_Bot.Interfaces;

using NLBE_Bot.Models;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using WorldOfTanksBlitzApi.Models;

internal interface IHallOfFameService
{
	public Task<Tuple<string, IDiscordMessage?>> Handle(string title, ReplaySource replay, IDiscordChannel channel, IDiscordGuild guild, IDiscordMember member, IDiscordMessage lastCreatedDiscordMessage);

	/// <summary>
	/// Finds the unpinned tier messages in the channel, with their tier, newest first.
	/// </summary>
	public Task<List<Tuple<int, IDiscordMessage>>> FindTierMessages(IDiscordChannel hallOfFameChannel);

	/// <summary>
	/// Removes all entries, after saving a backup: resets the tier messages, creates the missing ones and deletes the extra ones.
	/// </summary>
	/// <exception cref="HofBackupFailedException">The backup could not be saved; nothing was changed.</exception>
	public Task<bool> CreateOrCleanHOFMessages(IDiscordChannel HOFchannel);

	/// <summary>
	/// Removes the entries of a player from every tier, after saving a backup. The name is case-sensitive.
	/// </summary>
	/// <exception cref="HofBackupFailedException">The backup could not be saved; nothing was changed.</exception>
	/// <returns>The tiers that were changed, and those that could not be.</returns>
	public Task<HofPlayerChange> RemovePlayer(IDiscordChannel hallOfFameChannel, string playerName);

	/// <summary>
	/// Renames a player in every tier, after saving a backup. The name is case-sensitive.
	/// </summary>
	/// <exception cref="HofBackupFailedException">The backup could not be saved; nothing was changed.</exception>
	/// <returns>The tiers that were changed, and those that could not be.</returns>
	public Task<HofPlayerChange> RenamePlayer(IDiscordChannel hallOfFameChannel, string oldName, string newName);

	/// <summary>
	/// Gives every tank in the Hall of Fame that is listed under one of its other names (<c>Object 140</c>) its current name
	/// (<c>Obj. 140</c>), moves the tanks that the game gave another tier to that tier, and gives every tier message the current title
	/// (<c>Tier X</c>). Saves a backup first.
	/// </summary>
	/// <exception cref="HofBackupFailedException">The backup could not be saved; nothing was changed.</exception>
	/// <param name="preview">When <c>true</c>, only works out what would change.</param>
	public Task<HofUpdateResult> UpdateTanksAndTitles(IDiscordGuild guild, bool preview = false);

	/// <summary>
	/// Moves the tanks that the game gave another tier to that tier, without a confirmation. So unlike <see cref="UpdateTanksAndTitles"/>
	/// it only moves a tank when Wargaming and BlitzKit give the same tier, and nothing when more than <paramref name="maxTanks"/> tanks
	/// are not in their current tier. It saves a backup first, and it does not rename other tanks.
	/// </summary>
	/// <param name="vehicles">All tanks, from <c>IVehiclesRepository.GetAllAsync</c>.</param>
	public Task<HofTierCheckResult> MoveTanksToCurrentTier(IDiscordGuild guild, IReadOnlyCollection<WotbVehicle> vehicles, int maxTanks);

	/// <summary>
	/// Works out what putting back a backup would change, without changing anything.
	/// </summary>
	/// <param name="number">The number of the backup, 1 for the newest. 0 for the newest one that differs from the Hall of Fame:
	/// the daily backup can already have the mistake to undo.</param>
	public Task<HofBackupResult> PreviewBackup(IDiscordGuild guild, int number = 0);

	/// <summary>
	/// Saves a backup, unless the newest one is the same as the Hall of Fame.
	/// </summary>
	/// <exception cref="HofBackupFailedException">The backup could not be saved.</exception>
	public Task BackUpWhenChanged(IDiscordGuild guild);

	/// <summary>
	/// Puts the tier messages back as they are in the backup, after saving a backup of how they are now.
	/// </summary>
	/// <exception cref="HofBackupFailedException">The backup could not be saved; nothing was changed.</exception>
	public Task<HofBackupResult> RestoreBackup(IDiscordGuild guild, HofBackup backup);

	/// <summary>
	/// Reads the post with the rules at the top of the Hall of Fame.
	/// </summary>
	/// <returns>Found (with its text) or missing, or why it cannot be changed: a missing channel, or tier messages of another bot.</returns>
	public Task<HofRulesResult> GetRules(IDiscordGuild guild);

	/// <summary>
	/// Changes the text of the post with the rules. When there is none, places it above the highest tier, after saving a backup.
	/// When that fails halfway, no score is lost, and calling it again finishes it.
	/// </summary>
	/// <exception cref="HofBackupFailedException">The backup could not be saved; nothing was changed.</exception>
	public Task<HofRulesResult> SetRules(IDiscordGuild guild, string text);

	public Task<List<Tuple<string, List<TankHof>>>> GetTankHofsPerPlayer(IDiscordGuild guild);

	/// <summary>
	/// Reposts the Hall of Fame tier messages as this bot when another bot posted any of them, and deletes the old ones.
	/// Saves a backup first, also when there is nothing to repost, for <see cref="RestoreMissingEntries"/> that follows it.
	/// </summary>
	/// <exception cref="HofBackupFailedException">The backup could not be saved; nothing was changed.</exception>
	/// <returns>The number of reposted messages, 0 when there was nothing to migrate, or null when the channel is missing.</returns>
	public Task<int?> MigrateHOFMessages(IDiscordGuild guild);

	/// <summary>
	/// Counts the tier messages <see cref="MigrateHOFMessages"/> would repost, without changing anything.
	/// </summary>
	/// <returns>The counts, or null when the channel is missing.</returns>
	public Task<HofMigrationPreview?> PreviewMigration(IDiscordGuild guild);

	/// <summary>
	/// Restores the Hall of Fame from the mastery replays channel, since the bot joined the server: adds the entries of the
	/// bot's results that report a Hall of Fame position but never reached it, and checks the replay uploads the bot never
	/// finished. The usual rules apply: a replay that is in the Hall of Fame is skipped, and a full tank only takes a replay
	/// with more damage than its lowest entry. Run it after <see cref="MigrateHOFMessages"/>.
	/// </summary>
	/// <param name="preview">When <c>true</c>, only works out what would be restored: no message is changed or posted.</param>
	/// <returns>What was (or would be) restored, or null when the mastery replays channel or the bot's own member is missing.</returns>
	public Task<HofRestoreResult?> RestoreMissingEntries(IDiscordGuild guild, bool preview = false);

	/// <summary>
	/// Checks the replay uploads in the mastery replays channel that the bot never finished, for example because it was offline
	/// or hung. Skipped while the Hall of Fame still has tier messages of another bot (see <see cref="MigrateHOFMessages"/>).
	/// </summary>
	/// <param name="since">From when to read the channel.</param>
	/// <param name="until">Uploads posted from then on are handled as they come in.</param>
	/// <returns>What was checked, or null when nothing was checked.</returns>
	public Task<HofRestoreResult?> ProcessMissedUploads(IDiscordGuild guild, DateTimeOffset since, DateTimeOffset until);

	/// <summary>
	/// Offers an entry to the Hall of Fame of its tank.
	/// </summary>
	/// <param name="replayId">The WotInspector ID of the replay, to recognize it in the Hall of Fame.</param>
	/// <param name="snapshot">The Hall of Fame as read for a series of entries; <c>null</c> to read it for this entry only.</param>
	public Task<HofEntryResult> AddEntry(IDiscordGuild guild, TankHof entry, string replayId, HofSnapshot? snapshot = null);

	/// <summary>
	/// Checks a replay uploaded by a clan member for the Hall of Fame and reacts on the upload when done.
	/// </summary>
	/// <returns><c>false</c> when the message has no replay.</returns>
	public Task<bool> ProcessUpload(IDiscordGuild guild, IDiscordChannel channel, IDiscordMessage message, IDiscordMember member);

	public Task HofAfterUpload(Tuple<string, IDiscordMessage?> returnedTuple, IDiscordMessage uploadMessage);
}
