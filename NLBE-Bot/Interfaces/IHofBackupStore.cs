namespace NLBE_Bot.Interfaces;

using NLBE_Bot.Models;
using System.Collections.Generic;
using System.Threading.Tasks;

/// <summary>
/// Keeps the backups of the Hall of Fame.
/// </summary>
internal interface IHofBackupStore
{
	/// <returns><c>false</c> when the backup could not be saved; the error is logged.</returns>
	public Task<bool> SaveAsync(HofBackup backup);

	/// <returns>The last backups, newest first. A backup that cannot be read is left out; an error is logged.</returns>
	public Task<IReadOnlyList<HofBackup>> ReadRecentAsync();
}
