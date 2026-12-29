namespace NLBE_Bot.Services;

using DSharpPlus.CommandsNext;
using DSharpPlus.CommandsNext.Attributes;
using DSharpPlus.Entities;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NLBE_Bot.Commands;
using NLBE_Bot.Configuration;
using NLBE_Bot.Interfaces;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

internal class Bot(IDiscordClient discordClient,
				   IBotEventHandlers eventHandlers,
				   ILogger<Bot> logger,
				   IPublicIpAddress publicIpAddress,
				   IServiceProvider provider,
				   IBotState botState,
				   IOptions<BotOptions> options) : BackgroundService
{
	internal static readonly string[] PollCommands = ["Deputypoll"];
	internal static readonly string[] ReactionToolCommands = ["React", "RemoveReaction"];
	internal static readonly string[] TournamentCommands = ["Tournament", "Tournaments", "Tagteams", "Teams"];

	private readonly IDiscordClient _discordClient = discordClient ?? throw new ArgumentNullException(nameof(discordClient));
	private readonly IBotEventHandlers _eventHandlers = eventHandlers ?? throw new ArgumentNullException(nameof(eventHandlers));
	private readonly ILogger<Bot> _logger = logger ?? throw new ArgumentNullException(nameof(logger));
	private readonly IPublicIpAddress _publicIpAddress = publicIpAddress ?? throw new ArgumentNullException(nameof(publicIpAddress));
	private readonly IServiceProvider _provider = provider ?? throw new ArgumentNullException(nameof(provider));
	private readonly IBotState _botState = botState ?? throw new ArgumentNullException(nameof(botState));
	private readonly BotOptions _options = options?.Value ?? throw new ArgumentNullException(nameof(options));

	internal TaskCompletionSource<bool>? StartedSignal
	{
		get; set;
	}

	protected override async Task ExecuteAsync(CancellationToken stoppingToken)
	{
		_logger.LogInformation("NLBE Bot {Version} is starting.", Constants.Version);
		FeaturesOptions features = _options.Features;
		_logger.LogInformation("Features: Polls={Polls}, ReactionTools={ReactionTools}, Tournaments={Tournaments}, WeeklyEvent={WeeklyEvent}.",
			features.Polls, features.ReactionTools, features.Tournaments, features.WeeklyEvent);
		StartedSignal?.TrySetResult(true);

		string ipAddress = await _publicIpAddress.GetPublicIpAddressAsync();
		if (string.IsNullOrEmpty(ipAddress))
		{
			_logger.LogWarning("Public IP address unknown; ensure the server's public IP address is allowed to access the Wargaming application.");
		}
		else
		{
			_logger.LogInformation("Ensure the public IP address {IpAddress} is allowed to access the Wargaming application.", ipAddress);
		}

		try
		{
			CommandsNextConfiguration commandsConfig = new()
			{
				StringPrefixes = [Constants.Prefix],
				EnableDms = false,
				EnableMentionPrefix = true,
				DmHelp = false,
				EnableDefaultHelp = false,
				Services = _provider
			};

			ICommandsNextExtension commands = _discordClient.UseCommandsNext(commandsConfig);
			RegisterCommands(commands);
			_eventHandlers.Register(_discordClient, _botState);

			DiscordActivity activity = new(Constants.Prefix, ActivityType.ListeningTo);
			await _discordClient.ConnectAsync(activity, UserStatus.Online);

			await Task.Delay(-1, stoppingToken);
		}
		catch (OperationCanceledException ex)
		{
			// The Information line "NLBE Bot is stopped." follows below.
			_logger.LogDebug(ex, "NLBE Bot was cancelled gracefully.");
		}
		catch (Exception ex)
		{
			_logger.LogCritical(ex, "NLBE Bot experienced an unrecoverable exception; the bot is offline and the host stops.");
			// Stops the host (after disconnecting below), so the Windows service recovery can restart it.
			throw new InvalidOperationException("NLBE Bot stopped after an unrecoverable exception while connecting to or running on Discord.", ex);
		}
		finally
		{
			try
			{
				await _discordClient.DisconnectAsync();
			}
			catch (Exception ex)
			{
				_logger.LogError(ex, "An error occurred while disconnecting the Discord client gracefully.");
			}

			try
			{
				// Presence updates save the state at most every few minutes; this saves the rest.
				await _botState.SaveAsync();
			}
			catch (Exception ex)
			{
				_logger.LogError(ex, "The bot state could not be saved while stopping.");
			}

			_logger.LogInformation("NLBE Bot is stopped.");
		}
	}

	/// <summary>
	/// Registers the commands of the enabled features. <c>nlbe help</c> lists the commands in the order of registration.
	/// </summary>
	private void RegisterCommands(ICommandsNextExtension commands)
	{
		FeaturesOptions features = _options.Features;
		commands.RegisterCommands<BotCommands>();
		string[] unregistered =
		[
			.. features.Polls ? [] : PollCommands,
			.. features.ReactionTools ? [] : ReactionToolCommands,
			.. features.Tournaments ? [] : TournamentCommands,
		];

		if (unregistered.Length > 0)
		{
			commands.UnregisterCommands(unregistered);
		}

		string[] disabledCommands = [.. unregistered, .. RegisterFeature<WeeklyEventCommands>(commands, features.WeeklyEvent)];

		if (disabledCommands.Length > 0)
		{
			_logger.LogInformation("Disabled commands: {Commands}.", string.Join(", ", disabledCommands));
		}
	}

	/// <returns>The names of the commands that are not registered, because the feature is disabled.</returns>
	private static IEnumerable<string> RegisterFeature<T>(ICommandsNextExtension commands, bool enabled) where T : BotCommandModule
	{
		if (enabled)
		{
			commands.RegisterCommands<T>();
			return [];
		}

		return typeof(T).GetMethods().Select(method => method.GetCustomAttribute<CommandAttribute>()?.Name).OfType<string>();
	}
}
