namespace NLBE_Bot.Jobs;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NLBE_Bot.Configuration;
using NLBE_Bot.Helpers;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Models;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

/// <summary>
/// Reports the outcome of a deployment (<see cref="DeploymentStatus"/>, written by the updater) in the Bot Test channel,
/// once per deployment: the ID is stored in <see cref="IBotState.LastReportedDeploymentId"/> after the post succeeded, so a
/// failed post is retried on a later heartbeat and a reported deployment is never reported again, also after a restart.
/// </summary>
internal class ReportDeploymentJob(IDeploymentStatusReader reader,
								IOptions<BotOptions> options,
								IBotState botState,
								ILogger<ReportDeploymentJob> logger) : IReportDeploymentJob
{
	/// <summary>
	/// The reason codes the updater writes, with their text in the message.
	/// </summary>
	private static readonly Dictionary<string, string> _dutchReasons = new(StringComparer.Ordinal)
	{
		["not-ready"] = "de nieuwe versie startte niet",
		["attestation-failed"] = "de herkomst van het pakket kon niet worden gecontroleerd",
		["requirements-not-met"] = "de server voldoet niet aan de eisen van de nieuwe versie",
		["download-failed"] = "het pakket kon niet worden gedownload",
		["package-invalid"] = "het pakket is onvolledig of ongeldig",
		["install-failed"] = "de installatie is mislukt",
	};

	private readonly IDeploymentStatusReader _reader = reader ?? throw new ArgumentNullException(nameof(reader));
	private readonly IBotState _botState = botState ?? throw new ArgumentNullException(nameof(botState));
	private readonly ILogger<ReportDeploymentJob> _logger = logger ?? throw new ArgumentNullException(nameof(logger));
	private readonly BotOptions _options = options?.Value ?? throw new ArgumentNullException(nameof(options));
	private string? _failureLoggedFor;

	/// <summary>
	/// The version this bot runs (MajorMinorPatch is compared); settable for tests.
	/// </summary>
	internal string RunningVersion
	{
		get; init;
	} = Constants.Version;

	public async Task Execute(IDiscordGuild guild, DateTime now)
	{
		DeploymentStatus? status = _reader.Read();

		if (status == null || status.Id == _botState.LastReportedDeploymentId)
		{
			return;
		}

		IDiscordChannel? channel = guild.GetChannel(_options.ChannelIds.BotTest);

		if (channel == null)
		{
			LogFailureOnce(status.Id, null);
			return;
		}

		MessageSeverity severity = status.Outcome == DeploymentStatus.Updated ? MessageSeverity.Information : MessageSeverity.Error;
		IDiscordEmbed embed = MessageStyle.CreateEmbed(severity, BuildMessage(status));

		try
		{
			await channel.SendMessageAsync(embed);
		}
		catch (Exception ex)
		{
			LogFailureOnce(status.Id, ex);
			return;
		}

		_botState.LastReportedDeploymentId = status.Id;
		_failureLoggedFor = null;
		LogOutcome(status);
	}

	private void LogFailureOnce(string id, Exception? ex)
	{
		if (_failureLoggedFor == id)
		{
			return;
		}

		_failureLoggedFor = id;
		_logger.LogWarning(ex, "Deployment {DeploymentId} not reported yet: the Bot Test channel {ChannelId} is missing or the message could not be posted; it is retried on a later heartbeat.", id, _options.ChannelIds.BotTest);
	}

	private void LogOutcome(DeploymentStatus status)
	{
		string runningVersion = ToMajorMinorPatch(RunningVersion);
		string expectedVersion = status.Outcome == DeploymentStatus.Updated ? status.Version : status.PreviousVersion;

		if (runningVersion != expectedVersion)
		{
			_logger.LogWarning("Deployment {DeploymentId} ({Outcome}) says version {ExpectedVersion} is running, but this is {RunningVersion}; the report is posted as written.",
				status.Id, status.Outcome, expectedVersion, runningVersion);
		}

		// A failed update is a warning here, not an error: errors are also posted in Bot Test as an alert (see NLBEBot:Alerts), and
		// the message about the deployment is there already. The updater logs the failure as an error in its own log.
		switch (status.Outcome)
		{
			case DeploymentStatus.Updated:
				_logger.LogInformation("Deployment reported: updated from {PreviousVersion} to {Version} ({DeploymentId}).", status.PreviousVersion, status.Version, status.Id);
				break;
			case DeploymentStatus.RolledBack:
				_logger.LogWarning("Deployment reported: the update to {Version} failed ({Reason}); rolled back to {PreviousVersion} ({DeploymentId}).", status.Version, status.Reason ?? "unknown", status.PreviousVersion, status.Id);
				break;
			default:
				_logger.LogWarning("Deployment reported: the update to {Version} was not installed ({Reason}); {PreviousVersion} keeps running ({DeploymentId}).", status.Version, status.Reason ?? "unknown", status.PreviousVersion, status.Id);
				break;
		}
	}

	/// <summary>
	/// The text without the symbol of a failure, which <see cref="MessageStyle"/> adds.
	/// </summary>
	internal static string BuildMessage(DeploymentStatus status)
	{
		DeploymentLinks links = new(status);
		string previousVersion = links.Version(status.PreviousVersion);
		string version = links.Version(status.Version);

		return status.Outcome switch
		{
			DeploymentStatus.Updated => "\u2705 Bijgewerkt van " + previousVersion + " naar " + version + "." + links.ComparisonLine(),
			DeploymentStatus.RolledBack => "De update naar " + version + " is mislukt (" + DutchReason(status.Reason) + "). Teruggezet naar " + previousVersion + "." + links.IssueLine(KnownReason(status.Reason)),
			_ => "Update naar " + version + " niet ge\u00EFnstalleerd: " + DutchReason(status.Reason) + ". " + previousVersion + " blijft draaien.",
		};
	}

	internal static string DutchReason(string? reason)
	{
		return reason != null && _dutchReasons.TryGetValue(reason, out string? text) ? text : "onbekende reden";
	}

	/// <summary>
	/// The reason code when it is one the updater can write, else <c>null</c>: the reader does not check it, so another value must
	/// not end up in a public issue.
	/// </summary>
	private static string? KnownReason(string? reason)
	{
		return reason != null && _dutchReasons.ContainsKey(reason) ? reason : null;
	}

	/// <summary>
	/// "3.8.32+Sha.ed3470a" and "3.8.32-beta.1" become "3.8.32".
	/// </summary>
	internal static string ToMajorMinorPatch(string version)
	{
		int end = version.IndexOfAny(['+', '-']);
		return end < 0 ? version : version[..end];
	}
}
