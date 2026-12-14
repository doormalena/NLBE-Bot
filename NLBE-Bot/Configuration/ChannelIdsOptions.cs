namespace NLBE_Bot.Configuration;

/// <summary>
/// Discord channel IDs. IDs without <see cref="RequiredIdAttribute"/> belong to an optional feature and are only
/// required when that feature is enabled (see <see cref="BotOptions"/>).
/// </summary>
public class ChannelIdsOptions
{
	[RequiredId]
	public ulong BotTest
	{
		get; set;
	}

	/// <summary>
	/// The deputies (moderators) channel: the bot reports here what they may need to act on (members who did not finish
	/// registering, the daily nickname check) and <see cref="FeaturesOptions.Polls"/> uses it for the deputy polls.
	/// </summary>
	[RequiredId]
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
	public ulong Log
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
