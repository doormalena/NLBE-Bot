namespace NLBE_Bot.Helpers;

using NLBE_Bot.Models;
using System;
using System.Globalization;
using System.Text.RegularExpressions;

/// <summary>
/// The GitHub links in the message about a deployment. They are only made when the release address is exactly the one the
/// updater writes for the version (<c>https://github.com/owner/repository/releases/tag/v1.2.3</c>); otherwise the versions are
/// plain text and there are no other links.
/// </summary>
internal sealed partial class DeploymentLinks
{
	private const string UnknownReason = "unknown";

	private readonly DeploymentStatus _status;
	private readonly string? _repository;

	public DeploymentLinks(DeploymentStatus status)
	{
		_status = status ?? throw new ArgumentNullException(nameof(status));
		Match match = ReleaseAddressPattern().Match(status.ReleaseUrl ?? string.Empty);
		_repository = match.Success && match.Groups["version"].Value == status.Version ? match.Groups["repository"].Value : null;
	}

	/// <summary>
	/// "v1.2.3", as a link to its release.
	/// </summary>
	public string Version(string version)
	{
		return _repository == null ? "v" + version : "[v" + version + "](" + ReleaseAddress(version) + ")";
	}

	/// <summary>
	/// A line with a link to all changes between the versions, or nothing when the new version is not higher: GitHub shows an
	/// empty comparison then.
	/// </summary>
	public string ComparisonLine()
	{
		string? address = ComparisonAddress();
		return address == null ? string.Empty : "\n[Alle wijzigingen](" + address + ")";
	}

	/// <summary>
	/// A line with a link to the explanation of the updater and its scripts in the README of the new version.
	/// </summary>
	public string UpdaterReadmeLine()
	{
		return _repository == null ? string.Empty : "\n[Uitleg](" + _repository + "/blob/v" + _status.Version + "/README.md#automatic-updates)";
	}

	/// <summary>
	/// A line with a link that opens a new GitHub issue about the rollback, already filled in. The repository is public, so the
	/// issue only has the versions, the time and a known reason code. The title is the same each time the same version fails.
	/// </summary>
	/// <param name="knownReason">The reason code, or <c>null</c> when it is not a known one.</param>
	public string IssueLine(string? knownReason)
	{
		return _repository == null
			? string.Empty
			: "\n[Maak een issue aan](" + _repository + "/issues/new?title=" + Uri.EscapeDataString(IssueTitle()) + "&body=" + Uri.EscapeDataString(IssueBody(knownReason)) + ")";
	}

	private string IssueTitle()
	{
		return "Update to v" + _status.Version + " failed and was rolled back";
	}

	private string IssueBody(string? knownReason)
	{
		string? comparison = ComparisonAddress();

		return "The update to v" + _status.Version + " failed, so the previous version was restored.\n"
			+ "\n- Failed version: v" + _status.Version
			+ "\n- Restored version: v" + _status.PreviousVersion
			+ "\n- Reason code: `" + (knownReason ?? UnknownReason) + "`"
			+ (_status.TimeUtc.HasValue ? "\n- Time: " + FormatUtc(_status.TimeUtc.Value) : string.Empty)
			+ "\n- Release: " + ReleaseAddress(_status.Version)
			+ (comparison == null ? string.Empty : "\n- Comparison: " + comparison)
			+ "\n\nThe details are in the deploy log.";
	}

	private string ReleaseAddress(string version)
	{
		return _repository + "/releases/tag/v" + version;
	}

	private string? ComparisonAddress()
	{
		return _repository != null && _status.IsUpgrade() ? _repository + "/compare/v" + _status.PreviousVersion + "...v" + _status.Version : null;
	}

	/// <summary>
	/// The updater writes UTC; only a time with another offset is converted.
	/// </summary>
	private static string FormatUtc(DateTime time)
	{
		DateTime utc = time.Kind == DateTimeKind.Local ? time.ToUniversalTime() : time;
		return utc.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + " UTC";
	}

	[GeneratedRegex(@"\A(?<repository>https://github\.com/[A-Za-z0-9-]{1,39}/(?!\.{1,2}/)[A-Za-z0-9._-]{1,100})/releases/tag/v(?<version>[0-9]{1,5}\.[0-9]{1,5}\.[0-9]{1,5})\z", RegexOptions.ExplicitCapture)]
	private static partial Regex ReleaseAddressPattern();
}
