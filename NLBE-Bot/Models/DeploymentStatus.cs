namespace NLBE_Bot.Models;

using System;
using System.Text.Json.Serialization;

/// <summary>
/// What happened at the last deployment, as written by the updater to <c>deploy-status.json</c> in the content root.
/// The bot only reads this file; it never writes it.
/// </summary>
internal sealed class DeploymentStatus
{
	public const string Updated = "updated";
	public const string RolledBack = "rolled-back";
	public const string Refused = "refused";

	/// <summary>
	/// A new ID per outcome; the bot reports each ID once.
	/// </summary>
	[JsonPropertyName("id")]
	public string Id
	{
		get; set;
	} = string.Empty;

	/// <summary>
	/// <see cref="Updated"/>, <see cref="RolledBack"/> or <see cref="Refused"/>.
	/// </summary>
	[JsonPropertyName("outcome")]
	public string Outcome
	{
		get; set;
	} = string.Empty;

	/// <summary>
	/// The version that was running before the deployment (MajorMinorPatch, without "v").
	/// </summary>
	[JsonPropertyName("previousVersion")]
	public string PreviousVersion
	{
		get; set;
	} = string.Empty;

	/// <summary>
	/// The release that was installed or attempted (MajorMinorPatch, without "v").
	/// </summary>
	[JsonPropertyName("version")]
	public string Version
	{
		get; set;
	} = string.Empty;

	[JsonPropertyName("timeUtc")]
	public DateTime? TimeUtc
	{
		get; set;
	}

	/// <summary>
	/// <c>null</c> for <see cref="Updated"/>; otherwise a reason code such as <c>not-ready</c>. Unknown codes are shown generically.
	/// </summary>
	[JsonPropertyName("reason")]
	public string? Reason
	{
		get; set;
	}

	[JsonPropertyName("releaseUrl")]
	public string? ReleaseUrl
	{
		get; set;
	}
}
