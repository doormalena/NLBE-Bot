namespace NLBE_Bot.Configuration;

/// <summary>
/// Discord role IDs. IDs without <see cref="RequiredIdAttribute"/> belong to an optional feature and are only
/// required when that feature is enabled (see <see cref="BotOptions"/>).
/// </summary>
public class RoleIdsOptions
{
	/// <summary>
	/// Server administrators (`Beheerder`).
	/// </summary>
	[RequiredId]
	public ulong Administrator
	{
		get; set;
	}

	[RequiredId]
	public ulong Deputy
	{
		get; set;
	}

	/// <summary>
	/// Required for <see cref="FeaturesOptions.Polls"/>. Its members are the only ones who can confirm a new member for the NLBE
	/// clan role; without it a Discord admin is asked to give that role.
	/// </summary>
	public ulong DeputyNlbe
	{
		get; set;
	}

	/// <summary>
	/// Required for <see cref="FeaturesOptions.Polls"/>. Its members are the only ones who can confirm a new member for the NLBE2
	/// clan role; without it a Discord admin is asked to give that role.
	/// </summary>
	public ulong DeputyNlbe2
	{
		get; set;
	}

	[RequiredId]
	public ulong DiscordAdmin
	{
		get; set;
	}

	/// <summary>
	/// Default role for any member that accepted the rules (`Leden`).
	/// </summary>
	[RequiredId]
	public ulong Members
	{
		get; set;
	}

	[RequiredId]
	public ulong MustReadRules
	{
		get; set;
	}

	/// <summary>
	/// Members of the NLBE clan.
	/// </summary>
	[RequiredId]
	public ulong Nlbe
	{
		get; set;
	}

	/// <summary>
	/// Members of the NLBE2 clan.
	/// </summary>
	[RequiredId]
	public ulong Nlbe2
	{
		get; set;
	}

	[RequiredId]
	public ulong Noob
	{
		get; set;
	}

	/// <summary>
	/// Tournament organisers (`Toernooi directie`). Required for <see cref="FeaturesOptions.Tournaments"/>.
	/// </summary>
	public ulong TournamentDirectors
	{
		get; set;
	}
}
