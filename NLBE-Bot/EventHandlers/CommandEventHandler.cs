namespace NLBE_Bot.EventHandlers;

using DSharpPlus.CommandsNext;
using DSharpPlus.CommandsNext.Attributes;
using DSharpPlus.CommandsNext.Exceptions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NLBE_Bot;
using NLBE_Bot.Commands;
using NLBE_Bot.Configuration;
using NLBE_Bot.Helpers;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Models;
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading.Tasks;

internal class CommandEventHandler(ILogger<CommandEventHandler> logger,
								   IDiscordMessageUtils discordMessageUtils,
								   IMessageService messageService,
								   IOptions<BotOptions> options) : ICommandEventHandler
{
	private readonly ILogger<CommandEventHandler> _logger = logger ?? throw new ArgumentNullException(nameof(logger));
	private readonly IDiscordMessageUtils _discordMessageUtils = discordMessageUtils ?? throw new ArgumentNullException(nameof(discordMessageUtils));
	private readonly IMessageService _messageService = messageService ?? throw new ArgumentNullException(nameof(messageService));
	private readonly BotOptions _options = options?.Value ?? throw new ArgumentNullException(nameof(options));

	public void Register(ICommandsNextExtension commands)
	{
		commands.CommandErrored += OnCommandErrored;
		commands.CommandExecuted += OnCommandExecuted;
	}

	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	private Task OnCommandErrored(CommandsNextExtension sender, CommandErrorEventArgs e)
	{
		CommandContextWrapper contextInfo = new(e.Context);
		IDiscordCommand? commandInfo = e.Command != null ? new DiscordCommandWrapper(e.Command) : null;
		return HandleCommandError(contextInfo, commandInfo, e.Exception);
	}

	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	private Task OnCommandExecuted(CommandsNextExtension sender, CommandExecutionEventArgs e)
	{
		IDiscordCommand? commandInfo = e.Command != null ? new DiscordCommandWrapper(e.Command) : null;
		return HandleCommandExecuted(commandInfo);
	}

	internal async Task HandleCommandError(IDiscordCommandContext context, IDiscordCommand? command, Exception exception)
	{
		using IDisposable? scope = _logger.BeginInteractionScope("Command", new InteractionContext(context.GuildId, context.Channel?.Id, context.User?.Id, context.User?.Username, context.Message?.Id), command?.Name);

		if (context.GuildId != _options.ServerId)
		{
			_logger.LogDebug("Command error ignored: guild {GuildId} is not the configured server.", context.GuildId);
			return;
		}

		if (exception is ChecksFailedException { FailedChecks.Count: > 0 } checksFailed)
		{
			await HandleFailedChecksAsync(context, command, checksFailed.FailedChecks);
			return;
		}

		if (exception.Message.Contains("unauthorized", StringComparison.CurrentCultureIgnoreCase))
		{
			_logger.LogError(exception, "Command {CommandName} failed: the bot is not authorized to perform an action.", command?.Name);
			await _messageService.SayBotNotAuthorized(context.Channel!);
		}
		else if (command != null)
		{
			if (IsUserError(exception))
			{
				// Missing or invalid arguments, or failed checks: a mistake by the user, not by the bot.
				_logger.LogInformation("Command {CommandName} not executed: {Reason} Message: {Content}", command.Name, exception.Message, context.Message?.Content);
			}
			else
			{
				_logger.LogError(exception, "Error with command {CommandName}.", command.Name);
			}

			await MarkCommandAsFailedAsync(context, command);
		}
		else
		{
			// CommandsNext reports unknown commands and invalid arguments here, without a command.
			_logger.LogInformation("Command not executed: {Reason} Message: {Content}", exception.Message, context.Message?.Content);
		}
	}

	/// <summary>
	/// CommandsNext raises a plain <see cref="ArgumentException"/> when the arguments are missing or cannot be converted
	/// (e.g. "Could not find a suitable overload for the command.") and a <see cref="ChecksFailedException"/> when a check fails.
	/// </summary>
	private static bool IsUserError(Exception exception)
	{
		return exception.GetType() == typeof(ArgumentException) || exception is ChecksFailedException;
	}

	/// <summary>
	/// A command that the checks in NLBE_Bot.Commands did not allow: ignored quietly while commands are ignored, and
	/// answered with a "not allowed" message when the member lacks a required role.
	/// </summary>
	private async Task HandleFailedChecksAsync(IDiscordCommandContext context, IDiscordCommand? command, IReadOnlyList<CheckBaseAttribute> failedChecks)
	{
		if (failedChecks.Any(check => check is RequireCommandsEnabledAttribute))
		{
			_logger.LogInformation("Command {CommandName} ignored: commands are disabled (nlbe ignore commands).", command?.Name);
			await ReactCommandsIgnoredAsync(context, command);
		}
		else if (failedChecks.Any(check => check is RequireBotRolesAttribute))
		{
			_logger.LogInformation("Command {CommandName} denied: {Username} does not have a required role.", command?.Name, context.User?.Username);
			await _messageService.SayTheUserIsNotAllowed(context.Channel);
		}
		else
		{
			_logger.LogInformation("Command {CommandName} not executed: check(s) {Checks} failed.", command?.Name, string.Join(", ", failedChecks.Select(check => check.GetType().Name)));
		}
	}

	/// <summary>
	/// Shows with one reaction, instead of an answer that would spam the channel, that the bot is alive but ignores commands.
	/// </summary>
	private async Task ReactCommandsIgnoredAsync(IDiscordCommandContext context, IDiscordCommand? command)
	{
		try
		{
			IDiscordEmoji? emoji = _discordMessageUtils.GetDiscordEmoji(Constants.COMMANDS_IGNORED_REACTION);

			if (context.Message == null || emoji == null)
			{
				_logger.LogDebug("No reaction added to the ignored command {CommandName}: no message or emoji.", command?.Name);
				return;
			}

			await context.Message.CreateReactionAsync(emoji);
		}
		catch (Exception ex)
		{
			_logger.LogWarning(ex, "Could not react to the ignored command {CommandName} on message {MessageId}.", command?.Name, context.Message?.Id);
		}
	}

	private async Task MarkCommandAsFailedAsync(IDiscordCommandContext context, IDiscordCommand command)
	{
		try
		{
			IDiscordEmoji inProgressEmoji = _discordMessageUtils.GetDiscordEmoji(Constants.IN_PROGRESS_REACTION)!;
			IDiscordEmoji errorEmoji = _discordMessageUtils.GetDiscordEmoji(Constants.ERROR_REACTION)!;

			await context.DeleteInProgressReactionAsync(inProgressEmoji);
			await context.AddErrorReactionAsync(errorEmoji);
		}
		catch (Exception ex)
		{
			_logger.LogWarning(ex, "Could not mark command {CommandName} as failed on message {MessageId}.", command.Name, context.Message?.Id);
		}
	}

	internal Task HandleCommandExecuted(IDiscordCommand? command)
	{
		// Also raised for commands that were ignored or denied; BotCommands logs the actual outcome.
		_logger.LogDebug("Command executed: {CommandName}", command?.Name);
		return Task.CompletedTask;
	}
}
