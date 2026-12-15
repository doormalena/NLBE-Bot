namespace NLBE_Bot.EventHandlers;

using DSharpPlus;
using DSharpPlus.EventArgs;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NLBE_Bot;
using NLBE_Bot.Configuration;
using NLBE_Bot.Helpers;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Jobs;
using NLBE_Bot.Models;
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

internal class BotEventHandler(ICommandEventHandler commandHandler,
								IGuildMemberEventHandler guildMemberHandler,
								IMessageEventHandler messageHandler,
								IVerifyServerNicknamesJob verifyServerNicknamesJob,
								IAnnounceWeeklyWinnerJob announceWeeklyWinnerJob,
								IPermissionCheckService permissionCheckService,
								IDiscordConnectionState connectionState,
								ILogger<BotEventHandler> logger,
								IOptions<BotOptions> options) : EventHandlerBase(options, logger), IBotEventHandlers
{
	private readonly ICommandEventHandler _commandHandler = commandHandler ?? throw new ArgumentNullException(nameof(commandHandler));
	private readonly IGuildMemberEventHandler _guildMemberHandler = guildMemberHandler ?? throw new ArgumentNullException(nameof(guildMemberHandler));
	private readonly IMessageEventHandler _messageHandler = messageHandler ?? throw new ArgumentNullException(nameof(messageHandler));
	private readonly IVerifyServerNicknamesJob _verifyServerNicknamesJob = verifyServerNicknamesJob ?? throw new ArgumentNullException(nameof(verifyServerNicknamesJob));
	private readonly IAnnounceWeeklyWinnerJob _announceWeeklyWinnerJob = announceWeeklyWinnerJob ?? throw new ArgumentNullException(nameof(announceWeeklyWinnerJob));
	private readonly IPermissionCheckService _permissionCheckService = permissionCheckService ?? throw new ArgumentNullException(nameof(permissionCheckService));
	private readonly IDiscordConnectionState _connectionState = connectionState ?? throw new ArgumentNullException(nameof(connectionState));
	private readonly ILogger<BotEventHandler> _logger = logger ?? throw new ArgumentNullException(nameof(logger));

	private int _heartBeatCounter;
	private int _catchUpRunning;

	public override void Register(IDiscordClient client, IBotState botState)
	{
		_ = client ?? throw new ArgumentNullException(nameof(client));
		_botState = botState ?? throw new ArgumentNullException(nameof(botState));

		// Commands
		ICommandsNextExtension commands = client.GetCommandsNext();
		_commandHandler.Register(commands);

		// Guild member events
		_guildMemberHandler.Register(client, botState);

		// Message events
		_messageHandler.Register(client, botState);

		// Generic events
		client.Heartbeated += OnHeartbeated;
		client.Ready += OnReady;
		client.ClientErrored += OnClientErrored;
		client.SocketClosed += OnSocketClosed;

		// Connection lifecycle, logged so outages and reconnects can be traced.
		client.SocketOpened += OnSocketOpened;
		client.SocketErrored += OnSocketErrored;
		client.Resumed += OnResumed;
		client.Zombied += OnZombied;
		client.GuildAvailable += OnGuildAvailable;
		client.GuildUnavailable += OnGuildUnavailable;
		client.GuildDownloadCompleted += OnGuildDownloadCompleted;
	}

	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	private Task OnSocketOpened(DiscordClient sender, SocketEventArgs e)
	{
		_logger.LogInformation("Gateway connection opened.");
		return Task.CompletedTask;
	}

	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	private Task OnSocketErrored(DiscordClient sender, SocketErrorEventArgs e)
	{
		HandleSocketErrored(e.Exception);
		return Task.CompletedTask;
	}

	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	private Task OnResumed(DiscordClient sender, ReadyEventArgs e)
	{
		_logger.LogInformation("Gateway session resumed after a reconnect.");
		HandleConnected(DateTimeOffset.Now);
		return Task.CompletedTask;
	}

	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	private Task OnZombied(DiscordClient sender, ZombiedEventArgs e)
	{
		_logger.LogWarning("Gateway connection zombied after {Failures} missed heartbeats; reconnecting.", e.Failures);
		return Task.CompletedTask;
	}

	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	private Task OnGuildAvailable(DiscordClient sender, GuildCreateEventArgs e)
	{
		_logger.LogInformation("Guild {GuildName} ({GuildId}) is available with {MemberCount} members.", e.Guild.Name, e.Guild.Id, e.Guild.MemberCount);
		// Not awaited: the check reads channel history and members, which would hold up the other events.
		_ = HandleGuildAvailable(new DiscordClientWrapper(sender), new DiscordGuildWrapper(e.Guild), DateTimeOffset.UtcNow);
		return Task.CompletedTask;
	}

	/// <summary>
	/// Catches up on what the bot missed while it was offline or hung, each time the server becomes available: on startup and
	/// after a reconnect that starts a new session (after a resume, Discord sends the missed events itself).
	/// </summary>
	internal async Task HandleGuildAvailable(IDiscordClient discordClient, IDiscordGuild guild, DateTimeOffset now)
	{
		if (guild.Id != _options.ServerId)
		{
			_logger.LogDebug("Catch-up of missed events skipped for guild {GuildId}: it is not the configured server.", guild.Id);
			return;
		}

		if (Interlocked.Exchange(ref _catchUpRunning, 1) == 1)
		{
			_logger.LogDebug("Catch-up of missed events skipped: the previous one is still running.");
			return;
		}

		try
		{
			// Each part logs, and catches, its own errors. Resumed registrations are not awaited: they wait days for an answer.
			await _guildMemberHandler.CatchUpRegistrations(discordClient, guild);
			await _messageHandler.CatchUpRulesAcceptances(guild);
			await _messageHandler.CatchUpUploads(guild, now);
			await _messageHandler.CatchUpTournamentSignUps(guild);
			_logger.LogInformation("Catch-up of missed events finished: registrations, rules acceptances, replay uploads and tournament sign-ups checked.");
		}
		catch (Exception ex)
		{
			// The catch-up runs in the background, so an error would otherwise go unnoticed.
			_logger.LogError(ex, "Catch-up of missed events failed; it runs again on the next start or reconnect.");
		}
		finally
		{
			Interlocked.Exchange(ref _catchUpRunning, 0);
		}
	}

	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	private Task OnGuildUnavailable(DiscordClient sender, GuildDeleteEventArgs e)
	{
		_logger.LogWarning("Guild {GuildId} is unavailable (Discord outage or the bot was removed).", e.Guild.Id);
		return Task.CompletedTask;
	}

	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	private Task OnGuildDownloadCompleted(DiscordClient sender, GuildDownloadCompletedEventArgs e)
	{
		_logger.LogInformation("Guild download completed: {GuildCount} guild(s).", e.Guilds.Count);
		HandleGuildDownloadCompleted(new DiscordClientWrapper(sender));
		return Task.CompletedTask;
	}

	internal void HandleGuildDownloadCompleted(IDiscordClient discordClient)
	{
		using IDisposable? scope = _logger.BeginInteractionScope("Startup:PermissionCheck", new InteractionContext(GuildId: _options.ServerId));

		try
		{
			if (discordClient.Guilds.TryGetValue(_options.ServerId, out IDiscordGuild? guild))
			{
				_permissionCheckService.Check(guild);
			}
		}
		catch (Exception ex)
		{
			_logger.LogError(ex, "The permission check failed.");
		}
	}

	internal void HandleSocketErrored(Exception exception)
	{
		// A socket error is always followed by SocketClosed, which decides whether it is a problem: an Error (and an alert)
		// when DSharpPlus does not reconnect, a Warning when it does. Logging the error itself as an Error would alert
		// on every connection loss that DSharpPlus recovers from.
		_logger.LogWarning(exception, "Gateway connection error; see the socket close that follows for whether DSharpPlus reconnects.");
	}

	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	private Task OnClientErrored(DiscordClient sender, ClientErrorEventArgs e)
	{
		HandleClientErrored(e.EventName, e.Exception);
		return Task.CompletedTask;
	}

	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	private Task OnHeartbeated(DiscordClient discordClient, HeartbeatEventArgs e)
	{
		return HandleHeartbeated(new DiscordClientWrapper(discordClient), e.Ping, e.Timestamp, DateTime.Now);
	}

	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	private Task OnReady(DiscordClient discordClient, ReadyEventArgs _)
	{
		HandleConnected(DateTimeOffset.Now);
		return HandleReady(new DiscordClientWrapper(discordClient));
	}

	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	private Task OnSocketClosed(DiscordClient sender, SocketCloseEventArgs e)
	{
		return HandleSocketClosed(e.CloseCode, e.CloseMessage, DateTimeOffset.Now);
	}

	internal void HandleClientErrored(string eventName, Exception exception)
	{
		_logger.LogError(exception, "An error occurred in the Discord client event: {EventName}.", eventName);
	}

	internal async Task HandleHeartbeated(IDiscordClient discordClient, int ping, DateTimeOffset timestamp, DateTime now)
	{
		_logger.LogDebug("Received heartbeat. Ping: {Ping}. Timestamp: {Timestamp}.", ping, timestamp);

		_heartBeatCounter++;

		if (_heartBeatCounter == 1) // Skip the first heartbeat, as it is triggered on startup.
		{
			_logger.LogDebug("First heartbeat skipped; jobs start from the next heartbeat.");
			return;
		}

		IDiscordGuild guild;

		try
		{
			guild = await discordClient.GetGuildAsync(_options.ServerId);
		}
		catch (Exception ex)
		{
			_logger.LogError(ex, "Could not load guild {GuildId}; jobs skipped for this heartbeat.", _options.ServerId);
			return;
		}

		await RunJobAsync("Job:VerifyServerNicknames", () => _verifyServerNicknamesJob.Execute(guild, now));
		await RunJobAsync("Job:AnnounceWeeklyWinner", () => _announceWeeklyWinnerJob.Execute(guild, now));
	}

	/// <summary>
	/// Runs a job in its own logging scope, so a failing job neither hides its context nor stops the other jobs.
	/// </summary>
	private async Task RunJobAsync(string jobName, Func<Task> job)
	{
		using IDisposable? scope = _logger.BeginInteractionScope(jobName, new InteractionContext(GuildId: _options.ServerId));

		try
		{
			await job();
		}
		catch (Exception ex)
		{
			_logger.LogError(ex, "{Job} failed.", jobName);
		}
	}

	internal async Task HandleReady(IDiscordClient discordClient)
	{
		VerifyBotUserId(discordClient);

		try
		{
			if (!discordClient.Guilds.ContainsKey(_options.ServerId))
			{
				// Leaving every other guild would remove the bot from the real server when ServerId is misconfigured.
				_logger.LogError("The configured server {ServerId} is not one of the {GuildCount} guild(s) the bot is in; no guild is left. Check NLBEBot:ServerId.", _options.ServerId, discordClient.Guilds.Count);
			}
			else
			{
				foreach (KeyValuePair<ulong, IDiscordGuild> guild in discordClient.Guilds.Where(guild => guild.Key != _options.ServerId))
				{
					_logger.LogWarning("Bot is not configured to handle guild {GuildId}. Leaving the guild.", guild.Key);
					await guild.Value.LeaveAsync();
					_logger.LogInformation("Left guild {GuildId}.", guild.Key);
				}
			}
		}
		catch (Exception ex)
		{
			_logger.LogError(ex, "An error occurred while handling the Ready event. Could not leave non-whitelisted guilds.");
		}

		_logger.LogInformation("Client (v{Version}) is ready to process events.", Constants.Version);
	}

	private void VerifyBotUserId(IDiscordClient discordClient)
	{
		ulong currentUserId = discordClient.CurrentUser?.Id ?? 0;

		if (currentUserId != _options.BotUserId)
		{
			// BotUserId decides which messages are the bot's own, e.g. the Hall of Fame, welcome and log messages.
			_logger.LogError("NLBEBot:BotUserId is {ConfiguredBotUserId}, but the bot is logged in as user {CurrentUserId}; the bot will not recognise its own messages.", _options.BotUserId, currentUserId);
		}
	}

	private const int NormalClosure = 1000;

	/// <summary>
	/// The gateway connection is up (Ready or Resumed), so alerts can be posted again.
	/// </summary>
	internal void HandleConnected(DateTimeOffset now)
	{
		_connectionState.SetConnected(now);
	}

	internal Task HandleSocketClosed(int closeCode, string closeMessage, DateTimeOffset now)
	{
		_connectionState.SetDisconnected(now);

		if (closeCode == NormalClosure)
		{
			_logger.LogInformation("Socket closed normally. Code: {CloseCode}. Reason: {CloseMessage}.", closeCode, closeMessage);
		}
		else if (IsReconnectedByDSharpPlus(closeCode))
		{
			// Discord closes the connection now and then (e.g. code 4000); DSharpPlus reconnects by itself, so nothing to act on.
			_logger.LogWarning("Socket closed unexpectedly. Code: {CloseCode}. Reason: {CloseMessage}. DSharpPlus reconnects.", closeCode, closeMessage);
		}
		else
		{
			_logger.LogError("Socket closed unexpectedly. Code: {CloseCode}. Reason: {CloseMessage}. DSharpPlus does not reconnect for this code: check the token, the gateway intents and the bot's settings in the Discord Developer Portal.", closeCode, closeMessage);
		}

		return Task.CompletedTask;
	}

	/// <summary>
	/// With AutoReconnect, DSharpPlus reconnects after any close code below 4001 or from 5000 up. Codes 4001 to 4999 (e.g. 4004,
	/// authentication failed, or 4014, disallowed intents) need someone to fix the bot's configuration.
	/// </summary>
	internal static bool IsReconnectedByDSharpPlus(int closeCode)
	{
		return closeCode < 4001 || closeCode >= 5000;
	}
}
