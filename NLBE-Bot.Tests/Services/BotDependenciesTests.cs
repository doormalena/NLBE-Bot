namespace NLBE_Bot.Tests.Services;

using NLBE_Bot.Interfaces;
using NLBE_Bot.Jobs;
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

		// Act.
		BotRuntime runtime = new(botState, catchUp);

		// Assert.
		Assert.AreSame(botState, runtime.State);
		Assert.AreSame(catchUp, runtime.CatchUp);
	}

	[TestMethod]
	public void BotRuntime_ThrowsArgumentNullException_WhenADependencyIsNull()
	{
		// Act & Assert.
		Assert.ThrowsExactly<ArgumentNullException>(() => new BotRuntime(null!, Substitute.For<ICatchUpService>()));
		Assert.ThrowsExactly<ArgumentNullException>(() => new BotRuntime(Substitute.For<IBotState>(), null!));
	}

	[TestMethod]
	public void BotJobs_ExposesItsDependencies()
	{
		// Arrange.
		IVerifyServerNicknamesJob verify = Substitute.For<IVerifyServerNicknamesJob>();
		IAnnounceWeeklyWinnerJob announce = Substitute.For<IAnnounceWeeklyWinnerJob>();

		IReportDeploymentJob report = Substitute.For<IReportDeploymentJob>();

		// Act.
		BotJobs jobs = new(verify, announce, report);

		// Assert.
		Assert.AreSame(verify, jobs.VerifyServerNicknames);
		Assert.AreSame(announce, jobs.AnnounceWeeklyWinner);
		Assert.AreSame(report, jobs.ReportDeployment);
	}

	[TestMethod]
	public void BotJobs_ThrowsArgumentNullException_WhenAJobIsNull()
	{
		// Act & Assert.
		Assert.ThrowsExactly<ArgumentNullException>(() => new BotJobs(null!, Substitute.For<IAnnounceWeeklyWinnerJob>(), Substitute.For<IReportDeploymentJob>()));
		Assert.ThrowsExactly<ArgumentNullException>(() => new BotJobs(Substitute.For<IVerifyServerNicknamesJob>(), null!, Substitute.For<IReportDeploymentJob>()));
		Assert.ThrowsExactly<ArgumentNullException>(() => new BotJobs(Substitute.For<IVerifyServerNicknamesJob>(), Substitute.For<IAnnounceWeeklyWinnerJob>(), null!));
	}
}
