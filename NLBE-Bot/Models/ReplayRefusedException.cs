namespace NLBE_Bot.Models;

using System;

/// <summary>
/// A replay the bot does not read, e.g. because it is too large or not a replay. The message is in Dutch, for the member
/// who posted it.
/// </summary>
internal sealed class ReplayRefusedException(string message) : Exception(message)
{
}
