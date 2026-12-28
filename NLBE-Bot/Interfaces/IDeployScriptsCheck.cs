namespace NLBE_Bot.Interfaces;

using NLBE_Bot.Models;

internal interface IDeployScriptsCheck
{
	/// <summary>
	/// Whether the updater ran other deployment scripts than the ones in the package of this bot, after an update to a higher
	/// version. Never throws: when it cannot be determined, that is logged and the answer is <c>false</c>.
	/// </summary>
	public bool AreOutdated(DeploymentStatus status);
}
