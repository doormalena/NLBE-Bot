namespace NLBE_Bot.Configuration;

public class ChannelIdsOptions
{
	[RequiredId]
	public ulong BotTest
	{
		get; set;
	}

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

	[RequiredId]
	public ulong Log
	{
		get; set;
	}

	[RequiredId]
	public ulong Maps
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

	[RequiredId]
	public ulong Polls
	{
		get; set;
	}

	[RequiredId]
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

	[RequiredId]
	public ulong TournamentSignUp
	{
		get; set;
	}

	[RequiredId]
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
