namespace NLBE_Bot.Services;

using DSharpPlus.Entities;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NLBE_Bot.Configuration;
using NLBE_Bot.Helpers;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using WorldOfTanksBlitzApi.Interfaces;
using WorldOfTanksBlitzApi.Models;

internal class TournamentService(ILogger<TournamentService> logger,
								 IOptions<BotOptions> options,
								 IUserService userService,
								 IMessageService messageService,
								 IDiscordMessageUtils discordMessageUtils,
								 IDiscordClient discordClient,
								 ITournamentsRepository tournamentsRepository) : ITournamentService
{
	private const int MaxFieldLength = 1024;
	private const int RecentTournamentDays = 30;
	private const int LogMessageLimit = 100;
	private const int CatchUpSignUpMessageLimit = 5;

	private readonly ITournamentsRepository _tournamentsRepository = tournamentsRepository ?? throw new ArgumentNullException(nameof(tournamentsRepository));
	private readonly ILogger<TournamentService> _logger = logger ?? throw new ArgumentNullException(nameof(logger));
	private readonly IUserService _userService = userService ?? throw new ArgumentNullException(nameof(userService));
	private readonly BotOptions _options = options?.Value ?? throw new ArgumentNullException(nameof(options));
	private readonly IDiscordMessageUtils _discordMessageUtils = discordMessageUtils ?? throw new ArgumentNullException(nameof(discordMessageUtils));
	private readonly IMessageService _messageService = messageService ?? throw new ArgumentNullException(nameof(messageService));
	private readonly IDiscordClient _discordClient = discordClient ?? throw new ArgumentNullException(nameof(discordClient));

	public async Task GenerateLogMessage(IDiscordMessage message, IDiscordChannel toernooiAanmeldenChannel, ulong userID, string emojiAsEmoji)
	{
		if (Guard.ReturnIfNull(toernooiAanmeldenChannel.Guild.GetChannel(_options.ChannelIds.TournamentLog), _logger, "Tournament log channel", out IDiscordChannel tournamentLogChannel))
		{
			return;
		}

		bool addInLog = message.Author == null || message.Author.Id.Equals(_options.BotUserId);
		if (!addInLog || Emoj.GetIndex(_discordMessageUtils.GetEmojiAsString(emojiAsEmoji)) <= 0)
		{
			return;
		}

		try
		{
			// A tier emoji (index > 0) always exists.
			IDiscordEmoji tierEmoji = _discordMessageUtils.GetDiscordEmoji(emojiAsEmoji) ?? throw new InvalidOperationException($"Emoji {emojiAsEmoji} does not exist.");
			IReadOnlyList<IDiscordUser> userListOfThisEmoji = await message.GetReactionsAsync(tierEmoji);
			bool botReactedWithThisEmoji = userListOfThisEmoji.Any(user => user.Id.Equals(_options.BotUserId));
			if (botReactedWithThisEmoji)
			{
				IDiscordMember? member = await toernooiAanmeldenChannel.Guild.GetMemberAsync(userID);
				if (member != null)
				{
					string organisator = await GetOrganisator(await toernooiAanmeldenChannel.GetMessageAsync(message.Id));
					string logMessage = "Teams|" + member.DisplayName.AdaptToChat() + "|" + emojiAsEmoji + "|" + organisator + "|" + userID;
					await tournamentLogChannel.SendMessageAsync(message.Timestamp.LocalDateTime.ConvertToDate() + "|" + logMessage);
					_logger.LogInformation("Logged the tournament sign-up of {Username} for tier {Emoji}.", member.Username, emojiAsEmoji);
				}
				else
				{
					_logger.LogWarning("Tournament sign-up of user {UserId} not logged: they are not a server member.", userID);
				}
			}
			else
			{
				_logger.LogInformation("Removed reaction {Emoji} from the tournament sign-up: it is not one of the offered tiers.", emojiAsEmoji);
				await message.DeleteReactionsEmojiAsync(tierEmoji);
			}
		}
		catch (Exception ex)
		{
			_logger.LogError(ex, "Error while logging the tournament sign-up of user {UserId} for tier {Emoji}.", userID, emojiAsEmoji);
		}
	}

	/// <summary>
	/// Logs the sign-ups of the latest announcements of the bot that are missing from the log: reactions made while the bot was
	/// offline or events were ignored. Bounded to the latest <see cref="CatchUpSignUpMessageLimit"/> messages of the sign-up channel
	/// and to the log messages that can be read (<see cref="LogMessageLimit"/>), so no entry is written twice.
	/// </summary>
	/// <returns>How many sign-ups were logged.</returns>
	public async Task<int> CatchUpSignUps(IDiscordGuild guild)
	{
		if (Guard.ReturnIfNull(guild.GetChannel(_options.ChannelIds.TournamentSignUp), _logger, "Tournament Sign Up channel", out IDiscordChannel signUpChannel) ||
			Guard.ReturnIfNull(guild.GetChannel(_options.ChannelIds.TournamentLog), _logger, "Tournament log channel", out IDiscordChannel tournamentLogChannel))
		{
			return 0;
		}

		IReadOnlyList<IDiscordMessage> signUpMessages = await signUpChannel.GetMessagesAsync(CatchUpSignUpMessageLimit) ?? [];
		IReadOnlyList<IDiscordMessage> logMessages = await tournamentLogChannel.GetMessagesAsync(LogMessageLimit) ?? [];
		Dictionary<DateTime, List<IDiscordMessage>> sortedLog = _discordMessageUtils.SortMessages(logMessages);
		// When the log is full, older entries cannot be read: a sign-up from before that cannot be checked for duplicates.
		DateTimeOffset? oldestReadable = logMessages.Count >= LogMessageLimit ? logMessages.Min(logMessage => logMessage.Timestamp) : null;
		int logged = 0;

		foreach (IDiscordMessage signUpMessage in signUpMessages.Where(signUpMessage => signUpMessage.Author?.Id == _options.BotUserId))
		{
			if (oldestReadable.HasValue && signUpMessage.Timestamp < oldestReadable.Value)
			{
				_logger.LogDebug("Tournament sign-ups of message {SignUpMessageId} not caught up: the log no longer reaches back that far.", signUpMessage.Id);
				continue;
			}

			logged += await CatchUpSignUpsOfMessage(signUpMessage, signUpChannel, sortedLog);
		}

		_logger.LogInformation("Checked {MessageCount} message(s) in {ChannelName} for missed tournament sign-ups: {LoggedCount} logged.", signUpMessages.Count, signUpChannel.Name, logged);
		return logged;
	}

	private async Task<int> CatchUpSignUpsOfMessage(IDiscordMessage signUpMessage, IDiscordChannel signUpChannel, Dictionary<DateTime, List<IDiscordMessage>> sortedLog)
	{
		string signUpDate = signUpMessage.Timestamp.LocalDateTime.ConvertToDate();
		HashSet<(ulong UserId, string Tier)> logged = [];

		foreach (IDiscordMessage entry in sortedLog.Where(sorted => sorted.Key.ConvertToDate().Equals(signUpDate)).SelectMany(sorted => sorted.Value))
		{
			string[] splitted = entry.Content.Split(Constants.LOG_SPLIT_CHAR);

			if (splitted.Length > 5 && splitted[1].Equals("teams", StringComparison.OrdinalIgnoreCase) && ulong.TryParse(splitted[5], out ulong userId))
			{
				_ = logged.Add((userId, _discordMessageUtils.GetEmojiAsString(splitted[3])));
			}
		}

		int added = 0;

		IEnumerable<(IDiscordEmoji Emoji, string EmojiAsEmoji, string Tier)> tierReactions = (signUpMessage.Reactions ?? [])
			.Select(reaction => (reaction.Emoji, EmojiAsEmoji: _discordMessageUtils.GetDiscordEmoji(reaction.Emoji.Name)?.ToString() ?? string.Empty))
			.Select(reaction => (reaction.Emoji, reaction.EmojiAsEmoji, Tier: _discordMessageUtils.GetEmojiAsString(reaction.EmojiAsEmoji)))
			.Where(reaction => Emoj.GetIndex(reaction.Tier) > 0);

		foreach ((IDiscordEmoji emoji, string emojiAsEmoji, string tier) in tierReactions)
		{
			foreach (IDiscordUser user in (await signUpMessage.GetReactionsAsync(emoji)).Where(user => !user.IsBot && !logged.Contains((user.Id, tier))))
			{
				_logger.LogInformation("Catching up the tournament sign-up of {Username} for tier {Emoji}.", user.Username, emojiAsEmoji);
				await GenerateLogMessage(signUpMessage, signUpChannel, user.Id, emojiAsEmoji);
				added++;
			}
		}

		return added;
	}

	public async Task<List<WotbTournamentInfo>> InitialiseTournaments(bool all)
	{
		IReadOnlyList<WotbTournament> tournaments = await _tournamentsRepository.GetAllAsync();
		List<WotbTournamentInfo> tournamentsList = [];

		if (tournaments.Count == 0)
		{
			_logger.LogWarning("The Wargaming tournaments response contained no data.");
		}

		foreach (WotbTournament tournament in tournaments)
		{
			if (tournament.StartAt.HasValue && (all || IsRecentOrUpcoming(tournament)))
			{
				WotbTournamentInfo? info = await _tournamentsRepository.GetByIdAsync(tournament.TournamentId);

				if (info == null)
				{
					_logger.LogWarning("Wargaming returned no details for tournament {TournamentId}.", tournament.TournamentId);
				}
				else
				{
					tournamentsList.Add(info);
				}
			}
		}

		tournamentsList.Reverse();
		return tournamentsList;
	}

	/// <summary>
	/// A tournament is recent when it ended at most <see cref="RecentTournamentDays"/> days ago (without an end date: started that recently), and upcoming when it has not ended yet.
	/// </summary>
	private static bool IsRecentOrUpcoming(WotbTournament tournament)
	{
		DateTime? reference = tournament.EndAt ?? tournament.StartAt;
		return reference.HasValue && reference.Value >= DateTime.UtcNow.AddDays(-RecentTournamentDays);
	}

	public async Task ShowTournamentInfo(IDiscordChannel channel, WotbTournamentInfo tournament, string titel)
	{
		List<EmbedField> embedFields =
		[
			new EmbedField { Name = "Titel", Value = tournament.Title, Inline = true },
			new EmbedField { Name = "Status", Value = tournament.Status.Replace('_', ' '), Inline = true }
		];
		AddField(embedFields, "Overige regels", tournament.OtherRules);
		AddField(embedFields, "Start op", FormatDate(tournament.StartAt));
		AddField(embedFields, "Registreren", FormatRegistrationPeriod(tournament.RegistrationStartAt, tournament.RegistrationEndAt));
		AddField(embedFields, "Matchen beginnen op", FormatDate(tournament.MatchesStartAt));
		AddField(embedFields, "Matchen eindigen op", FormatDate(tournament.EndAt));
		AddField(embedFields, "Minimum spelers vereist", tournament.MinPlayersCount > 0 ? tournament.MinPlayersCount.Value.ToString() : null);
		AddField(embedFields, "Prijsbeschrijving", tournament.PrizeDescription);
		AddField(embedFields, "Inschrijvingsgeld", FormatAmount(tournament.Fee));
		AddField(embedFields, "Winnaarsgeld", FormatAmount(tournament.WinnerAward));
		string? mediaUrl = tournament.MediaLinks.Select(link => link.Url).FirstOrDefault(url => !string.IsNullOrEmpty(url));
		AddField(embedFields, "Extra media link", mediaUrl == null ? null : "[" + mediaUrl.Replace('_', Constants.UNDERSCORE_REPLACEMENT_CHAR) + "](" + mediaUrl + ")");
		AddStageFields(embedFields, tournament.Stages);

		if (!string.IsNullOrEmpty(tournament.Rules) && !tournament.Rules.Equals(tournament.Description))
		{
			string rules = FitInField(tournament.Rules, embedFields);
			embedFields.Add(new EmbedField { Name = "Regels", Value = rules, Inline = true });
		}

		string description = FitInField(tournament.Description ?? string.Empty, embedFields);
		if (description.Length <= MaxFieldLength)
		{
			embedFields.Add(new EmbedField { Name = "Toernooi beschrijving", Value = description, Inline = false });
		}

		EmbedOptions embedOptions = new()
		{
			Title = titel,
			Fields = embedFields,
			ImageUrl = tournament.Logo?.Original ?? string.Empty,
		};
		await _messageService.CreateEmbed(channel, embedOptions);
	}

	private static void AddField(List<EmbedField> fields, string name, string? value)
	{
		if (!string.IsNullOrEmpty(value))
		{
			fields.Add(new EmbedField { Name = name, Value = value, Inline = true });
		}
	}

	private static string? FormatDate(DateTime? date)
	{
		return date.HasValue ? string.Join(' ', date.Value.ToLocalTime().ConvertToDate().Split(' ').Take(2)) : null;
	}

	private static string? FormatRegistrationPeriod(DateTime? start, DateTime? end)
	{
		if (!start.HasValue)
		{
			return null;
		}

		string period = "Vanaf\n" + FormatDate(start);
		return end.HasValue ? period + "\ntot\n" + FormatDate(end) : period;
	}

	private static string? FormatAmount(WotbTournamentAmount? amount)
	{
		if (amount == null || !(amount.Amount > 0))
		{
			return null;
		}

		return amount.Amount.ToString() + (!string.IsNullOrEmpty(amount.Currency) ? " (" + amount.Currency + ")" : string.Empty);
	}

	private static void AddStageFields(List<EmbedField> fields, List<WotbTournamentStage> stages)
	{
		if (stages.Count == 0)
		{
			return;
		}

		int hoogsteTier = stages.Max(stage => stage.MaxTier);
		int laagsteTier = stages.Min(stage => stage.MinTier);
		int bestOff = stages.Select(stage => stage.BattleLimit).FirstOrDefault(limit => limit > 0);
		string type = stages.Select(stage => stage.Type?.ToLowerInvariant() switch
		{
			"rr" => "Round robin",
			"se" => "Single elimination",
			"de" => "Double elimination",
			_ => string.Empty
		}).FirstOrDefault(name => name.Length > 0) ?? string.Empty;
		string state = stages.Select(stage => stage.State).FirstOrDefault(value => !string.IsNullOrEmpty(value))?.Replace('_', ' ') ?? string.Empty;

		AddField(fields, "Tiers", FormatTiers(laagsteTier, hoogsteTier));
		AddField(fields, "Type", type);
		AddField(fields, "Staat", state);
		AddField(fields, "Best of", bestOff > 0 ? bestOff.ToString() : null);
	}

	private static string? FormatTiers(int lowestTier, int highestTier)
	{
		if (highestTier <= 0)
		{
			return null;
		}

		return lowestTier == highestTier ? TierText.ToRoman(lowestTier) : TierText.ToRoman(lowestTier) + " tot " + TierText.ToRoman(highestTier);
	}

	/// <summary>
	/// Formats the text for an embed field. When it is too long, every section (a line ending with a colon and the lines up to the
	/// next empty line) is moved to a field of its own, and the rest of the text is returned.
	/// </summary>
	private static string FitInField(string text, List<EmbedField> fields)
	{
		string formatted = text.AdaptLink().AdaptToChat().AdaptMutlipleLines();
		if (formatted.Length <= MaxFieldLength)
		{
			return formatted;
		}

		StringBuilder remainder = new();
		string[] lines = text.Split('\n');
		int i = 0;
		while (i < lines.Length)
		{
			if (!lines[i].EndsWith(':'))
			{
				remainder.AppendLine(lines[i]);
				i++;
				continue;
			}

			int sectionEnd = FindSectionEnd(lines, i + 1);
			if (sectionEnd > i + 1)
			{
				StringBuilder section = new();
				foreach (string line in lines[(i + 1)..sectionEnd])
				{
					section.AppendLine(line);
				}
				fields.Add(new EmbedField { Name = lines[i].AdaptToChat(), Value = section.ToString().AdaptLink().AdaptToChat(), Inline = true });
			}
			i = sectionEnd; // Always after the heading, see FindSectionEnd.
		}

		return remainder.ToString().AdaptLink().AdaptToChat().AdaptMutlipleLines();
	}

	/// <summary>
	/// Returns the index after the last line of the section that starts at <paramref name="start"/>: the section always contains its first
	/// line and ends before the next empty line or at the end of the text.
	/// </summary>
	private static int FindSectionEnd(string[] lines, int start)
	{
		int end = start + 1;
		while (end < lines.Length && lines[end].Length != 0)
		{
			end++;
		}
		return Math.Min(end, lines.Length);
	}

	private async Task<string> GetOrganisator(IDiscordMessage message)
	{
		IReadOnlyList<IDiscordEmbed> embeds = message.Embeds;

		if (embeds.Count > 0)
		{
			DiscordEmbedField? organisatorField = embeds.SelectMany(embed => embed.Fields).FirstOrDefault(field => field.Name.ToLower().Equals("organisator"));
			return organisatorField != null ? organisatorField.Value : string.Empty;
		}

		if (message.Author != null)
		{
			IDiscordMember? member = await _userService.GetDiscordMember(message.Channel.Guild, message.Author.Id);

			if (member != null)
			{
				return member.DisplayName;
			}
		}

		return string.Empty;
	}

	public async Task<List<Tier>?> ReadTeams(IDiscordChannel channel, IDiscordMember member, string guildName, string[] parameters_as_in_hoeveelste_team)
	{
		if (Guard.ReturnIfNull(channel.Guild.GetChannel(_options.ChannelIds.TournamentSignUp), _logger, "Tournament Sign Up channel", out IDiscordChannel tournamentSignUpChannel) ||
			Guard.ReturnIfNull(channel.Guild.GetChannel(_options.ChannelIds.TournamentLog), _logger, "Tournament log channel", out IDiscordChannel tournamentLogChannel))
		{
			return [];
		}

		int? hoeveelste = await ParseSignUpMessageNumber(channel, member, guildName, parameters_as_in_hoeveelste_team);
		if (hoeveelste == null)
		{
			return null;
		}

		IDiscordMessage? theMessage = await GetSignUpMessage(tournamentSignUpChannel, hoeveelste.Value);
		if (theMessage == null)
		{
			_logger.LogInformation("Tournament sign-up message {Number} not found in {ChannelName}; no teams read.", hoeveelste.Value + 1, tournamentSignUpChannel.Name);
			await _messageService.SendMessage(channel, member, guildName, "**Dit bericht kon niet gevonden worden!**", MessageSeverity.Warning);
			return null;
		}

		if (theMessage.Author.Id.Equals(_options.BotUserId))
		{
			return await ReadTeamsFromLog(theMessage, tournamentLogChannel);
		}

		return await ReadTeamsFromReactions(tournamentSignUpChannel, theMessage);
	}

	/// <summary>
	/// Returns the zero-based position of the requested sign-up message (the first one by default), or tells why the parameters are invalid and returns null.
	/// </summary>
	private async Task<int?> ParseSignUpMessageNumber(IDiscordChannel channel, IDiscordMember member, string guildName, string[] parameters)
	{
		int hoeveelste = 1;
		string? error = null;

		if (parameters.Length > 1)
		{
			error = "**Je mag maar één cijfer meegeven!**";
		}
		else if (parameters.Length == 1 && !int.TryParse(parameters[0], out hoeveelste))
		{
			error = "**Je moet cijfer meegeven!**";
		}
		else if (hoeveelste > 100)
		{
			error = "**Het getal mag maximum 100 zijn!**";
		}
		else if (hoeveelste < 1)
		{
			error = "**Het getal moet groter zijn dan 0!**";
		}

		if (error != null)
		{
			await _messageService.SendMessage(channel, member, guildName, error, MessageSeverity.Warning);
			return null;
		}

		return hoeveelste - 1;
	}

	private async Task<IDiscordMessage?> GetSignUpMessage(IDiscordChannel tournamentSignUpChannel, int index)
	{
		try
		{
			IReadOnlyList<IDiscordMessage> messages = await tournamentSignUpChannel.GetMessagesAsync(index + 1);
			return messages.Count == index + 1 ? messages[index] : null;
		}
		catch (Exception ex)
		{
			_logger.LogError(ex, "Could not load messages from {ChannelName}.", tournamentSignUpChannel.Name);
			return null;
		}
	}

	/// <summary>
	/// Reads the teams from the sign-up log entries of the day the sign-up message was posted.
	/// </summary>
	private async Task<List<Tier>> ReadTeamsFromLog(IDiscordMessage signUpMessage, IDiscordChannel tournamentLogChannel)
	{
		IReadOnlyList<IDiscordMessage> logMessages = await tournamentLogChannel.GetMessagesAsync(100);
		Dictionary<DateTime, List<IDiscordMessage>> sortedMessages = _discordMessageUtils.SortMessages(logMessages);
		// The log dates are written in local time (see GenerateLogMessage), so compare in local time too.
		string signUpDate = signUpMessage.Timestamp.LocalDateTime.ConvertToDate();
		List<IDiscordMessage>? messagesOfTheDay = sortedMessages.FirstOrDefault(sMessage => sMessage.Key.ConvertToDate().Equals(signUpDate)).Value;
		List<Tier> tiers = [];

		if (messagesOfTheDay != null)
		{
			messagesOfTheDay.Sort((x, y) => x.Timestamp.CompareTo(y.Timestamp));
			foreach (IDiscordMessage logMessage in messagesOfTheDay)
			{
				AddLogEntry(tiers, logMessage.Content.Split(Constants.LOG_SPLIT_CHAR));
			}
		}
		else
		{
			_logger.LogDebug("The tournament log channel has no entries from {SignUpDate}, the day of the tournament sign-up message.", signUpDate);
		}

		tiers = EditWhenRedundance(tiers);
		tiers.Sort((x, y) => x.Index.CompareTo(y.Index));
		return tiers;
	}

	/// <summary>
	/// Adds the participant of a "date|Teams|name|tier emoji|organiser|user ID" log entry to the team of its tier.
	/// </summary>
	private void AddLogEntry(List<Tier> tiers, string[] splitted)
	{
		if (!splitted[1].ToLower().Equals("teams"))
		{
			return;
		}

		string tierEmoji = _discordMessageUtils.GetEmojiAsString(splitted[3]);
		Tier? team = tiers.Find(aTeam => aTeam.TierNummer.Equals(tierEmoji));
		ulong id = 0;
		if (splitted.Length > 5)
		{
			_ = ulong.TryParse(splitted[5], out id);
		}

		if (team == null)
		{
			team = new Tier
			{
				TierNummer = tierEmoji,
				Index = Emoj.GetIndex(tierEmoji),
				Organisator = ReadLoggedName(splitted[4])
			};
			tiers.Add(team);
		}

		team.AddDeelnemer(InGameName.Format(ReadLoggedName(splitted[2])), id);
	}

	/// <summary>
	/// The in-game name with the clan tag in a log entry, which holds the escaped display name.
	/// </summary>
	private static string ReadLoggedName(string loggedName)
	{
		return InGameName.FromDisplayName(loggedName.Replace("\\", string.Empty).Replace("\u200B", string.Empty));
	}

	/// <summary>
	/// Reads the teams of a sign-up message that was not posted by the bot, from its reactions.
	/// </summary>
	private async Task<List<Tier>> ReadTeamsFromReactions(IDiscordChannel tournamentSignUpChannel, IDiscordMessage signUpMessage)
	{
		Dictionary<IDiscordEmoji, List<IDiscordUser>> reactions = await _discordMessageUtils.SortReactions(signUpMessage);
		List<Tier> teams = [];

		foreach (KeyValuePair<IDiscordEmoji, List<IDiscordUser>> reaction in reactions)
		{
			int index = Emoj.GetIndex(_discordMessageUtils.GetEmojiAsString(reaction.Key.ToString()));
			if (index != 0)
			{
				Tier aTeam = new()
				{
					TierNummer = reaction.Key.ToString(),
					Index = index,
					Organisator = await GetSignUpAuthorName(signUpMessage)
				};
				foreach (ulong userId in reaction.Value.Select(user => user.Id))
				{
					IDiscordMember? participant = await tournamentSignUpChannel.Guild.GetMemberAsync(userId);
					aTeam.AddDeelnemer(InGameName.Format(participant, userId), userId);
				}
				teams.Add(aTeam);
			}
		}

		teams = EditWhenRedundance(teams);
		teams.Sort((x, y) => x.Index.CompareTo(y.Index));
		_logger.LogDebug("Read {TierCount} tier(s) from the reactions on sign-up message {SignUpMessageId}, which the bot did not post.", teams.Count, signUpMessage.Id);
		return teams;
	}

	private async Task<string> GetSignUpAuthorName(IDiscordMessage signUpMessage)
	{
		if (_discordClient.Guilds.TryGetValue(_options.ServerId, out IDiscordGuild? guild))
		{
			IDiscordMember? author = await _userService.GetDiscordMember(guild, signUpMessage.Author.Id);
			if (author != null)
			{
				return InGameName.Of(author);
			}
		}

		return "Niet gevonden";
	}

	private static List<Tier> EditWhenRedundance(List<Tier> teams)
	{
		if (teams.Count <= 1)
		{
			return teams;
		}

		return [.. teams.Select((team, index) => MarkParticipants(teams, team, index))];
	}

	/// <summary>
	/// Copies a team, marking its participants: bold when no other team has them, code-formatted when exactly one other team has them.
	/// </summary>
	private static Tier MarkParticipants(List<Tier> teams, Tier team, int teamIndex)
	{
		Tier newTeam = new();

		foreach (Tuple<ulong, string> participant in team.Deelnemers)
		{
			int amountFound = teams.Where((otherTeam, otherIndex) => otherIndex != teamIndex)
								   .SelectMany(otherTeam => otherTeam.Deelnemers)
								   .Count(otherParticipant => participant.Item1 == otherParticipant.Item1 && IsSamePlayer(participant.Item2, otherParticipant.Item2));

			if (amountFound == 0)
			{
				newTeam.AddDeelnemer("**" + participant.Item2 + "**", participant.Item1);
				newTeam.Uniekelingen.Add(participant.Item2);
			}
			else if (amountFound == 1)
			{
				newTeam.AddDeelnemer("`" + participant.Item2.Replace("\\", string.Empty) + "`", participant.Item1);
			}
			else
			{
				newTeam.AddDeelnemer(participant.Item2, participant.Item1);
			}
		}

		newTeam.MarkEditedWithRedundance();
		newTeam.Datum = team.Datum;
		newTeam.Organisator = team.Organisator;
		newTeam.TierNummer = team.TierNummer;
		newTeam.Index = team.Index;
		return newTeam;
	}

	public async Task<List<Tuple<ulong, string>>> GetIndividualParticipants(List<Tier> teams, IDiscordGuild guild)
	{
		List<Tuple<ulong, string>> participants = [];

		if (teams == null || teams.Count == 0)
		{
			return participants;
		}

		participants.Add(new Tuple<ulong, string>(0, teams[0].Organisator));

		foreach (Tuple<ulong, string> participant in teams.SelectMany(team => team.Deelnemers))
		{
			string name = await GetParticipantName(guild, participant);

			if (!IsListed(participants, participant))
			{
				participants.Add(new Tuple<ulong, string>(participant.Item1, name));
			}
		}

		return [.. participants.OrderBy(x => InGameName.PlayerNameOf(x.Item2))];
	}

	private async Task<string> GetParticipantName(IDiscordGuild guild, Tuple<ulong, string> participant)
	{
		string displayName = string.Empty;

		try
		{
			IDiscordMember? member = await guild.GetMemberAsync(participant.Item1);

			if (member != null && member.DisplayName != null && member.DisplayName.Length > 0)
			{
				displayName = member.DisplayName;
			}
		}
		catch (Exception ex)
		{
			// Expected when the participant left the server; the stored name is used instead.
			_logger.LogDebug(ex, "Member {UserId} not found; using the stored name {Name}.", participant.Item1, participant.Item2);
		}

		return string.IsNullOrEmpty(displayName) ? participant.Item2 : participant.Item2.RemoveSyntax();
	}

	private static bool IsListed(List<Tuple<ulong, string>> participants, Tuple<ulong, string> participant)
	{
		return participants.Exists(listed => (listed.Item1.Equals(participant.Item1) && participant.Item1 > 0) || IsSamePlayer(listed.Item2, participant.Item2));
	}

	/// <summary>
	/// Whether two names are of the same player, whatever the clan tag in front of them: a player can change clans between sign-ups.
	/// </summary>
	private static bool IsSamePlayer(string name, string otherName)
	{
		return InGameName.PlayerNameOf(name.RemoveSyntax()).Equals(InGameName.PlayerNameOf(otherName.RemoveSyntax()));
	}

	public bool CheckIfAllWithinRange(string[] tiers, int min, int max)
	{
		bool allWithinRange = true;
		for (int i = 0; i < tiers.Length; i++)
		{
			int temp = Convert.ToInt32(tiers[i]);
			if (temp < min || temp > max)
			{
				allWithinRange = false;
				break;
			}
		}
		return allWithinRange;
	}
	public async Task<List<string>?> GetMentions(List<Tuple<ulong, string>> memberList, ulong guildID)
	{
		IDiscordGuild guild = await _discordClient.GetGuildAsync(guildID);
		if (guild == null)
		{
			return null;
		}

		List<string> mentionList = [];
		foreach (Tuple<ulong, string> member in memberList)
		{
			mentionList.Add(await GetMention(guild, member.Item1, member.Item2));
		}
		return mentionList;
	}

	/// <summary>
	/// Mentions the member by ID, or else by in-game name; when neither is found, the name is shown with an @ in front of it.
	/// </summary>
	private static async Task<string> GetMention(IDiscordGuild guild, ulong id, string name)
	{
		if (id > 1)
		{
			IDiscordMember? member = await guild.GetMemberAsync(id);
			if (!string.IsNullOrEmpty(member?.Mention))
			{
				return member.Mention;
			}
		}

		string playerName = InGameName.PlayerNameOf(name);
		IReadOnlyCollection<IDiscordMember> usersList = await guild.GetAllMembersAsync();
		IDiscordMember? memberWithName = usersList.FirstOrDefault(memberItem => string.Equals(InGameName.PlayerNameOf(memberItem.DisplayName), playerName, StringComparison.OrdinalIgnoreCase));
		return !string.IsNullOrEmpty(memberWithName?.Mention) ? memberWithName.Mention : "@" + name;
	}
}
