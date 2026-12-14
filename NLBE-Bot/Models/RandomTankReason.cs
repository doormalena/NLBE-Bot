namespace NLBE_Bot.Models;

/// <summary>
/// Why the bot picks the tank of a new weekly event itself.
/// </summary>
internal enum RandomTankReason
{
	/// <summary>The winner did not choose a tank in time.</summary>
	WinnerDidNotChoose,

	/// <summary>Nobody took part in the weekly event that ended.</summary>
	NoParticipants,

	/// <summary>The winner is not on the server or could not be asked by private message.</summary>
	WinnerNotReachable,

	/// <summary>No weekly event was running.</summary>
	NoRunningEvent
}
