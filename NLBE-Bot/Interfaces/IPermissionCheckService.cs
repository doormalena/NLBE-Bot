namespace NLBE_Bot.Interfaces;

internal interface IPermissionCheckService
{
	/// <summary>
	/// Checks that the configured channels and roles exist and that the bot has the permissions and role position it
	/// needs, logging a warning for every problem.
	/// </summary>
	/// <returns>The number of problems found.</returns>
	public int Check(IDiscordGuild guild);
}
