namespace NLBE_Bot.Configuration;

using Microsoft.Extensions.Logging;

/// <summary>
/// Settings for the alerts the bot posts in Discord when something goes wrong (section <c>NLBEBot:Alerts</c>).
/// They are read while the bot runs, so alerts can be switched off or made stricter without a restart.
/// </summary>
internal class AlertsOptions
{
	public const string SectionName = "NLBEBot:Alerts";

	/// <summary>
	/// Whether log entries at or above <see cref="MinimumLevel"/> are posted in Discord.
	/// </summary>
	public bool Enabled
	{
		get; set;
	} = true;

	/// <summary>
	/// The lowest log level that is posted. Warnings are frequent (e.g. members who cannot be renamed), so the default is Error.
	/// </summary>
	public LogLevel MinimumLevel
	{
		get; set;
	} = LogLevel.Error;

	/// <summary>
	/// The channel the alerts are posted in. When 0, the Bot Notifications channel is used.
	/// </summary>
	public ulong ChannelId
	{
		get; set;
	}

	/// <summary>
	/// The most alerts posted per minute; further alerts are counted and reported in a summary.
	/// </summary>
	public int MaxAlertsPerMinute
	{
		get; set;
	} = 5;

	/// <summary>
	/// How long an alert with the same source and message is not posted again.
	/// </summary>
	public int DuplicateWindowInMinutes
	{
		get; set;
	} = 15;

	/// <summary>
	/// How long a connection loss must last to be reported in Discord when it raised no alerts, so short drops stay quiet.
	/// Alerts raised during a connection loss are always posted after the reconnect.
	/// </summary>
	public int OutageThresholdInSeconds
	{
		get; set;
	} = 60;
}
