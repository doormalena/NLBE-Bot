namespace NLBE_Bot.Services;

using NLBE_Bot.Interfaces;
using NLBE_Bot.Jobs;
using System;
using WorldOfTanksBlitzApi.Interfaces;

/// <summary>
/// The domain services the commands of <see cref="BotCommands"/> and the <see cref="EventHandlers.MessageEventHandler"/> delegate to.
/// </summary>
internal sealed class BotServices(IMessageService messageService,
								 IUserService userService,
								 IClanService clanService,
								 IMapService mapService,
								 ITournamentService tournamentService,
								 IHallOfFameService hallOfFameService,
								 IWeeklyEventService weeklyEventService)
{
	public IMessageService Messages { get; } = messageService ?? throw new ArgumentNullException(nameof(messageService));
	public IUserService Users { get; } = userService ?? throw new ArgumentNullException(nameof(userService));
	public IClanService Clans { get; } = clanService ?? throw new ArgumentNullException(nameof(clanService));
	public IMapService Maps { get; } = mapService ?? throw new ArgumentNullException(nameof(mapService));
	public ITournamentService Tournaments { get; } = tournamentService ?? throw new ArgumentNullException(nameof(tournamentService));
	public IHallOfFameService HallOfFame { get; } = hallOfFameService ?? throw new ArgumentNullException(nameof(hallOfFameService));
	public IWeeklyEventService WeeklyEvents { get; } = weeklyEventService ?? throw new ArgumentNullException(nameof(weeklyEventService));
}

/// <summary>
/// The sources of Wargaming and Blitzstars data the commands of <see cref="BotCommands"/> look players and clans up in.
/// </summary>
internal sealed class WotbLookups(IAccountsRepository accountsRepository,
								  IClansRepository clansRepository,
								  IBlitzstarsService blitzstarsService,
								  IVehiclesRepository vehiclesRepository)
{
	public IVehiclesRepository Vehicles { get; } = vehiclesRepository ?? throw new ArgumentNullException(nameof(vehiclesRepository));
	public IAccountsRepository Accounts { get; } = accountsRepository ?? throw new ArgumentNullException(nameof(accountsRepository));
	public IClansRepository Clans { get; } = clansRepository ?? throw new ArgumentNullException(nameof(clansRepository));
	public IBlitzstarsService Blitzstars { get; } = blitzstarsService ?? throw new ArgumentNullException(nameof(blitzstarsService));
}

/// <summary>
/// The runtime state of the bot, the catch-up that runs when events are turned back on and the clock with the
/// local time zone. Kept apart from <see cref="BotServices"/>: the catch-up depends on the message event handler, which uses <see cref="BotServices"/>.
/// </summary>
internal sealed class BotRuntime(IBotState botState, ICatchUpService catchUpService, TimeProvider timeProvider)
{
	public IBotState State { get; } = botState ?? throw new ArgumentNullException(nameof(botState));
	public ICatchUpService CatchUp { get; } = catchUpService ?? throw new ArgumentNullException(nameof(catchUpService));
	public TimeProvider Time { get; } = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
}

/// <summary>
/// The periodic jobs <see cref="EventHandlers.BotEventHandler"/> runs on a heartbeat.
/// </summary>
internal sealed class BotJobs(IVerifyServerNicknamesJob verifyServerNicknamesJob, IAnnounceWeeklyWinnerJob announceWeeklyWinnerJob, IReportDeploymentJob reportDeploymentJob,
							  IBackUpHallOfFameJob backUpHallOfFameJob)
{
	public IVerifyServerNicknamesJob VerifyServerNicknames { get; } = verifyServerNicknamesJob ?? throw new ArgumentNullException(nameof(verifyServerNicknamesJob));
	public IAnnounceWeeklyWinnerJob AnnounceWeeklyWinner { get; } = announceWeeklyWinnerJob ?? throw new ArgumentNullException(nameof(announceWeeklyWinnerJob));
	public IReportDeploymentJob ReportDeployment { get; } = reportDeploymentJob ?? throw new ArgumentNullException(nameof(reportDeploymentJob));
	public IBackUpHallOfFameJob BackUpHallOfFame { get; } = backUpHallOfFameJob ?? throw new ArgumentNullException(nameof(backUpHallOfFameJob));
}
