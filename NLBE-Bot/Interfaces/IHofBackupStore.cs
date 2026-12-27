namespace NLBE_Bot.Interfaces;

using NLBE_Bot.Models;
using System.Threading.Tasks;

/// <summary>
/// Keeps the backups of the Hall of Fame.
/// </summary>
internal interface IHofBackupStore
{
	/// <returns><c>false</c> when the backup could not be saved; the error is logged.</returns>
	public Task<bool> SaveAsync(HofBackup backup);

	/// <returns>The newest backup, or <c>null</c> when there is none or it cannot be read; an error is logged.</returns>
	public Task<HofBackup?> ReadLatestAsync();
}
