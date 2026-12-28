namespace NLBE_Bot.Services;

using Microsoft.Extensions.Logging;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Models;
using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

/// <summary>
/// Compares the fingerprint of the deployment scripts that the updater recorded in <c>deploy-status.json</c> with the one of
/// the scripts in the package of this bot. The bot does not know where the scripts of the server are, and never runs any.
/// </summary>
internal sealed partial class DeployScriptsCheck(ILogger<DeployScriptsCheck> logger, string scriptsFolder) : IDeployScriptsCheck
{
	/// <summary>
	/// The scripts the updater runs, in the order of the fingerprint (see <c>Get-ScriptsFingerprint</c> in tools/deploy).
	/// </summary>
	private static readonly string[] _scripts = ["Deploy-NlbeBot.ps1", "NlbeDeploy.Functions.ps1"];

	private readonly ILogger<DeployScriptsCheck> _logger = logger ?? throw new ArgumentNullException(nameof(logger));
	private readonly string _scriptsFolder = scriptsFolder ?? throw new ArgumentNullException(nameof(scriptsFolder));

	public bool AreOutdated(DeploymentStatus status)
	{
		if (status.Outcome != DeploymentStatus.Updated || !status.IsUpgrade())
		{
			return false;
		}

		if (status.ScriptsFingerprint != null && !FingerprintPattern().IsMatch(status.ScriptsFingerprint))
		{
			_logger.LogWarning("The fingerprint of the deployment scripts of deployment {DeploymentId} is malformed; it is not checked whether they are outdated.", status.Id);
			return false;
		}

		string packageFingerprint;

		try
		{
			packageFingerprint = CalculateFingerprint();
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			_logger.LogWarning(ex, "The deployment scripts in {ScriptsFolder} could not be read; it is not checked whether those of the server are outdated.", _scriptsFolder);
			return false;
		}

		if (status.ScriptsFingerprint == packageFingerprint)
		{
			_logger.LogDebug("The deployment scripts of the server are those of v{Version}.", status.Version);
			return false;
		}

		_logger.LogWarning("The deployment scripts of the server are outdated: deployment {DeploymentId} ran {ServerFingerprint}, v{Version} has {PackageFingerprint}.",
			status.Id, status.ScriptsFingerprint ?? "scripts without a fingerprint", status.Version, packageFingerprint);
		return true;
	}

	/// <summary>
	/// The SHA-256 of the text with one line "name SHA-256 of the file" per script, each ended by LF. The bytes of the files are
	/// used as they are, without changing line endings.
	/// </summary>
	private string CalculateFingerprint()
	{
		StringBuilder text = new();

		foreach (string name in _scripts)
		{
			byte[] content = File.ReadAllBytes(Path.Combine(_scriptsFolder, name));
			text.Append(name).Append(' ').Append(Convert.ToHexStringLower(SHA256.HashData(content))).Append('\n');
		}

		return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
	}

	[GeneratedRegex(@"\A[0-9a-f]{64}\z")]
	private static partial Regex FingerprintPattern();
}
