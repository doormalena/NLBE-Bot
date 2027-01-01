namespace NLBE_Bot.EventHandlers;

using DSharpPlus;
using DSharpPlus.EventArgs;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NLBE_Bot.Configuration;
using NLBE_Bot.Helpers;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Models;
using NLBE_Bot.Services;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using WorldOfTanksBlitzApi.Interfaces;
using WorldOfTanksBlitzApi.Models;

internal class MessageEventHandler(IOptions<BotOptions> options,
								   ILogger<MessageEventHandler> logger,
								   BotServices services,
								   IVehiclesRepository vehiclesRepository,
								   IDiscordMessageUtils discordMessageUtils,
								   IReplayService replayService,
								   IClanRoleRequestService clanRoleRequestService) : EventHandlerBase(options, logger), IMessageEventHandler
{
	private readonly IVehiclesRepository _vehiclesRepository = vehiclesRepository ?? throw new ArgumentNullException(nameof(vehiclesRepository));
	private readonly IUserService _userService = services?.Users ?? throw new ArgumentNullException(nameof(services));
	private readonly IDiscordMessageUtils _discordMessageUtils = discordMessageUtils ?? throw new ArgumentNullException(nameof(discordMessageUtils));
	private readonly IWeeklyEventService _weeklyEventService = services.WeeklyEvents;
	private readonly IReplayService _replayService = replayService ?? throw new ArgumentNullException(nameof(replayService));
	private readonly IClanRoleRequestService _clanRoleRequestService = clanRoleRequestService ?? throw new ArgumentNullException(nameof(clanRoleRequestService));
	private readonly ITournamentService _tournamentService = services.Tournaments;
	private readonly IHallOfFameService _hallOfFameService = services.HallOfFame;
	private readonly IMessageService _messageService = services.Messages;
	/// <summary>
	/// The reaction on the rules message that accepts the rules.
	/// </summary>
	private const string RulesReadEmoji = ":ok:";
	private const int RulesMessageHistoryLimit = 100;
	private const int DirectMessageHistoryLimit = 100;

	/// <summary>
	/// The reactions the bot leaves on a replay it is done with, whether as a result or for the Hall of Fame.
	/// </summary>
	private static readonly string[] HandledReplayReactions = [Constants.ACTION_COMPLETED_REACTION, Constants.ERROR_REACTION, Constants.RETRY_REACTION, ":thumbsup:", ":thumbsdown:"];

	// The messages whose replay is being read, so a catch-up after a reconnect does not read it a second time.
	private readonly ConcurrentDictionary<ulong, byte> _replaysInProgress = new();

	private readonly ILogger<MessageEventHandler> _logger = logger ?? throw new ArgumentNullException(nameof(logger));

	public override void Register(IDiscordClient client, IBotState botState)
	{
		_botState = botState ?? throw new ArgumentNullException(nameof(botState));

		client.MessageCreated += OnMessageCreated;
		client.MessageDeleted += OnMessageDeleted;
		client.MessageReactionAdded += OnMessageReactionAdded;
		client.MessageReactionRemoved += OnMessageReactionRemoved;
	}

	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	private Task OnMessageCreated(DiscordClient sender, MessageCreateEventArgs e)
	{
		if (e.Guild == null)
		{
			// A direct message has no guild; wrapping it would throw.
			return HandleDirectMessage(new DiscordClientWrapper(sender), new DiscordChannelWrapper(e.Channel),
									   new DiscordMessageWrapper(e.Message), new DiscordUserWrapper(e.Author));
		}

		return HandleMessageCreated(new DiscordGuildWrapper(e.Guild), new DiscordChannelWrapper(e.Channel),
									new DiscordMessageWrapper(e.Message), new DiscordUserWrapper(e.Author));
	}

	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	private Task OnMessageDeleted(DiscordClient sender, MessageDeleteEventArgs e)
	{
		return HandleMessageDeleted(new DiscordMessageWrapper(e.Message), new DiscordGuildWrapper(e.Guild), new DiscordChannelWrapper(e.Channel));
	}

	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	private async Task OnMessageReactionAdded(DiscordClient sender, MessageReactionAddEventArgs e)
	{
		await HandleMessageReactionAdded(new DiscordMessageWrapper(e.Message), new DiscordGuildWrapper(e.Guild), new DiscordChannelWrapper(e.Channel),
										 new DiscordUserWrapper(e.User), new DiscordEmojiWrapper(e.Emoji));
	}

	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	private Task OnMessageReactionRemoved(DiscordClient sender, MessageReactionRemoveEventArgs e)
	{
		return HandleMessageReactionRemoved(new DiscordMessageWrapper(e.Message), new DiscordGuildWrapper(e.Guild), new DiscordChannelWrapper(e.Channel),
											new DiscordUserWrapper(e.User), new DiscordEmojiWrapper(e.Emoji));
	}

	internal async Task HandleMessageCreated(IDiscordGuild guild, IDiscordChannel channel, IDiscordMessage message, IDiscordUser author)
	{
		await ExecuteIfAllowedAsync("MessageCreated", guild, async () =>
		{
			if (Guard.ReturnIfNull(guild.GetChannel(_options.ChannelIds.MasteryReplays), _logger, "Mastery Replays channel", out IDiscordChannel masteryChannel) ||
				Guard.ReturnIfNull(guild.GetChannel(_options.ChannelIds.ReplayResults), _logger, "Replay Results channel", out IDiscordChannel replayChannel))
			{
				return;
			}

			if (!author.IsBot)
			{
				await ProcessSubmittedReplay(guild, channel, message, author, masteryChannel, replayChannel);
			}
		}, channelId: channel.Id, userId: author.Id, username: author.Username, messageId: message.Id);
	}

	/// <summary>
	/// Handles a direct message to the bot. Direct messages have no guild, so the configured server is loaded to
	/// apply the same checks as for server events. Only the weekly event winner's tank choice is handled.
	/// </summary>
	internal async Task HandleDirectMessage(IDiscordClient client, IDiscordChannel channel, IDiscordMessage message, IDiscordUser author)
	{
		if (author.IsBot)
		{
			return; // Includes the bot's own replies in the conversation.
		}

		IDiscordGuild guild;

		try
		{
			guild = await client.GetGuildAsync(_options.ServerId);
		}
		catch (Exception ex)
		{
			_logger.LogError(ex, "Direct message from {Username} not handled: guild {GuildId} could not be loaded.", author.Username, _options.ServerId);
			return;
		}

		await ExecuteIfAllowedAsync("DirectMessage", guild, async () =>
		{
			if (!_options.Features.WeeklyEvent)
			{
				LogFeatureDisabled(nameof(FeaturesOptions.WeeklyEvent), "Direct message");
				return;
			}

			if (Guard.ReturnIfNull(guild.GetChannel(_options.ChannelIds.WeeklyEvent), _logger, "Weekly Event channel", out IDiscordChannel weeklyEventChannel))
			{
				return;
			}

			await HandleWeeklyEventDM(guild, channel, message, author, weeklyEventChannel);
		}, channelId: channel.Id, userId: author.Id, username: author.Username, messageId: message.Id);
	}

	private async Task ProcessSubmittedReplay(IDiscordGuild guild, IDiscordChannel channel, IDiscordMessage message,
											  IDiscordUser author, IDiscordChannel masteryChannel,
											  IDiscordChannel replayChannel)
	{
		// Replays are only read in the replay channels; testing replays is done in a dev/test environment, not in Bot Notifications.
		List<ulong> allowedChannelIds = [masteryChannel.Id, replayChannel.Id];

		if (!allowedChannelIds.Contains(channel.Id))
		{
			return;
		}

		IDiscordMember? member = await guild.GetMemberAsync(author.Id);

		if (member == null)
		{
			_logger.LogWarning("Message in {ChannelName} ignored: author {Username} is not a member of the server.", channel.Name, author.Username);
			return;
		}

		if (channel.Id == _options.ChannelIds.MasteryReplays && IsClanMember(member))
		{
			await ProcessMasteryReplay(guild, channel, message, member);
		}
		else
		{
			await ProcessReplayResult(guild, channel, message, member);
		}
	}

	private bool IsClanMember(IDiscordMember member)
	{
		// Compare IDs: the wrappers are created on every access, so two wrappers of the same role are different objects.
		return member.Roles.Any(role => role.Id == _options.RoleIds.Nlbe || role.Id == _options.RoleIds.Nlbe2);
	}

	/// <summary>
	/// Checks a replay posted by a clan member in the mastery channel for the Hall of Fame.
	/// </summary>
	private async Task ProcessMasteryReplay(IDiscordGuild guild, IDiscordChannel channel, IDiscordMessage message, IDiscordMember member)
	{
		await _hallOfFameService.ProcessUpload(guild, channel, message, member);
	}

	/// <summary>
	/// Posts the result of a replay that does not go into the Hall of Fame.
	/// </summary>
	private async Task ProcessReplayResult(IDiscordGuild guild, IDiscordChannel channel, IDiscordMessage message, IDiscordMember member)
	{
		// Only the first replay of a message is read: every replay is read by WotInspector.
		ReplaySource? replay = ReplaySource.Find(message);

		if (replay == null)
		{
			return;
		}

		if (!_replaysInProgress.TryAdd(message.Id, 0))
		{
			_logger.LogDebug("Replay {FileName} from {Username} is already being read; not read again.", replay.Name, member.Username);
			return;
		}

		try
		{
			await ReadReplayResultAsync(guild, channel, message, member, replay);
		}
		finally
		{
			_replaysInProgress.TryRemove(message.Id, out _);
		}
	}

	private async Task ReadReplayResultAsync(IDiscordGuild guild, IDiscordChannel channel, IDiscordMessage message, IDiscordMember member, ReplaySource replay)
	{
		_logger.LogInformation("Replay {FileName} from {Username} received in {ChannelName}; reading the result.", replay.Name, member.Username, channel.Name);
		await _messageService.ConfirmCommandExecuting(message);
		WotInspectorBattle? battle;

		try
		{
			battle = await _replayService.GetReplayInfo(string.Empty, replay, member);
		}
		catch (ReplayRefusedException ex)
		{
			// Logged by the attachment service; the member is told why.
			await _messageService.SendMessage(channel, member, guild.Name, ex.Message, MessageSeverity.Warning);
			await MarkReplayFailedAsync(message);
			return;
		}

		if (battle == null)
		{
			_logger.LogWarning("Replay from {Username} could not be read (WotInspector returned no battle).", member.Username);
			await _messageService.SendMessage(channel, member, guild.Name, Constants.REPLAY_NOT_READ_MESSAGE, MessageSeverity.Error);
			await MarkReplayFailedAsync(message);
			return;
		}

		await PostReplayResultAsync(guild, channel, message, battle);
	}

	private async Task MarkReplayFailedAsync(IDiscordMessage message)
	{
		IDiscordEmoji inProgressEmoji = _discordMessageUtils.GetDiscordEmoji(Constants.IN_PROGRESS_REACTION)!;
		IDiscordEmoji errorEmoji = _discordMessageUtils.GetDiscordEmoji(Constants.ERROR_REACTION)!;

		await message.DeleteReactionsEmojiAsync(inProgressEmoji);
		await message.CreateReactionAsync(errorEmoji);
	}

	private async Task PostReplayResultAsync(IDiscordGuild guild, IDiscordChannel channel, IDiscordMessage message, WotInspectorBattle battle)
	{
		EmbedOptions card = await _replayService.GetReplayCard(guild, battle);
		card.IsForReplay = true;
		await _messageService.CreateEmbed(channel, card, message);
		await _messageService.ConfirmCommandExecuted(message);
		_logger.LogInformation("Replay result posted: {Title}, player {PlayerName}, vehicle {VehicleId}, map {MapId}, {Damage} damage.", ReplayFile.CleanText(battle.Title), ReplayFile.CleanText(battle.PlayerName), battle.VehicleDescr, battle.MapId, battle.DamageMade);
	}

	internal async Task HandleMessageDeleted(IDiscordMessage message, IDiscordGuild guild, IDiscordChannel channel)
	{
		await ExecuteIfAllowedAsync("MessageDeleted", guild, async () =>
		{
			if (channel.Id != _options.ChannelIds.TournamentSignUp)
			{
				return;
			}

			if (!_options.Features.Tournaments)
			{
				LogFeatureDisabled(nameof(FeaturesOptions.Tournaments), "Tournament sign-up message deletion");
				return;
			}

			if (Guard.ReturnIfNull(guild.GetChannel(_options.ChannelIds.TournamentLog), _logger, "Tournament log channel", out IDiscordChannel tournamentLogChannel))
			{
				return;
			}

			// A tournament sign-up message was deleted: remove the log entries of its sign-ups (matched on the timestamp).
			DateTime timeStamp = message.Timestamp.LocalDateTime;
			// Discord returns at most 100 messages per request; log entries older than that are left alone.
			IReadOnlyList<IDiscordMessage> messages = await tournamentLogChannel.GetMessagesAsync(100);
			int deleted = 0;

			foreach (IDiscordMessage messageTmp in messages)
			{
				string[] splitted = messageTmp.Content.Split('|');

				if (DateTime.TryParse(splitted[0], new CultureInfo("nl-NL"), out DateTime tempDateTime) && tempDateTime.CompareDateTime(timeStamp))
				{
					await messageTmp.DeleteAsync();
					deleted++;
					await Task.Delay(875); // Stays below Discord's rate limit for deleting messages one by one.
				}
			}

			_logger.LogInformation("Tournament sign-up message deleted; removed {Count} matching log entries.", deleted);
		}, channelId: channel.Id, messageId: message.Id);
	}

	internal async Task HandleMessageReactionAdded(IDiscordMessage message, IDiscordGuild guild, IDiscordChannel channel, IDiscordUser user, IDiscordEmoji emoji)
	{
		await ExecuteIfAllowedAsync("MessageReactionAdded", guild, async () =>
		{
			if (IsDeputiesChannel(channel))
			{
				await _clanRoleRequestService.HandleReactionAddedAsync(guild, message.Id, user, emoji);
				return;
			}

			if (user.IsBot)
			{
				return;
			}

			// Tournament sign-ups are handled separately, so a missing tournament channel never blocks accepting the rules.
			if (channel.Id == _options.ChannelIds.TournamentSignUp)
			{
				await HandleTournamentSignUpReactionAddedAsync(message, guild, user, emoji);
				return;
			}

			await HandleRulesReactionAddedAsync(message, guild, channel, user, emoji);
		}, channelId: channel.Id, userId: user.Id, username: user.Username, messageId: message.Id);
	}

	private async Task HandleTournamentSignUpReactionAddedAsync(IDiscordMessage message, IDiscordGuild guild, IDiscordUser user, IDiscordEmoji emoji)
	{
		if (!_options.Features.Tournaments)
		{
			LogFeatureDisabled(nameof(FeaturesOptions.Tournaments), "Tournament sign-up reaction");
			return;
		}

		if (Guard.ReturnIfNull(guild.GetChannel(_options.ChannelIds.TournamentSignUp), _logger, "Tournament Sign Up channel", out IDiscordChannel tournamentSignUpChannel))
		{
			return;
		}

		_logger.LogInformation("{Username} signed up for a tournament with {Emoji}.", user.Username, emoji.Name);
		// The message of a reaction event lacks its author and embeds when it is not in the cache (posted before the bot started).
		IDiscordMessage messageTmp = await tournamentSignUpChannel.GetMessageAsync(message.Id);
		await _tournamentService.GenerateLogMessage(messageTmp, tournamentSignUpChannel, user.Id, _discordMessageUtils.GetDiscordEmoji(emoji.Name)?.ToString() ?? string.Empty);
	}

	private async Task HandleRulesReactionAddedAsync(IDiscordMessage message, IDiscordGuild guild, IDiscordChannel channel, IDiscordUser user, IDiscordEmoji emoji)
	{
		if (Guard.ReturnIfNull(guild.GetChannel(_options.ChannelIds.Rules), _logger, "Rules channel", out IDiscordChannel rulesChannel) ||
			Guard.ReturnIfNull(guild.GetChannel(_options.ChannelIds.General), _logger, "General channel", out IDiscordChannel generalChannel) ||
			Guard.ReturnIfNull(guild.GetRole(_options.RoleIds.Members), _logger, "Members rol", out IDiscordRole membersRole))
		{
			return;
		}

		if (channel.Id != rulesChannel.Id)
		{
			return;
		}

		if (emoji.GetDiscordName() == RulesReadEmoji)
		{
			await AcceptRulesAsync(message, emoji, guild, generalChannel, membersRole);
			return;
		}

		_logger.LogDebug("Removed reaction {Emoji} of {Username} in the rules channel: only {RulesEmoji} accepts the rules.", emoji.GetDiscordName(), user.Username, RulesReadEmoji);
		IReadOnlyList<IDiscordUser> users = await message.GetReactionsAsync(emoji);

		foreach (IDiscordUser u in users.Where(u => !u.IsBot))
		{
			await message.DeleteReactionAsync(emoji, u);
		}
	}

	/// <summary>
	/// Accepts the rules for the members who reacted with <see cref="RulesReadEmoji"/> while the bot was offline or hung: the bot
	/// removes the reaction once it handled it, so a reaction that is still there was missed.
	/// </summary>
	public async Task CatchUpRulesAcceptances(IDiscordGuild guild)
	{
		await ExecuteIfAllowedAsync("Startup:MissedRulesAcceptances", guild, async () =>
		{
			if (Guard.ReturnIfNull(guild.GetChannel(_options.ChannelIds.Rules), _logger, "Rules channel", out IDiscordChannel rulesChannel) ||
				Guard.ReturnIfNull(guild.GetChannel(_options.ChannelIds.General), _logger, "General channel", out IDiscordChannel generalChannel) ||
				Guard.ReturnIfNull(guild.GetRole(_options.RoleIds.Members), _logger, "Members rol", out IDiscordRole membersRole))
			{
				return;
			}

			IReadOnlyList<IDiscordMessage> messages = await rulesChannel.GetMessagesAsync(RulesMessageHistoryLimit) ?? [];
			int accepted = 0;

			foreach (IDiscordMessage message in messages)
			{
				foreach (IDiscordReaction reaction in (message.Reactions ?? []).Where(reaction => reaction.Emoji.GetDiscordName() == RulesReadEmoji))
				{
					accepted += await AcceptRulesAsync(message, reaction.Emoji, guild, generalChannel, membersRole);
				}
			}

			_logger.LogInformation("Checked {MessageCount} message(s) in {ChannelName} for missed rules acceptances: {AcceptedCount} found.", messages.Count, rulesChannel.Name, accepted);
		}, channelId: _options.ChannelIds.Rules);
	}

	public async Task CatchUpClanRoleAnswers(IDiscordGuild guild)
	{
		await ExecuteIfAllowedAsync("Startup:MissedClanRoleAnswers", guild, () => _clanRoleRequestService.CatchUpAnswersAsync(guild), channelId: _options.ChannelIds.Deputies);
	}

	private bool IsDeputiesChannel(IDiscordChannel channel)
	{
		return _options.ChannelIds.Deputies != 0 && channel.Id == _options.ChannelIds.Deputies; // 0 when it is not configured.
	}

	/// <summary>
	/// Checks the replay uploads the bot missed since the last check (or since it joined the server). The moment of the check
	/// is only saved when it succeeded, so uploads that could not be checked are checked the next time.
	/// </summary>
	/// <param name="now">When the check started; uploads from then on are handled as they come in.</param>
	public async Task CatchUpUploads(IDiscordGuild guild, DateTimeOffset now)
	{
		await ExecuteIfAllowedAsync("Startup:MissedUploads", guild, async () =>
		{
			DateTimeOffset? since = _botState!.LastMissedUploadsCheck ?? guild.CurrentMember?.JoinedAt;

			if (since == null)
			{
				_logger.LogWarning("Missed replay uploads not checked: the bot's own server member is not available.");
				return;
			}

			HofRestoreResult? result = await _hallOfFameService.ProcessMissedUploads(guild, since.Value, now);

			if (result != null)
			{
				_botState.LastMissedUploadsCheck = now;
			}
			else
			{
				// The Hall of Fame service logged why; the moment is not saved, so the same period is checked again.
				_logger.LogWarning("The check for missed replay uploads did not complete; it is retried from {Since:yyyy-MM-dd HH:mm} on the next start or reconnect.", since.Value);
			}
		}, channelId: _options.ChannelIds.MasteryReplays);
	}

	/// <summary>
	/// Posts the results of the replays the bot missed since the last check: all replays in the replay results channel, and those in
	/// the mastery replays channel of members outside the clan (<see cref="CatchUpUploads"/> checks the others for the Hall of Fame).
	/// </summary>
	/// <param name="now">When the check started; replays from then on are handled as they come in.</param>
	public async Task CatchUpReplayResults(IDiscordGuild guild, DateTimeOffset now)
	{
		await ExecuteIfAllowedAsync("Startup:MissedReplayResults", guild, async () =>
		{
			if (Guard.ReturnIfNull(guild.GetChannel(_options.ChannelIds.MasteryReplays), _logger, "Mastery Replays channel", out IDiscordChannel masteryChannel) ||
				Guard.ReturnIfNull(guild.GetChannel(_options.ChannelIds.ReplayResults), _logger, "Replay Results channel", out IDiscordChannel replayChannel))
			{
				return;
			}

			// The first time, the check of the Hall of Fame uploads tells when the bot last started. Without that there is no start:
			// the whole history of the channel is not read again.
			DateTimeOffset since = _botState!.LastMissedReplayResultsCheck ?? _botState.LastMissedUploadsCheck ?? now;
			HashSet<string> handledReactions = [.. HandledReplayReactions.Select(name => _discordMessageUtils.GetDiscordEmoji(name)?.Name).OfType<string>()];

			foreach (IDiscordChannel channel in new[] { replayChannel, masteryChannel })
			{
				await CatchUpReplayResultsInChannelAsync(guild, channel, since, now, handledReactions);
			}

			_botState.LastMissedReplayResultsCheck = now;
		}, channelId: _options.ChannelIds.ReplayResults);
	}

	private async Task CatchUpReplayResultsInChannelAsync(IDiscordGuild guild, IDiscordChannel channel, DateTimeOffset since, DateTimeOffset until, HashSet<string> handledReactions)
	{
		List<IDiscordMessage> messages = await HallOfFameService.ReadMessagesSince(channel, since);
		int found = 0;
		int failed = 0;

		foreach (IDiscordMessage message in messages.Where(message => message.CreationTimestamp < until && HallOfFameService.IsMissedUpload(message, handledReactions)))
		{
			try
			{
				IDiscordMember? member = await guild.GetMemberAsync(message.Author.Id);

				if (member == null)
				{
					_logger.LogInformation("Missed replay {MessageId} of {Username} skipped: the author is no longer a member of the server.", message.Id, message.Author.Username);
				}
				else if (channel.Id != _options.ChannelIds.MasteryReplays || !IsClanMember(member))
				{
					found++;
					await ProcessReplayResult(guild, channel, message, member);
				}
			}
			catch (Exception ex)
			{
				failed++;
				_logger.LogError(ex, "Error while reading missed replay {MessageId}.", message.Id);
			}
		}

		_logger.LogInformation("Checked {MessageCount} message(s) in {ChannelName} since {Since:yyyy-MM-dd HH:mm} for missed replays: {FoundCount} found, {FailedCount} failed.",
			messages.Count, channel.Name, since, found, failed);
	}

	/// <summary>
	/// Handles the private messages of the weekly event winner (or the moderator who took over the choice) that the bot missed. It answers
	/// every message of the winner, so the ones after its own last message were missed.
	/// </summary>
	/// <param name="now">When the check started; messages from then on are handled as they come in.</param>
	public async Task CatchUpWeeklyEventChoice(IDiscordGuild guild, DateTimeOffset now)
	{
		await ExecuteIfAllowedAsync("Startup:MissedWeeklyEventChoice", guild, async () =>
		{
			if (!_options.Features.WeeklyEvent)
			{
				LogFeatureDisabled(nameof(FeaturesOptions.WeeklyEvent), "Catch-up of the weekly event tank choice");
				return;
			}

			if (_botState!.WeeklyEventWinner is not { UserId: not 0 } winner)
			{
				_logger.LogDebug("No missed tank choice to check: nobody is choosing the tank of the weekly event.");
				return;
			}

			if (Guard.ReturnIfNull(guild.GetChannel(_options.ChannelIds.WeeklyEvent), _logger, "Weekly Event channel", out IDiscordChannel weeklyEventChannel))
			{
				return;
			}

			IDiscordMember? member = await guild.GetMemberAsync(winner.UserId);

			if (member == null)
			{
				_logger.LogInformation("Missed tank choice not checked: the weekly event winner {UserId} is no longer a member of the server.", winner.UserId);
				return;
			}

			IDiscordChannel directChannel = await member.CreateDmChannelAsync();
			List<IDiscordMessage> messages = [.. (await directChannel.GetMessagesAsync(DirectMessageHistoryLimit) ?? []).OrderBy(message => message.CreationTimestamp)];
			int lastAnswer = messages.FindLastIndex(message => message.Author.Id == _options.BotUserId);
			List<IDiscordMessage> missed = [.. messages.Skip(lastAnswer + 1).Where(message => message.Author.Id == winner.UserId && message.CreationTimestamp < now)];

			foreach (IDiscordMessage message in missed)
			{
				if (_botState.WeeklyEventWinner == null)
				{
					break; // An earlier message was the choice.
				}

				await HandleWeeklyEventDM(guild, directChannel, message, message.Author, weeklyEventChannel);
			}

			_logger.LogInformation("Checked the private messages of {Username} for a missed weekly event tank choice: {MissedCount} missed message(s).", member.Username, missed.Count);
		}, channelId: _options.ChannelIds.WeeklyEvent);
	}

	/// <summary>
	/// Logs the tournament sign-ups that were made while the bot was offline or while events were ignored. Only when the
	/// Tournaments feature is on.
	/// </summary>
	public async Task CatchUpTournamentSignUps(IDiscordGuild guild)
	{
		await ExecuteIfAllowedAsync("Startup:MissedTournamentSignUps", guild, async () =>
		{
			if (!_options.Features.Tournaments)
			{
				LogFeatureDisabled(nameof(FeaturesOptions.Tournaments), "Catch-up of tournament sign-ups");
				return;
			}

			_ = await _tournamentService.CatchUpSignUps(guild);
		}, channelId: _options.ChannelIds.TournamentSignUp);
	}

	/// <summary>
	/// Accepts the rules for everyone who reacted with <see cref="RulesReadEmoji"/> on the rules message, and removes their reactions.
	/// </summary>
	/// <returns>How many members (not bots) reacted.</returns>
	private async Task<int> AcceptRulesAsync(IDiscordMessage message, IDiscordEmoji emoji, IDiscordGuild guild, IDiscordChannel generalChannel, IDiscordRole membersRole)
	{
		IReadOnlyList<IDiscordUser> users = [.. (await message.GetReactionsAsync(emoji)).Where(user => !user.IsBot)];

		foreach (IDiscordUser user in users)
		{
			try
			{
				await AcceptRulesForUserAsync(message, emoji, guild, user, generalChannel, membersRole);
			}
			catch (Exception ex)
			{
				// The reaction may already be removed, so the acceptance is not caught up later.
				_logger.LogError(ex, "Could not accept the rules for {Username}: they must react again, or a moderator must give them the Members role.", user.Username);
			}
		}

		return users.Count;
	}

	/// <summary>
	/// Removes the reaction of one user and accepts the rules for them when they are a member who finished registration.
	/// </summary>
	private async Task AcceptRulesForUserAsync(IDiscordMessage message, IDiscordEmoji emoji, IDiscordGuild guild, IDiscordUser user, IDiscordChannel generalChannel, IDiscordRole membersRole)
	{
		await message.DeleteReactionAsync(emoji, user);
		IDiscordMember? member = await guild.GetMemberAsync(user.Id);

		if (member == null)
		{
			_logger.LogInformation("Rules accepted by {Username}, who is no longer a member of the server; only their reaction was removed.", user.Username);
		}
		else if (member.Roles?.Any(role => role.Id.Equals(_options.RoleIds.Noob)) == true)
		{
			// The registration is not finished; when it is, the bot asks the member to accept the rules.
			_logger.LogInformation("{Username} accepted the rules while still registering; the Members role is only given after the registration.", member.Username);
		}
		else
		{
			await AcceptRulesForMemberAsync(guild, member, generalChannel, membersRole);
		}
	}

	/// <summary>
	/// Removes the MustReadRules role from a member who accepted the rules, and makes them a member unless they already were one.
	/// </summary>
	private async Task AcceptRulesForMemberAsync(IDiscordGuild guild, IDiscordMember member, IDiscordChannel generalChannel, IDiscordRole membersRole)
	{
		_logger.LogInformation("Member {Username} accepted the rules.", member.Username);
		bool wasMember = member.Roles?.Any(role => role.Id.Equals(_options.RoleIds.Members)) == true;
		bool hadRulesNotReadrole = await RevokeMustReadRulesRoleAsync(member);

		if (wasMember && !hadRulesNotReadrole)
		{
			// An existing member reacting again is not welcomed again.
			_logger.LogInformation("{Username} is already a member; not welcomed again.", member.Username);
		}
		else if (hadRulesNotReadrole || member.Roles == null || member.Roles.Any())
		{
			await member.GrantRoleAsync(membersRole);
			// General only says that a deputy checks the clan role when the deputies were really asked.
			bool clanRoleRequested = await _clanRoleRequestService.RequestClanRoleAsync(guild, member);
			string welcome = "Welkom op de NLBE discord server. Good luck, have fun!" + (clanRoleRequested ? "\n\nDe clanrol van dit lid wordt nog gecontroleerd door een deputy." : string.Empty);
			await generalChannel.SendMessageAsync(member.Mention, MessageStyle.CreateEmbed(MessageSeverity.Information, welcome));
			_logger.LogInformation("Gave {Username} the Members role and welcomed them in {ChannelName}.", member.Username, generalChannel.Name);
			await SetNicknameWhenClanTagIsMissingAsync(member);
		}
		else
		{
			_logger.LogInformation("{Username} has no roles; the Members role was not given.", member.Username);
		}
	}

	/// <returns>Whether the member had the MustReadRules role.</returns>
	private async Task<bool> RevokeMustReadRulesRoleAsync(IDiscordMember member)
	{
		bool hadRole = false;

		foreach (IDiscordRole role in (member.Roles ?? []).Where(role => role.Id.Equals(_options.RoleIds.MustReadRules)))
		{
			hadRole = true;
			await member.RevokeRoleAsync(role);
			_logger.LogInformation("Removed the MustReadRules role from {Username}.", member.Username);
		}

		return hadRole;
	}

	/// <summary>
	/// Gives a member who accepted the rules a nickname that follows the server rules, when theirs has no clan tag. A nickname with a
	/// clan tag (set at registration) is kept: <see cref="GuildMemberEventHandler"/> corrects its tag from the clan role.
	/// </summary>
	private async Task SetNicknameWhenClanTagIsMissingAsync(IDiscordMember member)
	{
		WotbPlayerNameInfo nameInfo = _userService.GetWotbPlayerNameFromDisplayName(member.DisplayName);

		if (!string.IsNullOrEmpty(nameInfo.ClanTag))
		{
			_logger.LogDebug("Nickname {Nickname} of {Username} has a clan tag; left unchanged.", member.DisplayName, member.Username);
			return;
		}

		string? expectedNickname = await _userService.GetExpectedNicknameAsync(nameInfo.PlayerName);

		if (expectedNickname == null)
		{
			_logger.LogInformation("Nickname {Nickname} of {Username} has no clan tag and matches no WoTB player; left for the daily nickname check.", member.DisplayName, member.Username);
			return;
		}

		try
		{
			await _userService.ChangeMemberNickname(member, expectedNickname);
		}
		catch (UnauthorizedAccessException ex)
		{
			_logger.LogError(ex, "Not allowed to change the nickname of {Username} to {Nickname}.", member.Username, expectedNickname);
		}
	}

	internal async Task HandleMessageReactionRemoved(IDiscordMessage message, IDiscordGuild guild, IDiscordChannel channel, IDiscordUser user, IDiscordEmoji emoji)
	{
		await ExecuteIfAllowedAsync("MessageReactionRemoved", guild, async () =>
		{
			if (IsDeputiesChannel(channel))
			{
				await _clanRoleRequestService.HandleReactionRemovedAsync(guild, message.Id);
				return;
			}

			if (channel.Id != _options.ChannelIds.TournamentSignUp)
			{
				return;
			}

			if (!_options.Features.Tournaments)
			{
				LogFeatureDisabled(nameof(FeaturesOptions.Tournaments), "Tournament sign-up reaction removal");
				return;
			}

			if (Guard.ReturnIfNull(guild.GetChannel(_options.ChannelIds.TournamentSignUp), _logger, "Tournament Sign Up channel", out IDiscordChannel tournamentSignUpChannel) ||
				Guard.ReturnIfNull(guild.GetChannel(_options.ChannelIds.TournamentLog), _logger, "Tournament log channel", out IDiscordChannel tournamentLogChannel))
			{
				return;
			}

			_logger.LogInformation("{Username} withdrew a tournament sign-up ({Emoji}).", user.Username, emoji.Name);
			// The message of a reaction event lacks its author and embeds when it is not in the cache (posted before the bot started).
			IDiscordMessage messageTmp = await tournamentSignUpChannel.GetMessageAsync(message.Id);

			// Sign-ups of other users' messages are not logged by the bot, so there is nothing to remove.
			if (messageTmp.Author != null && !messageTmp.Author.Id.Equals(_options.BotUserId))
			{
				return;
			}

			await RemoveTournamentSignUpLogEntriesAsync(message, guild, user, emoji, tournamentLogChannel);
		}, channelId: channel.Id, userId: user.Id, username: user.Username, messageId: message.Id);
	}

	private async Task RemoveTournamentSignUpLogEntriesAsync(IDiscordMessage message, IDiscordGuild guild, IDiscordUser user, IDiscordEmoji emoji, IDiscordChannel tournamentLogChannel)
	{
		//check if reaction has to be added by bot (from 0 reactions to 1 reaction)
		IReadOnlyList<IDiscordUser> users = await message.GetReactionsAsync(emoji);

		if (users == null || users.Count == 0)
		{
			await message.CreateReactionAsync(emoji);
		}

		//remove in log
		IReadOnlyList<IDiscordMessage> logMessages = await tournamentLogChannel.GetMessagesAsync(100);
		Dictionary<DateTime, List<IDiscordMessage>> sortedMessages = _discordMessageUtils.SortMessages(logMessages);

		foreach (KeyValuePair<DateTime, List<IDiscordMessage>> messageList in sortedMessages.Where(pair => message.CreationTimestamp.LocalDateTime.CompareDateTime(pair.Key)))
		{
			try
			{
				foreach (IDiscordMessage aMessage in messageList.Value)
				{
					await RemoveTournamentLogEntryAsync(aMessage, guild, user, emoji);
				}
			}
			catch (Exception ex)
			{
				_logger.LogError(ex, "Error while removing the tournament log entry of {Username}.", user.Username);
			}
		}
	}

	private async Task RemoveTournamentLogEntryAsync(IDiscordMessage logMessage, IDiscordGuild guild, IDiscordUser user, IDiscordEmoji emoji)
	{
		IDiscordMember? member = await _userService.GetDiscordMember(guild, user.Id);

		if (member == null)
		{
			return;
		}

		string[] splitted = logMessage.Content.Split(Constants.LOG_SPLIT_CHAR);
		string theEmoji = _discordMessageUtils.GetEmojiAsString(emoji.Name);

		if (splitted[2].Replace("\\", string.Empty).ToLower().Equals(member.DisplayName.ToLower()) && _discordMessageUtils.GetEmojiAsString(splitted[3]).Equals(theEmoji))
		{
			await logMessage.Inner.DeleteAsync("Log updated: reaction was removed from message in Toernooi-aanmelden for this user.");
			_logger.LogInformation("Removed the tournament log entry of {Username}.", member.Username);
		}
	}

	private async Task HandleWeeklyEventDM(IDiscordGuild guild, IDiscordChannel channel, IDiscordMessage lastMessage, IDiscordUser author, IDiscordChannel weeklyEventChannel)
	{
		if (_botState!.WeeklyEventWinner == null || _botState.WeeklyEventWinner.UserId == 0)
		{
			_logger.LogDebug("Direct message ignored: no weekly event winner is choosing a tank.");
			return;
		}

		if (author.Id != _botState.WeeklyEventWinner.UserId)
		{
			_logger.LogInformation("Direct message from {Username} ignored: only the weekly event winner may choose the next tank.", author.Username);
			return;
		}

		if (lastMessage.CreationTimestamp.UtcDateTime <= _botState.WeeklyEventWinner.LastEventDate)
		{
			_logger.LogDebug("Direct message ignored: sent before the last weekly event.");
			return;
		}

		Dictionary<string, WotbVehicle>? allVehicles = await _vehiclesRepository.GetAllAsync();

		if (allVehicles == null)
		{
			_logger.LogWarning("Weekly event tank choice failed: the WoTB vehicle list could not be loaded.");
			await channel.SendMessageAsync("Oeps, ik kan de lijst met tanks nu niet ophalen. Probeer het over een paar minuten nog eens!");
			return;
		}

		IReadOnlyList<WotbVehicle> matches = TankNames.Match(allVehicles.Values, lastMessage.Content);

		if (matches.Count == 1)
		{
			//tank was chosen
			await HandleChosenWeeklyEventTank(guild, channel, author, weeklyEventChannel, matches[0]);
			return;
		}

		//specifieker vragen
		IReadOnlyList<string> foundTanks = matches.Count > 1 ? [.. matches.Select(match => match.Name)] : TankNames.Search(allVehicles.Values, lastMessage.Content);
		_logger.LogInformation("Weekly event winner searched for tank {SearchTerm}: {Count} match(es).", lastMessage.Content, foundTanks.Count);
		if (foundTanks.Count > 20)
		{
			await channel.SendMessageAsync("Dat zijn te veel tanks! Kun je iets specifieker zijn?");
		}
		else if (foundTanks.Count == 0)
		{
			await channel.SendMessageAsync("Ik kan geen tank vinden met `" + lastMessage.Content + "`. Probeer een ander stukje van de naam!");
		}
		else
		{
			StringBuilder sb = new("```");
			sb.Append(Environment.NewLine);
			foreach (string tank in foundTanks)
			{
				sb.Append(tank + Environment.NewLine);
			}
			sb.AppendLine("```");
			await channel.SendMessageAsync("Ik heb deze tanks gevonden. **Kopieer** de naam van de juiste tank en stuur hem naar me terug:");
			await channel.SendMessageAsync(sb.ToString());
		}
	}

	private async Task HandleChosenWeeklyEventTank(IDiscordGuild guild, IDiscordChannel channel, IDiscordUser author, IDiscordChannel weeklyEventChannel, WotbVehicle vehicle)
	{
		string chosenTank = vehicle.Name;
		_logger.LogInformation("Weekly event winner {Username} chose the tank {TankName}.", author.Username, chosenTank);
		if (await _weeklyEventService.IsRecentWeeklyEventTankAsync(vehicle, weeklyEventChannel))
		{
			_logger.LogInformation("Weekly event winner {Username} chose the tank {TankName}, which was one of the recent weekly events; asked for another tank.", author.Username, chosenTank);
			await channel.SendMessageAsync("De **" + chosenTank + "** was de afgelopen weken al aan de beurt. Kies je een andere tank? \uD83D\uDE42");
			return;
		}

		WeeklyEventChoice choice = _botState!.WeeklyEventWinner!.AskedByModerator ? WeeklyEventChoice.Moderator : WeeklyEventChoice.Winner;
		// The winner is cleared before posting: a second message cannot start a second event, and a failed post is left to a moderator instead of a random tank on top of it.
		string? playerName = _botState.WeeklyEventWinner.PlayerName;
		string? clanTag = _botState.WeeklyEventWinner.ClanTag;
		_botState.WeeklyEventWinner = null;
		await channel.SendMessageAsync("Top keuze! \uD83C\uDF89 De **" + chosenTank + "** wordt de tank van het nieuwe wekelijkse event. Ik zet hem meteen klaar!");

		if (await _weeklyEventService.CreateNewWeeklyEvent(chosenTank, weeklyEventChannel))
		{
			await _weeklyEventService.AnnounceNewWeeklyEventAsync(guild, chosenTank, choice, playerName, clanTag);
			return;
		}

		_logger.LogError("The weekly event with the tank {TankName}, chosen by winner {Username}, could not be posted; a moderator has to start it.", chosenTank, author.Username);
		await channel.SendMessageAsync("Oeps, het is me niet gelukt om het event met de **" + chosenTank + "** te plaatsen. Geen zorgen, een moderator zet het voor je klaar!");
		IDiscordChannel? botNotificationsChannel = guild.GetChannel(_options.ChannelIds.BotNotifications);

		if (botNotificationsChannel != null)
		{
			string chooser = string.IsNullOrEmpty(playerName)
				? InGameName.Format(await guild.GetMemberAsync(author.Id), author.Id)
				: InGameName.Format(clanTag, playerName);
			await botNotificationsChannel.SendMessageAsync(WeeklyEventService.CreateReport("Wekelijks event niet geplaatst: " + chosenTank,
				"Ik kon het wekelijkse event met de **" + chosenTank + "**, gekozen door **" + chooser + "**, niet plaatsen. Start het met `" + Constants.Prefix + "weekly " + chosenTank + "`.",
				warning: true));
		}
	}
}
