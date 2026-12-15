namespace NLBE_Bot.Interfaces;

using NLBE_Bot.Models;

internal interface IDeploymentStatusReader
{
	/// <summary>
	/// Reads <c>deploy-status.json</c>.
	/// </summary>
	/// <returns>The status, or <c>null</c> when there is nothing to report: the file does not exist, is empty or invalid.</returns>
	public DeploymentStatus? Read();
}
