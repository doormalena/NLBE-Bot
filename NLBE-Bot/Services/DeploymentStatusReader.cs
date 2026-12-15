namespace NLBE_Bot.Services;

using Microsoft.Extensions.Logging;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Models;
using System;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;

/// <summary>
/// Reads the file the updater writes after a deployment. The reader is tolerant: a missing file means there is nothing to
/// report, and a file that cannot be understood (invalid JSON, unknown outcome, malformed ID or version) is logged once as a
/// warning per content and then ignored, so a broken updater never breaks the bot. Because the file is written atomically,
/// it is only parsed again when its timestamp or size changed.
/// </summary>
internal sealed partial class DeploymentStatusReader(ILogger<DeploymentStatusReader> logger, string statusFile) : IDeploymentStatusReader
{
	private readonly ILogger<DeploymentStatusReader> _logger = logger ?? throw new ArgumentNullException(nameof(logger));
	private readonly string _statusFile = statusFile ?? throw new ArgumentNullException(nameof(statusFile));
	private readonly Lock _lock = new();
	private (DateTime LastWriteUtc, long Length)? _cachedStamp;
	private DeploymentStatus? _cachedStatus;

	public DeploymentStatus? Read()
	{
		lock (_lock)
		{
			try
			{
				FileInfo file = new(_statusFile);

				if (!file.Exists)
				{
					_cachedStamp = null;
					_cachedStatus = null;
					return null;
				}

				(DateTime, long) stamp = (file.LastWriteTimeUtc, file.Length);

				if (_cachedStamp == stamp)
				{
					return _cachedStatus;
				}

				string json = ReadAllText();
				_cachedStatus = Parse(json);
				_cachedStamp = stamp;
				return _cachedStatus;
			}
			catch (IOException ex)
			{
				// Not cached, so the next heartbeat tries again (the updater may be moving the file in).
				_logger.LogDebug(ex, "Deployment status file {StatusFile} could not be read; it is tried again later.", _statusFile);
				return null;
			}
			catch (UnauthorizedAccessException ex)
			{
				_logger.LogDebug(ex, "Deployment status file {StatusFile} could not be read; it is tried again later.", _statusFile);
				return null;
			}
		}
	}

	private string ReadAllText()
	{
		using FileStream stream = new(_statusFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
		using StreamReader reader = new(stream);
		return reader.ReadToEnd();
	}

	private DeploymentStatus? Parse(string json)
	{
		DeploymentStatus? status;

		try
		{
			status = string.IsNullOrWhiteSpace(json) ? null : JsonSerializer.Deserialize<DeploymentStatus>(json);
		}
		catch (JsonException ex)
		{
			_logger.LogWarning(ex, "Deployment status file {StatusFile} is not valid JSON; nothing is reported.", _statusFile);
			return null;
		}

		if (status == null)
		{
			_logger.LogWarning("Deployment status file {StatusFile} is empty; nothing is reported.", _statusFile);
			return null;
		}

		string? problem = Validate(status);

		if (problem != null)
		{
			_logger.LogWarning("Deployment status file {StatusFile} is ignored: {Problem}.", _statusFile, problem);
			return null;
		}

		return status;
	}

	/// <summary>
	/// The values end up in a Discord message, so only the expected shapes are accepted.
	/// </summary>
	private static string? Validate(DeploymentStatus status)
	{
		if (string.IsNullOrWhiteSpace(status.Id) || status.Id.Length > 64)
		{
			return "the id is missing or too long";
		}

		if (status.Outcome is not (DeploymentStatus.Updated or DeploymentStatus.RolledBack or DeploymentStatus.Refused))
		{
			return "the outcome is unknown";
		}

		if (!VersionPattern().IsMatch(status.PreviousVersion) || !VersionPattern().IsMatch(status.Version))
		{
			return "a version is not in the form major.minor.patch";
		}

		return null;
	}

	[GeneratedRegex(@"^\d{1,5}\.\d{1,5}\.\d{1,5}$")]
	private static partial Regex VersionPattern();
}
