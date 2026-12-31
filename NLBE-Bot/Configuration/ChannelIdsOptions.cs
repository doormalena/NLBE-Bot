namespace NLBE_Bot.Configuration;

/// <summary>
/// Discord channel IDs. IDs without <see cref="RequiredIdAttribute"/> belong to an optional feature and are only
/// required when that feature is enabled (see <see cref="BotOptions"/>).
/// </summary>
public class ChannelIdsOptions
{
	/// <summary>
	/// The channel where the bot posts its alerts and its reports for moderators.
	/// </summary>
	[RequiredId]
	public ulong BotNotifications
	{
		get; set;
	}

	/// <summary>
	/// The deputies (moderators) channel, where <c>deputypoll</c> runs and where the bot asks the deputies to give a new member the clan
	/// role. Only required with <see cref="FeaturesOptions.Polls"/>: without it, the deputies are not asked. The bot posts its member
	/// reports in <see cref="BotNotifications"/>.
	/// </summary>
	public ulong Deputies
	{
		get; set;
	}

	[RequiredId]
	public ulong General
	{
		get; set;
	}

	[RequiredId]
	public ulong HallOfFame
	{
		get; set;
	}

	/// <summary>
	/// Required for <see cref="FeaturesOptions.Tournaments"/> and <see cref="FeaturesOptions.ReactionTools"/>.
	/// </summary>
	public ulong TournamentLog
	{
		get; set;
	}

	[RequiredId]
	public ulong MasteryReplays
	{
		get; set;
	}

	[RequiredId]
	public ulong OldMembers
	{
		get; set;
	}


	/// <summary>
	/// Required for <see cref="FeaturesOptions.Polls"/>.
	/// </summary>
	public ulong DeputiesPolls
	{
		get; set;
	}

	[RequiredId]
	public ulong ReplayResults
	{
		get; set;
	}

	[RequiredId]
	public ulong Rules
	{
		get; set;
	}

	/// <summary>
	/// Required for <see cref="FeaturesOptions.Tournaments"/>.
	/// </summary>
	public ulong TournamentSignUp
	{
		get; set;
	}

	/// <summary>
	/// Required for <see cref="FeaturesOptions.WeeklyEvent"/>.
	/// </summary>
	public ulong WeeklyEvent
	{
		get; set;
	}

	[RequiredId]
	public ulong Welcome
	{
		get; set;
	}
}
