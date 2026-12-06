namespace NLBE_Bot.Configuration;

/// <summary>
/// Toggles for optional bot functionality. Disabled features neither react to Discord events nor expose their commands.
/// </summary>
internal class FeaturesOptions
{
	/// <summary>
	/// Tournament sign-up logging and the tournament commands (Toernooi, Toernooien, Tagteams, Teams).
	/// </summary>
	public bool Tournaments
	{
		get; set;
	}

	/// <summary>
	/// Weekly event: replay scoring, tank selection by DM, winner announcement and the Weekly command.
	/// </summary>
	public bool WeeklyEvent
	{
		get; set;
	}
}
