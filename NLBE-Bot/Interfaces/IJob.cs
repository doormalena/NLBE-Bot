namespace NLBE_Bot.Interfaces;

using System;
using System.Threading.Tasks;

internal interface IJob
{
	public Task Execute(IDiscordGuild guild, DateTime now);
}

internal interface IVerifyServerNicknamesJob : IJob;

internal interface IAnnounceWeeklyWinnerJob : IJob;

internal interface IReportDeploymentJob : IJob;

internal interface IBackUpHallOfFameJob : IJob;

internal interface IMoveHallOfFameTanksJob : IJob;
