namespace NLBE_Bot.Models;

using System;
using System.Collections.Generic;

/// <summary>
/// A copy of the tier messages of the Hall of Fame, exactly as they were in Discord.
/// </summary>
/// <param name="Reason">The command that made the backup, before it changed anything.</param>
/// <param name="Messages">The tier messages, oldest first: from the highest tier to the lowest.</param>
internal sealed record HofBackup(DateTimeOffset Created, string Reason, IReadOnlyList<HofBackupMessage> Messages);

internal sealed record HofBackupMessage(ulong Id, string Title, string Description, IReadOnlyList<HofBackupField> Fields);

internal sealed record HofBackupField(string Name, string Value, bool Inline);
