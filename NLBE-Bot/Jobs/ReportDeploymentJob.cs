namespace NLBE_Bot.Jobs;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NLBE_Bot.Configuration;
using NLBE_Bot.Helpers;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Models;
using System;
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

		switch (status.Outcome)
		{
			case DeploymentStatus.Updated:
				_logger.LogInformation("Deployment reported: updated from {PreviousVersion} to {Version} ({DeploymentId}).", status.PreviousVersion, status.Version, status.Id);
				break;
			case DeploymentStatus.RolledBack:
				_logger.LogError("Deployment reported: the update to {Version} failed ({Reason}); rolled back to {PreviousVersion} ({DeploymentId}).", status.Version, status.Reason ?? "unknown", status.PreviousVersion, status.Id);
				break;
			default:
				_logger.LogError("Deployment reported: the update to {Version} was not installed ({Reason}); {PreviousVersion} keeps running ({DeploymentId}).", status.Version, status.Reason ?? "unknown", status.PreviousVersion, status.Id);
				break;
		}
	}

	internal static string BuildMessage(DeploymentStatus status)
	{
		return status.Outcome switch
		{
			DeploymentStatus.Updated => "\u2705 Bijgewerkt van v" + status.PreviousVersion + " naar v" + status.Version + "." + ReleaseLink(status.ReleaseUrl),
			DeploymentStatus.RolledBack => "De update naar v" + status.Version + " is mislukt (" + DutchReason(status.Reason) + "). Teruggezet naar v" + status.PreviousVersion + ".",
			_ => "Update naar v" + status.Version + " niet ge\u00EFnstalleerd: " + DutchReason(status.Reason) + ". v" + status.PreviousVersion + " blijft draaien.",
		};
	}

	/// <summary>
	/// The link is only shown for an https address, and between angle brackets so Discord does not add a second preview.
	/// </summary>
	private static string ReleaseLink(string? url)
	{
		return Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) && uri.Scheme == Uri.UriSchemeHttps
			? "\n<" + uri.AbsoluteUri + ">"
			: string.Empty;
	}

	internal static string DutchReason(string? reason)
	{
		return reason switch
		{
			"not-ready" => "de nieuwe versie startte niet",
			"attestation-failed" => "de herkomst van het pakket kon niet worden gecontroleerd",
			"requirements-not-met" => "de server voldoet niet aan de eisen van de nieuwe versie",
			"download-failed" => "het pakket kon niet worden gedownload",
			"package-invalid" => "het pakket is onvolledig of ongeldig",
			"install-failed" => "de installatie is mislukt",
			_ => "onbekende reden",
		};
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
