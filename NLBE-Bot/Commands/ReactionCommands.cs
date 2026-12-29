namespace NLBE_Bot.Commands;

using DSharpPlus.CommandsNext;
using DSharpPlus.CommandsNext.Attributes;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NLBE_Bot.Configuration;
using NLBE_Bot.Helpers;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Models;
using NLBE_Bot.Services;
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading.Tasks;

/// <summary>
/// The commands that add and remove reactions of the bot, registered when <see cref="FeaturesOptions.ReactionTools"/> is on.
/// </summary>
[RequireConfiguredServer]
[RequireCommandsEnabled]
internal class ReactionCommands(ILogger<ReactionCommands> logger,
								IOptions<BotOptions> options,
								IDiscordMessageUtils discordMessageUtils,
								BotServices services) : BotCommandModule(logger, services.Messages)
{
	private readonly ILogger<ReactionCommands> _logger = logger ?? throw new ArgumentNullException(nameof(logger));
	private readonly BotOptions _options = options?.Value ?? throw new ArgumentNullException(nameof(options));
	private readonly IDiscordMessageUtils _discordMessageUtils = discordMessageUtils ?? throw new ArgumentNullException(nameof(discordMessageUtils));
	private readonly IMessageService _messageService = services?.Messages ?? throw new ArgumentNullException(nameof(services));

	[Command("React")]
	[RequireBotRoles(BotRole.DiscordAdmin, BotRole.Deputy, BotRole.Administrator, BotRole.TournamentDirectors)]
	[Aliases("reageer")]
	[Description("Geeft een reactie op het gegeven bericht in het gegeven kanaal met de gegeven emoji." +
		"Bijvoorbeeld:`" + Constants.Prefix + "reageer toernooi-aanmelden 1 :two:`--> zorgt ervoor dat de bot in toernooi-aanmelden bij het meest recente bericht de emoji :two: zet\n`" + Constants.Prefix + "reageer polls 4 :tada:` --> zorgt ervoor dat de bot in polls bij het 4de meest recente bericht de emoji :tada: zet")]
	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	public Task Respond(CommandContext ctx, string naam_van_kanaal, int hoeveelste_bericht, string emoji)
	{
		return HandleRespond(new CommandContextWrapper(ctx), naam_van_kanaal, hoeveelste_bericht, emoji);
	}

	internal async Task HandleRespond(IDiscordCommandContext ctx, string naam_van_kanaal, int hoeveelste_bericht, string emoji)
	{
		await RunCommandAsync(ctx, async caller =>
		{
			// Confirm command start
			await _messageService.ConfirmCommandExecuting(ctx.Message);

			if (hoeveelste_bericht < 1)
			{
				_logger.LogInformation("Reaction not added: {MessageNumber} is not a valid message number.", hoeveelste_bericht);
				await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**Dat getal is te klein, het moet groter dan 0 zijn!**", MessageSeverity.Warning);
				await _messageService.ConfirmCommandFailed(ctx.Message);
				return;
			}

			List<IDiscordChannel> channels = [.. ctx.Guild.Channels.Values.Where(channel => channel.Name.Equals(naam_van_kanaal))];

			if (channels.Count == 0)
			{
				_logger.LogInformation("Reaction not added: channel {ChannelName} not found.", naam_van_kanaal);
				await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**Kanaal(" + naam_van_kanaal + ") kon niet gevonden worden.**", MessageSeverity.Warning);
				await _messageService.ConfirmCommandFailed(ctx.Message);
				return;
			}

			bool messageFound = false;

			foreach (IDiscordChannel channel in channels)
			{
				IReadOnlyList<IDiscordMessage> xMessages = await channel.GetMessagesAsync(hoeveelste_bericht);

				if (xMessages.Count < hoeveelste_bericht)
				{
					_logger.LogInformation("Reaction not added: {ChannelName} has only {MessageCount} message(s), message {MessageNumber} requested.", naam_van_kanaal, xMessages.Count, hoeveelste_bericht);
					continue;
				}

				messageFound = true;
				await AddReactionToMessage(ctx, caller, xMessages[hoeveelste_bericht - 1], emoji, hoeveelste_bericht, naam_van_kanaal);
			}

			if (!messageFound)
			{
				await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**Bericht(" + hoeveelste_bericht + ") bestaat niet in kanaal(" + naam_van_kanaal + ").**", MessageSeverity.Warning);
				await _messageService.ConfirmCommandFailed(ctx.Message);
				return;
			}

			await _messageService.ConfirmCommandExecuted(ctx.Message);
		});
	}

	private async Task AddReactionToMessage(IDiscordCommandContext ctx, IDiscordMember caller, IDiscordMessage message, string emoji, int messageNumber, string channelName)
	{
		IDiscordEmoji? theEmoji = _discordMessageUtils.GetDiscordEmoji(emoji);

		if (theEmoji == null)
		{
			_logger.LogInformation("Reaction not added: {Emoji} is not an emoji.", emoji);
			await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name,
				$"**De emoji({emoji}) geen bestaande emoji!**", MessageSeverity.Warning);
			return;
		}

		try
		{
			await message.CreateReactionAsync(theEmoji);
			_logger.LogInformation("Added reaction {Emoji} to message {MessageNumber} in {ChannelName}.", emoji, messageNumber, channelName);
			await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name,
				$"**Reactie({emoji}) van bericht({messageNumber}) in kanaal({channelName}) is toegevoegd!**", MessageSeverity.Information);
		}
		catch (Exception ex)
		{
			await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name,
				$"**Kon geen reactie({emoji}) toevoegen bij bericht({messageNumber}) in kanaal({channelName})!**", MessageSeverity.Error);
			_logger.LogWarning(ex,
				"Could not add reaction {Emoji} to message {MessageNumber} in {ChannelName}.",
				emoji, messageNumber, channelName);
		}
	}

	[Command("RemoveReaction")]
	[RequireBotRoles(BotRole.DiscordAdmin, BotRole.Deputy, BotRole.Administrator, BotRole.TournamentDirectors)]
	[Aliases("verwijderreactie")]
	[Description("Verwijdert een reactie van het gegeven bericht in het gegeven kanaal met de gegeven emoji." +
		"Bijvoorbeeld:`" + Constants.Prefix + "verwijderreactie toernooi-aanmelden 1 :two:`--> zorgt ervoor dat de bot in toernooi-aanmelden bij het meest recente bericht de emoji :two: verwijdert\n`" + Constants.Prefix + "verwijderreactie polls 4 :tada:` --> zorgt ervoor dat de bot in polls bij het 4de meest recente bericht de emoji :tada: verwijdert")]
	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	public Task RemoveResponse(CommandContext ctx, string naam_van_kanaal, string hoeveelste_bericht, string emoji)
	{
		return HandleRemoveResponse(new CommandContextWrapper(ctx), naam_van_kanaal, hoeveelste_bericht, emoji);
	}

	internal async Task HandleRemoveResponse(IDiscordCommandContext ctx, string naam_van_kanaal, string hoeveelste_bericht, string emoji)
	{
		await RunCommandAsync(ctx, async caller =>
		{
			IDiscordChannel? tournamentLogChannel = ctx.Guild.GetChannel(_options.ChannelIds.TournamentLog);

			if (tournamentLogChannel == null)
			{
				_logger.LogWarning("Reaction not removed: the tournament log channel ({ChannelId}) was not found.", _options.ChannelIds.TournamentLog);
				await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**Het toernooi-logkanaal kon niet gevonden worden, dus de reactie is niet verwijderd.**", MessageSeverity.Warning);
				return;
			}

			await _messageService.ConfirmCommandExecuting(ctx.Message);
			bool isNumber = int.TryParse(hoeveelste_bericht, out int hoeveelste);

			if (isNumber && hoeveelste > 0)
			{
				IDiscordChannel? channel = ctx.Guild.Channels.Values.FirstOrDefault(candidate => candidate.Name.Equals(naam_van_kanaal));

				if (channel != null)
				{
					await RemoveReactionFromMessage(ctx, caller, tournamentLogChannel, channel, emoji, hoeveelste - 1);
				}
				else
				{
					_logger.LogInformation("Reaction not removed: channel {ChannelName} not found.", naam_van_kanaal);
					await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**Kanaal kon niet gevonden worden.**", MessageSeverity.Warning);
				}
			}
			else
			{
				_logger.LogInformation("Reaction not removed: {MessageNumber} is not a valid message number.", hoeveelste_bericht);
				await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, isNumber ? "**Dat getal is te klein, het moet groter dan 0 zijn!**" : "**Dat getal is geen bruikbaar getal!**", MessageSeverity.Warning);
			}

			await _messageService.ConfirmCommandExecuted(ctx.Message);
		});
	}

	/// <summary>
	/// Removes all reactions with the emoji from a message (<paramref name="index"/> is 0 for the most recent one). In the tournament
	/// sign-up channel the matching entries of the log are removed as well, to keep the teams command up-to-date.
	/// </summary>
	private async Task RemoveReactionFromMessage(IDiscordCommandContext ctx, IDiscordMember caller, IDiscordChannel tournamentLogChannel, IDiscordChannel channel, string emoji, int index)
	{
		IReadOnlyList<IDiscordMessage> messages = await channel.GetMessagesAsync(index + 1);
		IReadOnlyList<IDiscordUser> userReactionsFromTheEmoji = [];
		IDiscordEmoji? theEmoji = _discordMessageUtils.GetDiscordEmoji(emoji);

		if (theEmoji == null)
		{
			_logger.LogInformation("Reaction not removed: {Emoji} is not an emoji.", emoji);
			await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**Het gegeven emoji is geen bestaande emoji!**", MessageSeverity.Warning);
			return;
		}

		try
		{
			userReactionsFromTheEmoji = await messages[index].GetReactionsAsync(theEmoji);
			await messages[index].DeleteReactionsEmojiAsync(theEmoji);
			_logger.LogInformation("Removed reaction {Emoji} ({ReactionCount} user(s)) from message {MessageNumber} in {ChannelName}.", emoji, userReactionsFromTheEmoji.Count, index + 1, channel.Name);
			await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**Reactie(" + emoji + ") van bericht(" + (index + 1) + ") in kanaal(" + channel.Name + ") is verwijderd!**", MessageSeverity.Information);
		}
		catch (Exception ex)
		{
			await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**Kon reactie(" + emoji + ") van bericht(" + (index + 1) + ") in kanaal(" + channel.Name + ") niet verwijderen!**", MessageSeverity.Error);
			_logger.LogWarning(ex, "Could not remove reaction {Emoji} from message {MessageNumber} in {ChannelName}.", emoji, index + 1, channel.Name);
		}

		if (channel.Id == _options.ChannelIds.TournamentSignUp)
		{
			await UpdateTournamentLog(ctx, caller, tournamentLogChannel, channel, theEmoji, userReactionsFromTheEmoji, index);
		}
	}

	private async Task UpdateTournamentLog(IDiscordCommandContext ctx, IDiscordMember caller, IDiscordChannel tournamentLogChannel, IDiscordChannel channel, IDiscordEmoji theEmoji, IReadOnlyList<IDiscordUser> removedReactions, int index)
	{
		IReadOnlyList<IDiscordMessage> messages = [];

		try
		{
			messages = await channel.GetMessagesAsync(index + 1);
		}
		catch (Exception ex)
		{
			_logger.LogWarning(ex, "Could not load the messages of {ChannelName} to update the tournament log.", channel.Name);
		}

		if (messages.Count != index + 1)
		{
			_logger.LogInformation("Tournament log not updated: message {MessageNumber} not found in {ChannelName}.", index + 1, channel.Name);
			return;
		}

		IDiscordMessage? theMessage = messages[index];

		if (theMessage == null)
		{
			await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**Het bericht kon niet gevonden worden!**", MessageSeverity.Warning);
		}
		else if (theMessage.Author.Id.Equals(_options.BotUserId))
		{
			await RemoveTournamentLogEntries(ctx, caller, tournamentLogChannel, theMessage, theEmoji, removedReactions);
		}
	}

	/// <summary>
	/// Removes the log entries of the teams that were signed up with the removed reactions, from the log of the day of the message.
	/// </summary>
	private async Task RemoveTournamentLogEntries(IDiscordCommandContext ctx, IDiscordMember caller, IDiscordChannel tournamentLogChannel, IDiscordMessage theMessage, IDiscordEmoji theEmoji, IReadOnlyList<IDiscordUser> removedReactions)
	{
		IReadOnlyList<IDiscordMessage> logMessages = await tournamentLogChannel.GetMessagesAsync(100);
		Dictionary<DateTime, List<IDiscordMessage>> sortedMessages = _discordMessageUtils.SortMessages(logMessages);
		// The log dates are written in local time, so compare in local time too.
		string messageDate = theMessage.Timestamp.LocalDateTime.ConvertToDate();
		List<IDiscordMessage>? logOfTheDay = sortedMessages.Where(sorted => sorted.Key.ConvertToDate().Equals(messageDate)).Select(sorted => sorted.Value).FirstOrDefault();

		if (logOfTheDay == null)
		{
			return;
		}

		logOfTheDay.Sort((x, y) => x.Inner.Timestamp.CompareTo(y.Inner.Timestamp));
		List<IDiscordMessage> messagesToDelete = await FindTeamLogEntries(ctx.Guild, logOfTheDay, removedReactions, theEmoji);

		foreach (IDiscordMessage toDeleteMessage in messagesToDelete)
		{
			await toDeleteMessage.DeleteAsync();
		}

		_logger.LogInformation("Removed {Count} matching tournament log entries.", messagesToDelete.Count);

		if (messagesToDelete.Count > 0)
		{
			await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**In de log werden er ook aanpassingen gedaan om het teams commando up-to-date te houden.**", MessageSeverity.Information);
		}
	}

	private async Task<List<IDiscordMessage>> FindTeamLogEntries(IDiscordGuild guild, List<IDiscordMessage> logMessages, IReadOnlyList<IDiscordUser> users, IDiscordEmoji emoji)
	{
		List<IDiscordMessage> found = [];

		foreach (IDiscordMessage logMessage in logMessages)
		{
			string[] splitted = logMessage.Content.Split(Constants.LOG_SPLIT_CHAR);

			if (!splitted[1].ToLower().Equals("teams"))
			{
				continue;
			}

			//splitted[2] = naam speler
			foreach (IDiscordUser user in users)
			{
				IDiscordMember? member = await guild.GetMemberAsync(user.Id);

				if (member != null && member.DisplayName.Equals(splitted[2]) && _discordMessageUtils.GetEmojiAsString(emoji.ToString()).Equals(_discordMessageUtils.GetEmojiAsString(splitted[3])))
				{
					found.Add(logMessage);
				}
			}
		}

		return found;
	}
}
