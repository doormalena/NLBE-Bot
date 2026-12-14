namespace NLBE_Bot.Configuration;

/// <summary>
/// Toggles for optional bot functionality. Disabled features neither react to Discord events nor expose their commands,
/// and their channel and role IDs do not have to be configured.
/// </summary>
internal class FeaturesOptions
{
	/// <summary>
	/// The Deputypoll command. On by default: the NLBE and development servers both have the deputy channels and roles.
	/// </summary>
	public bool Polls
	{
		get; set;
	} = true;

	/// <summary>
	/// The Reageer and Verwijderreactie commands, used to add or remove reactions on messages through the bot.
	/// </summary>
	public bool ReactionTools
	{
		get; set;
	}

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
