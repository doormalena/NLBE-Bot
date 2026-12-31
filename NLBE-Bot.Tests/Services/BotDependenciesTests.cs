namespace NLBE_Bot.Tests.Services;

using NLBE_Bot.Interfaces;
using NLBE_Bot.Services;
using NSubstitute;
using System;

[TestClass]
public class BotDependenciesTests
{
	[TestMethod]
	public void BotRuntime_ExposesItsDependencies()
	{
		// Arrange.
		IBotState botState = Substitute.For<IBotState>();
		ICatchUpService catchUp = Substitute.For<ICatchUpService>();
		FixedTimeProvider time = new(DateTimeOffset.UnixEpoch);

		// Act.
		BotRuntime runtime = new(botState, catchUp, time);

		// Assert.
		Assert.AreSame(botState, runtime.State);
		Assert.AreSame(catchUp, runtime.CatchUp);
		Assert.AreSame(time, runtime.Time);
	}

	[TestMethod]
	public void BotRuntime_ThrowsArgumentNullException_WhenADependencyIsNull()
	{
		// Act & Assert.
		Assert.ThrowsExactly<ArgumentNullException>(() => new BotRuntime(null!, Substitute.For<ICatchUpService>(), TimeProvider.System));
		Assert.ThrowsExactly<ArgumentNullException>(() => new BotRuntime(Substitute.For<IBotState>(), null!, TimeProvider.System));
		Assert.ThrowsExactly<ArgumentNullException>(() => new BotRuntime(Substitute.For<IBotState>(), Substitute.For<ICatchUpService>(), null!));
	}

	[TestMethod]
	public void BotJobs_ExposesItsDependencies()
	{
		// Arrange.
		IVerifyServerNicknamesJob verify = Substitute.For<IVerifyServerNicknamesJob>();
		IAnnounceWeeklyWinnerJob announce = Substitute.For<IAnnounceWeeklyWinnerJob>();

		IReportDeploymentJob report = Substitute.For<IReportDeploymentJob>();
		IBackUpHallOfFameJob backUp = Substitute.For<IBackUpHallOfFameJob>();
		IMoveHallOfFameTanksJob move = Substitute.For<IMoveHallOfFameTanksJob>();

		// Act.
		BotJobs jobs = new(verify, announce, report, backUp, move);

		// Assert.
		Assert.AreSame(verify, jobs.VerifyServerNicknames);
		Assert.AreSame(announce, jobs.AnnounceWeeklyWinner);
		Assert.AreSame(report, jobs.ReportDeployment);
		Assert.AreSame(backUp, jobs.BackUpHallOfFame);
		Assert.AreSame(move, jobs.MoveHallOfFameTanks);
	}

	[TestMethod]
	public void BotJobs_ThrowsArgumentNullException_WhenAJobIsNull()
	{
		// Act & Assert.
		Assert.ThrowsExactly<ArgumentNullException>(() => new BotJobs(null!, Substitute.For<IAnnounceWeeklyWinnerJob>(), Substitute.For<IReportDeploymentJob>(), Substitute.For<IBackUpHallOfFameJob>(), Substitute.For<IMoveHallOfFameTanksJob>()));
		Assert.ThrowsExactly<ArgumentNullException>(() => new BotJobs(Substitute.For<IVerifyServerNicknamesJob>(), null!, Substitute.For<IReportDeploymentJob>(), Substitute.For<IBackUpHallOfFameJob>(), Substitute.For<IMoveHallOfFameTanksJob>()));
		Assert.ThrowsExactly<ArgumentNullException>(() => new BotJobs(Substitute.For<IVerifyServerNicknamesJob>(), Substitute.For<IAnnounceWeeklyWinnerJob>(), null!, Substitute.For<IBackUpHallOfFameJob>(), Substitute.For<IMoveHallOfFameTanksJob>()));
		Assert.ThrowsExactly<ArgumentNullException>(() => new BotJobs(Substitute.For<IVerifyServerNicknamesJob>(), Substitute.For<IAnnounceWeeklyWinnerJob>(), Substitute.For<IReportDeploymentJob>(), null!, Substitute.For<IMoveHallOfFameTanksJob>()));
		Assert.ThrowsExactly<ArgumentNullException>(() => new BotJobs(Substitute.For<IVerifyServerNicknamesJob>(), Substitute.For<IAnnounceWeeklyWinnerJob>(), Substitute.For<IReportDeploymentJob>(), Substitute.For<IBackUpHallOfFameJob>(), null!));
	}
}
