namespace NLBE_Bot.Models;

using System;

/// <summary>
/// The Hall of Fame could not be backed up, so the change was not started. The cause is already logged.
/// </summary>
public sealed class HofBackupFailedException() : Exception("The Hall of Fame could not be backed up, so nothing was changed.")
{
}
