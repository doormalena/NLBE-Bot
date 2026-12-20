namespace NLBE_Bot.Models;

using System;

/// <summary>
/// How long the nickname of a member has matched no WoTB player, counted in daily checks in a row.
/// </summary>
internal class NicknameProblem
{
	/// <summary>The date of the first check that found the problem.</summary>
	public DateTime Since
	{
		get; set;
	}

	/// <summary>The number of daily checks in a row that found it.</summary>
	public int Days
	{
		get; set;
	}

	/// <summary>The date of the last check that counted it, so a check that runs again on the same day does not count twice.</summary>
	public DateTime LastCounted
	{
		get; set;
	}
}
