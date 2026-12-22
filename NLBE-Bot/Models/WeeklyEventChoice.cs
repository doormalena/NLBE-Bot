namespace NLBE_Bot.Models;

/// <summary>
/// Who chose the tank of a new weekly event, when it was not picked at random (<see cref="RandomTankReason"/>).
/// </summary>
internal enum WeeklyEventChoice
{
	/// <summary>The winner of the weekly event that ended chose the tank by private message.</summary>
	Winner,

	/// <summary>A moderator started the event with <c>nlbe weekly &lt;tank&gt;</c> or chose the tank by private message.</summary>
	Moderator
}
