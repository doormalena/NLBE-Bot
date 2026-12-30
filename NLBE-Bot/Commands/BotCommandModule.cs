namespace NLBE_Bot.Commands;

using DSharpPlus.CommandsNext;
using Microsoft.Extensions.Logging;
using NLBE_Bot.Helpers;
using NLBE_Bot.Interfaces;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

/// <summary>
/// The base of every command class. A command class holds the commands of one feature and needs its own
/// <see cref="RequireConfiguredServerAttribute"/> and <see cref="RequireCommandsEnabledAttribute"/>, because it does not inherit them.
/// </summary>
internal abstract class BotCommandModule(ILogger logger, IMessageService messageService) : BaseCommandModule
{
	private readonly ILogger _logger = logger ?? throw new ArgumentNullException(nameof(logger));
	private readonly IMessageService _messageService = messageService ?? throw new ArgumentNullException(nameof(messageService));

	/// <summary>
	/// Runs the command inside a logging scope (command, user, channel, correlation ID) and logs its start and end.
	/// Whether it may run at all (configured server, commands not ignored, required roles) is checked by CommandsNext
	/// before, through the check attributes in CommandChecks.cs; a failed check is handled by <see cref="EventHandlers.CommandEventHandler"/>.
	/// Errors are not caught here: CommandsNext reports them to <see cref="EventHandlers.CommandEventHandler"/>.
	/// The action gets the member who ran the command.
	/// </summary>
	protected async Task RunCommandAsync(IDiscordCommandContext ctx, Func<IDiscordMember, Task> action)
	{
		string? commandName = ctx.Command?.Name;
		using IDisposable? scope = _logger.BeginInteractionScope("Command", new InteractionContext(ctx.Guild.Id, ctx.Channel.Id, ctx.Member?.Id, ctx.Member?.Username, ctx.Message.Id), commandName);

		if (ctx.Member is not IDiscordMember member)
		{
			// Private messages are disabled in CommandsNext, and the role checks need a member; this should not happen.
			_logger.LogWarning("Command {CommandName} not run: it was not sent by a member of the server.", commandName);
			return;
		}

		_logger.LogInformation("Command {CommandName} started by {Username} in {ChannelName}: {Content}", commandName, member.Username, ctx.Channel.Name, ctx.Message.Content);
		long started = System.Diagnostics.Stopwatch.GetTimestamp();

		await action(member);

		_logger.LogInformation("Command {CommandName} finished in {ElapsedMs:F0} ms.", commandName, System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds);
	}

	/// <summary>
	/// Ends the command message with the completed reaction, or with the failed reaction when the command did not do what was asked
	/// (not found, invalid input, missing channel, failed post).
	/// </summary>
	protected Task ConfirmOutcome(IDiscordCommandContext ctx, bool succeeded)
	{
		return succeeded ? _messageService.ConfirmCommandExecuted(ctx.Message) : _messageService.ConfirmCommandFailed(ctx.Message);
	}

	/// <summary>
	/// Splits the arguments of a command into the option (such as <c>-i</c>, empty without one) and the text after it.
	/// </summary>
	protected static List<string> GetSearchTermAndCondition(params string[] parameter)
	{
		if (parameter.Length == 0)
		{
			return [string.Empty, string.Empty];
		}

		if (parameter.Length == 1)
		{
			return [string.Empty, parameter[0]];
		}

		// -s --> duid discordmembers aan met ``
		bool hasOption = parameter[0].StartsWith('-');
		string searchTerm = hasOption ? parameter[0] : string.Empty;
		StringBuilder sb = new();

		foreach (string word in hasOption ? parameter.Skip(1) : parameter)
		{
			if (sb.Length > 0)
			{
				sb.Append(' ');
			}

			sb.Append(word);
		}

		return [searchTerm, sb.ToString()];
	}
}
