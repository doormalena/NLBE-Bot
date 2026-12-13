namespace NLBE_Bot.Services;

using DSharpPlus.CommandsNext;
using DSharpPlus.CommandsNext.Attributes;
using DSharpPlus.Entities;
using DSharpPlus.Exceptions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NLBE_Bot;
using NLBE_Bot.Configuration;
using NLBE_Bot.Helpers;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Models;
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using WorldOfTanksBlitzApi;
using WorldOfTanksBlitzApi.Interfaces;
using WorldOfTanksBlitzApi.Models;

internal class BotCommands(IDiscordClient discordClient,
						   ILogger<BotCommands> logger,
						   IOptions<BotOptions> options,
						   IClanService clanService,
						   IBlitzstarsService handler,
						   IDiscordMessageUtils discordMessageUtils,
						   IBotState botState,
						   IAccountsRepository accountRepository,
						   IClansRepository clanRepository,
						   IUserService userService,
						   IMessageService messageService,
						   IMapService mapService,
						   ITournamentService tournamentService,
						   IHallOfFameService hallOfFameService,
						   IWeeklyEventService weeklyEventHandler) : BaseCommandModule
{
	private const string HofChannelNotFound = "**Hall Of Fame kanaal kon niet gevonden worden!**";
	private const string HofRestoreNotPossible = "**De Hall Of Fame kon niet hersteld worden: het mastery-replays kanaal of de bot zelf is niet gevonden.**";
	private const int HofConfirmationTimeoutInMinutes = 5;
	private const int MAX_NAME_LENGTH_IN_WOTB = 25;
	private const int MAX_TANK_NAME_LENGTH_IN_WOTB = 14;

	private readonly IDiscordClient _discordClient = discordClient ?? throw new ArgumentNullException(nameof(discordClient));
	private readonly ILogger<BotCommands> _logger = logger ?? throw new ArgumentNullException(nameof(logger));
	private readonly BotOptions _options = options?.Value ?? throw new ArgumentNullException(nameof(options));
	private readonly IBlitzstarsService _handler = handler ?? throw new ArgumentNullException(nameof(handler));
	private readonly IDiscordMessageUtils _discordMessageUtils = discordMessageUtils ?? throw new ArgumentNullException(nameof(discordMessageUtils));
	private readonly IBotState _botState = botState ?? throw new ArgumentNullException(nameof(botState));
	private readonly IAccountsRepository _accountRepository = accountRepository ?? throw new ArgumentNullException(nameof(accountRepository));
	private readonly IClansRepository _clanRepository = clanRepository ?? throw new ArgumentNullException(nameof(clanRepository));
	private readonly IMessageService _messageService = messageService ?? throw new ArgumentNullException(nameof(messageService));
	private readonly IMapService _mapService = mapService ?? throw new ArgumentNullException(nameof(mapService));
	private readonly IHallOfFameService _hallOfFameService = hallOfFameService ?? throw new ArgumentNullException(nameof(hallOfFameService));
	private readonly ITournamentService _tournamentService = tournamentService ?? throw new ArgumentNullException(nameof(tournamentService));
	private readonly IWeeklyEventService _weeklyEventHandler = weeklyEventHandler ?? throw new ArgumentNullException(nameof(weeklyEventHandler));
	private readonly IUserService _userService = userService ?? throw new ArgumentNullException(nameof(userService));
	private readonly IClanService _clanService = clanService ?? throw new ArgumentNullException(nameof(clanService));

	[Command("Tournament")]
	[Aliases("toernooi", "to", "toer", "t")]
	[Description("Creëert het aanmelden van een nieuw toernooi." +
		"Bijvoorbeeld:`" + Constants.Prefix + "toernooi \"Quick Tournament\" \"Morgen 20u\" 6 8 10`\n" +
		"`" + Constants.Prefix + "toernooi \"\" \"Morgen 20u\" 6 8 10` --> \"\" = Quick Tournament (is default waarde)")]
	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	public Task Tournament(CommandContext ctx, string type, string wanneer, params string[] tiers_gesplitst_met_spatie)
	{
		return HandleTournament(new CommandContextWrapper(ctx), type, wanneer, tiers_gesplitst_met_spatie);
	}

	internal async Task HandleTournament(IDiscordCommandContext ctx, string type, string wanneer, params string[] tiers_gesplitst_met_spatie)
	{
		await ExecuteIfAllowedAsync(ctx, async caller =>
		{
			if (Guard.ReturnIfNull(ctx.Guild.GetChannel(_options.ChannelIds.TournamentSignUp), _logger, "Tournament Sign Up channel", out IDiscordChannel tournamentSignUpChannel))
			{
				return;
			}

			await _messageService.ConfirmCommandExecuting(ctx.Message);
			if (tiers_gesplitst_met_spatie.Length > 0)
			{
				bool allInt = true;
				for (int i = 0; i < tiers_gesplitst_met_spatie.Length; i++)
				{
					try
					{
						_ = Convert.ToInt32(tiers_gesplitst_met_spatie[i]);
					}
					catch
					{
						allInt = false;
						break;
					}
				}
				if (allInt)
				{
					if (_tournamentService.CheckIfAllWithinRange(tiers_gesplitst_met_spatie, 1, 10))
					{
						List<DEF> deflist = [];
						DEF newDef1 = new()
						{
							Name = "Type",
							Value = (string.IsNullOrEmpty(type) ? "Quick Tournament" : type).AdaptToChat(),
							Inline = true
						};
						deflist.Add(newDef1);
						DEF newDef2 = new()
						{
							Name = "Wanneer?",
							Value = wanneer.AdaptToChat(),
							Inline = true
						};
						deflist.Add(newDef2);
						DEF newDef3 = new()
						{
							Name = "Organisator",
							Value = caller.DisplayName.AdaptToChat(),
							Inline = true
						};
						deflist.Add(newDef3);

						List<IDiscordEmoji> emojiList = [];
						for (int i = 0; i < tiers_gesplitst_met_spatie.Length; i++)
						{
							emojiList.Add(GetRequiredEmoji(Emoj.GetName(Convert.ToInt32(tiers_gesplitst_met_spatie[i]))));
						}

						EmbedOptions embedOptions = new()
						{
							Content = "@everyone",
							Title = "Toernooi",
							Fields = deflist,
							Emojis = emojiList
						};
						await _messageService.CreateEmbed(tournamentSignUpChannel, embedOptions);
						_logger.LogInformation("Tournament sign-up posted in {ChannelName}: {TournamentType}, {When}, tiers {Tiers}.",
							tournamentSignUpChannel.Name, string.IsNullOrEmpty(type) ? "Quick Tournament" : type, wanneer, string.Join(", ", tiers_gesplitst_met_spatie));
					}
					else
					{
						_logger.LogInformation("Tournament sign-up not posted: tiers {Tiers} are not between 1 and 10.", string.Join(", ", tiers_gesplitst_met_spatie));
						await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**De tiers moeten groter dan 0 en maximum 10 zijn!**");
					}
				}
				else
				{
					_logger.LogInformation("Tournament sign-up not posted: tiers {Tiers} are not numbers.", string.Join(", ", tiers_gesplitst_met_spatie));
					await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**Je moet als tiers getallen opgeven!**");
				}
			}
			else
			{
				_logger.LogInformation("Tournament sign-up not posted: no tiers given.");
				await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**Je moet minstens één tier geven!**");
			}
			await _messageService.ConfirmCommandExecuted(ctx.Message);
		});
	}

	[Command("Tournaments")]
	[Aliases("toernooien", "trn")]
	[Description("Geeft zowel de recente toernooien als de komende toernooien.")]
	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	public Task Tournaments(CommandContext ctx, params string[] optioneel_nummer)
	{
		return HandleTournaments(new CommandContextWrapper(ctx), optioneel_nummer);
	}

	internal async Task HandleTournaments(IDiscordCommandContext ctx, params string[] optioneel_nummer)
	{
		await ExecuteIfAllowedAsync(ctx, async caller =>
		{
			await _messageService.ConfirmCommandExecuting(ctx.Message);
			if (optioneel_nummer.Length <= 1)
			{
				bool isInt = true;
				int theNumber = 1;
				if (optioneel_nummer.Length > 0)
				{
					try
					{
						theNumber = Convert.ToInt32(optioneel_nummer[0]);
						if (theNumber <= 0)
						{
							isInt = false;
						}
					}
					catch
					{
						isInt = false;
					}
				}
				else
				{
					isInt = false;
				}
				theNumber--;
				List<WotbTournamentInfo> tournamentsList = await _tournamentService.InitialiseTournaments(true);
				_logger.LogInformation("Loaded {TournamentCount} Wargaming tournament(s).", tournamentsList.Count);
				if (isInt && theNumber >= tournamentsList.Count)
				{
					_logger.LogInformation("Tournament {Number} requested, but only {TournamentCount} tournament(s) are available.", theNumber + 1, tournamentsList.Count);
					await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**Er zijn maar " + tournamentsList.Count + " toernooien beschikbaar.**");
				}
				else if (isInt)
				{
					await _tournamentService.ShowTournamentInfo(ctx.Channel, tournamentsList[theNumber], (theNumber + 1) + (theNumber == 0 ? "ste" : "de") + " toernooi");
				}
				else
				{
					if (tournamentsList.Count > 0)
					{
						StringBuilder sb = new();
						for (int i = 0; i < tournamentsList.Count; i++)
						{
							WotbTournamentInfo tournament = tournamentsList[i];
							string tiers = string.Empty;
							if (tournament.Stages.Count > 0)
							{
								int laagste = tournament.Stages.Min(stage => stage.MinTier);
								int hoogste = tournament.Stages.Max(stage => stage.MaxTier);
								tiers = " -> Tier" + (hoogste != laagste ? "s" : "") + ": " + laagste + (laagste != hoogste ? " - " + hoogste : "");
							}
							string registrationStart = tournament.RegistrationStartAt?.ToLocalTime().ConvertToDate() ?? "?";
							string registrationEnd = tournament.RegistrationEndAt?.ToLocalTime().ConvertToDate() ?? "?";
							sb.AppendLine((i + 1) + ": " + tournament.Title + tiers + " -> Registraties: " + registrationStart + " - " + registrationEnd + "\n");
						}
						await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, sb.ToString());
					}
					else
					{
						await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**Geen enkel toernooi kon ingeladen worden.**");
					}
				}
			}
			else
			{
				_logger.LogInformation("Tournaments not shown: {ArgumentCount} values given, at most 1 allowed.", optioneel_nummer.Length);
				await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**Je mag maar 1 extra waarde meegeven.**");
			}
			await _messageService.ConfirmCommandExecuted(ctx.Message);
		});
	}

	[Command("Bonuscode")]
	[Aliases("bc", "boncode", "bonscode", "bonc", "bonuscod", "bonusco", "bonusc", "bonus", "bonu", "bon", "bo", "b")]
	[Description("Geeft de link om een bonuscode in te vullen (enkel nodig voor pc spelers, anderen kunnen dit via het spel doen).")]
	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	public Task BonusCode(CommandContext ctx)
	{
		return HandleBonusCode(new CommandContextWrapper(ctx));
	}

	internal async Task HandleBonusCode(IDiscordCommandContext ctx)
	{
		await ExecuteIfAllowedAsync(ctx, async caller =>
		{
			await _messageService.ConfirmCommandExecuting(ctx.Message);
			await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name,
				"**Redeem code:**\nhttps://eu.wargaming.net/shop/redeem/?utm_content=bonus-code&utm_source=global-nav&utm_medium=link&utm_campaign=wotb-portal");
			await _messageService.ConfirmCommandExecuted(ctx.Message);
		});
	}

	[Command("Tagteams")]
	[Aliases("tt", "tagt", "tagte", "tagtea", "tgt", "tgte", "tgtea", "tgteam", "tte", "ttea", "tteam")]
	[Description("Tagt alle gebruikers die zich voor het bepaalde toernooi aangemeld hebben.\n" +
		"Voer deze commando uit in het kanaal waar het bericht geplaatst moet worden. " +
		"De bot zal dan je commando verwijderen en zelf een bericht plaatsen met dezelfde inhoud en tagt de mensen die zich aangemeld hebben voor het toernooi.")]
	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	public Task TagTeams(CommandContext ctx, params string[] optioneel_wat_je_wilt_zeggen)
	{
		return HandleTagTeams(new CommandContextWrapper(ctx), optioneel_wat_je_wilt_zeggen);
	}

	internal async Task HandleTagTeams(IDiscordCommandContext ctx, params string[] optioneel_wat_je_wilt_zeggen)
	{
		await ExecuteIfAllowedAsync(ctx, async caller =>
		{
			await _messageService.ConfirmCommandExecuting(ctx.Message);
			//remove message
			await ctx.Channel.DeleteMessageAsync(ctx.Message);

			//execute rest of command
			List<Tier>? tiers = await _tournamentService.ReadTeams(ctx.Channel, caller, ctx.Guild.Name, ["1"]);
			if (tiers != null)
			{
				List<Tuple<ulong, string>> uniqueMemberList = await _tournamentService.GetIndividualParticipants(tiers, ctx.Guild);
				List<string>? mentionList = await _tournamentService.GetMentions(uniqueMemberList, ctx.Guild.Id);
				if (mentionList != null)
				{
					if (mentionList.Count > 0)
					{
						StringBuilder sb = new("**");
						bool firstTime = true;
						foreach (string gebruiker in mentionList)
						{
							if (firstTime)
							{
								firstTime = false;
							}
							else
							{
								sb.Append(' ');
							}
							sb.Append(gebruiker);
						}
						sb.Append("**");
						if (optioneel_wat_je_wilt_zeggen.Length > 0)
						{
							StringBuilder sbTekst = new();
							firstTime = true;
							foreach (string word in optioneel_wat_je_wilt_zeggen)
							{
								if (firstTime)
								{
									firstTime = false;
								}
								else
								{
									sbTekst.Append(' ');
								}
								sbTekst.Append(word);
							}
							sb.Append("\n\n");
							sb.Append(sbTekst);
						}
						await ctx.Channel.SendMessageAsync(sb.ToString());
						_logger.LogInformation("Tagged {ParticipantCount} tournament participant(s) in {ChannelName}.", mentionList.Count, ctx.Channel.Name);
					}
					else
					{
						_logger.LogInformation("No tournament participants to tag.");
						await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**Er konden geen mentions geladen worden.**");
					}
				}
				else
				{
					_logger.LogWarning("The mentions of the tournament participants could not be loaded.");
					await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**De mentions konden niet geladen worden.**");
				}
				//zet individuele spelers in lijst --> pas bot.getindividual... aan naar Tuple<ulong, string>
				//Maak een list van tags (op basis van ID, maar indien het niet gaad gewoon letterlijk #item2
			}
			else
			{
				_logger.LogWarning("Tagteams: the tournament teams could not be loaded.");
				await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**De teams konden niet geladen worden.**");
			}
		});
	}

	[Command("Teams")]
	[Aliases("te", "tea", "team")]
	[Description("Geeft de teams voor het gegeven toernooi." +
		"Bijvoorbeeld:`" + Constants.Prefix + "teams` --> geeft de teams van het meest recente bericht in Toernooi-aanmelden\n`" + Constants.Prefix + "teams 1` --> geeft de teams van het meest recente bericht in Toernooi-aanmelden\n`" + Constants.Prefix + "teams 2` --> geeft de teams van het 2de meest recente bericht in Toernooi-aanmelden")]
	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	public Task Teams(CommandContext ctx, params string[] optioneel_hoeveelste_toernooi_startende_vanaf_1_wat_de_recentste_voorstelt)
	{
		return HandleTeams(new CommandContextWrapper(ctx), optioneel_hoeveelste_toernooi_startende_vanaf_1_wat_de_recentste_voorstelt);
	}

	internal async Task HandleTeams(IDiscordCommandContext ctx, params string[] optioneel_hoeveelste_toernooi_startende_vanaf_1_wat_de_recentste_voorstelt)
	{
		await ExecuteIfAllowedAsync(ctx, async caller =>
		{
			await _messageService.ConfirmCommandExecuting(ctx.Message);
			List<Tier>? tiers = await _tournamentService.ReadTeams(ctx.Channel, caller, ctx.Guild.Name, optioneel_hoeveelste_toernooi_startende_vanaf_1_wat_de_recentste_voorstelt);
			if (tiers != null && tiers.Count > 0)
			{
				List<DEF> deflist = [];
				foreach (Tier aTier in tiers)
				{
					DEF def = new()
					{
						Inline = true,
						Name = "Tier " + aTier.TierNummer
					};
					int counter = 1;
					StringBuilder sb = new();
					foreach (Tuple<ulong, string> user in aTier.Deelnemers)
					{
						string tempName = string.Empty;
						if (aTier.IsEditedWithRedundance())
						{
							tempName = user.Item2;
						}
						else
						{
							try
							{
								IDiscordMember? tempMember = await ctx.Guild.GetMemberAsync(user.Item1);
								if (tempMember != null && !string.IsNullOrEmpty(tempMember.DisplayName))
								{
									tempName = tempMember.DisplayName;
								}
							}
							catch (Exception ex)
							{
								// Expected when the participant left the server; the stored name is used instead.
								_logger.LogDebug(ex, "Member {UserId} not found; using the stored name {Name}.", user.Item1, user.Item2);
							}

							if (string.IsNullOrEmpty(tempName))
							{
								tempName = user.Item2;
							}
						}
						sb.AppendLine(counter + ". " + tempName);
						counter++;
					}
					def.Value = sb.ToString();
					deflist.Add(def);
				}
				List<Tuple<ulong, string>> tempParticipants = await _tournamentService.GetIndividualParticipants(tiers, ctx.Guild);
				List<Tuple<ulong, string>> participants = tempParticipants.RemoveSyntax();
				if (tiers.Count > 1)
				{
					participants.Sort();
					participants.Reverse();
					StringBuilder sb = new();
					foreach (Tuple<ulong, string> participant in participants)
					{
						sb.AppendLine(participant.Item2);
					}
					DEF newDef = new()
					{
						Inline = true,
						Name = "Alle deelnemers (" + participants.Count + "):",
						Value = sb.ToString().AdaptToChat()
					};
					deflist.Add(newDef);
				}

				EmbedOptions embedOptions = new()
				{
					Title = "Teams",
					Description = tiers.Count > 0 ? "Organisator: " + tiers[0].Organisator : "Geen teams",
					Fields = deflist,
				};

				await _messageService.CreateEmbed(ctx.Channel, embedOptions);
				_logger.LogInformation("Teams shown: {TierCount} tier(s), {ParticipantCount} participant(s).", tiers.Count, participants.Count);
			}
			else if (tiers == null)
			{
				_logger.LogWarning("Teams: the tournament teams could not be loaded.");
				await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**De teams konden niet geladen worden.**");
			}
			else
			{
				_logger.LogInformation("Teams: the tournament has no participants yet.");
			}

			await _messageService.ConfirmCommandExecuted(ctx.Message);
		});
	}

	[Command("Poll")]
	[Aliases("p", "po", "pol")]
	[Description("Creëert een nieuwe poll." +
		"Bijvoorbeeld:`" + Constants.Prefix + "poll \"Een titel tussen aanhalingstekens indien er spaties zijn\" Vlaanderen :one: Wallonië :two:`\n`" + Constants.Prefix + "poll test de hemel :thumbsup: de hemel, de hel :thinking: de hel :thumbsdown:`")]
	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	public Task Poll(CommandContext ctx, string uitleg, params string[] opties_gesplitst_met_emoji_als_laatste_en_mag_met_spaties)
	{
		return HandlePoll(new CommandContextWrapper(ctx), uitleg, opties_gesplitst_met_emoji_als_laatste_en_mag_met_spaties);
	}

	internal async Task HandlePoll(IDiscordCommandContext ctx, string uitleg, params string[] opties_gesplitst_met_emoji_als_laatste_en_mag_met_spaties)
	{
		await ExecuteIfAllowedAsync(ctx, async caller =>
		{
			if (Guard.ReturnIfNull(ctx.Guild.GetChannel(_options.ChannelIds.Polls), _logger, "Polls channel", out IDiscordChannel pollChannel))
			{
				return;
			}

			await _messageService.ConfirmCommandExecuting(ctx.Message);

			List<DEF> deflist = [];
			Dictionary<string, DiscordEmoji> theList = [];
			List<IDiscordEmoji> emojiList = [];
			StringBuilder sb = new();
			for (int i = 0; i < opties_gesplitst_met_emoji_als_laatste_en_mag_met_spaties.Length; i++)
			{
				// Words of an option are not emojis; the emoji after them ends the option.
				IDiscordEmoji? emoji = _discordMessageUtils.GetDiscordEmoji(opties_gesplitst_met_emoji_als_laatste_en_mag_met_spaties[i]);

				if (emoji != null)
				{
					theList.Add(sb.ToString(), emoji.Inner);
					emojiList.Add(emoji);
					sb.Clear();
				}
				else
				{
					if (sb.Length > 0)
					{
						sb.Append(' ');
					}
					sb.Append(opties_gesplitst_met_emoji_als_laatste_en_mag_met_spaties[i]);
				}
			}
			foreach (KeyValuePair<string, DiscordEmoji> item in theList)
			{
				DEF def = new()
				{
					Inline = true,
					Name = item.Key.AdaptToChat(),
					Value = item.Value
				};
				deflist.Add(def);
			}

			EmbedOptions embedOptions = new()
			{
				Title = "Poll",
				Description = uitleg.AdaptToChat(),
				Fields = deflist,
				Emojis = emojiList,
			};
			await _messageService.CreateEmbed(pollChannel, embedOptions);
			_logger.LogInformation("Poll posted in {ChannelName} with {OptionCount} option(s): {Question}", pollChannel.Name, deflist.Count, uitleg);

			if (sb.Length > 0)
			{
				_logger.LogInformation("Poll text {Text} was ignored: an option must end with an emoji.", sb.ToString());
			}

			await _messageService.ConfirmCommandExecuted(ctx.Message);
		});
	}

	[Command("Deputypoll")]
	[Aliases("dp", "dpo", "dpol", "dpoll", "depoll", "deppoll", "depupoll", "deputpoll")]
	[Description("Creëert een nieuwe poll ivm de kandidaat/inactieve clanleden.\n\n" +
		"De mogelijke Tags zijn:\n`nlbe`\n`nlbe2`\n`all` (= algemene deputies rol)\n\n" +
		"De mogelijke ondewerwerpen zijn:\n`nieuw` (= indien er een nieuw kandidaat-clanclid is)\n`inactief` (= indien een clanclid inactief is)\n`overstap` (= indien clanlid van NLBE2 naar NLBE wilt overstappen)\n\n" +
		"De mogelijke reacties zijn:\n:thumbsup: = akkoord\n:thinking: = neutraal\n:thumbsdown: = Niet akkoord\n\n" +
		"Indien je opnieuw een naam mee geeft dan kan je kiezen uit:\n`ja`\n`stop`\nindien iets anders herhaalt hij het gewoon\n\nIndien je niet antwoord binnen de 30s dan stopt de bot gewoon met vragen en stopt hij ook met de commando verder uit te voeren.")]
	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	public Task DeputyPoll(CommandContext ctx, string tag, string subject, string speler_naam, params string[] optioneel_clan_naam_indien_nieuwe_kandidaat)
	{
		return HandleDeputyPoll(new CommandContextWrapper(ctx), tag, subject, speler_naam, optioneel_clan_naam_indien_nieuwe_kandidaat);
	}

	internal async Task HandleDeputyPoll(IDiscordCommandContext ctx, string tag, string subject, string speler_naam, params string[] optioneel_clan_naam_indien_nieuwe_kandidaat)
	{
		await ExecuteIfAllowedAsync(ctx, async caller =>
		{
			if (Guard.ReturnIfNull(ctx.Guild.GetChannel(_options.ChannelIds.Deputies), _logger, "Deputies channel", out IDiscordChannel deputiesChannel) ||
				Guard.ReturnIfNull(ctx.Guild.GetChannel(_options.ChannelIds.BotTest), _logger, "Bot Test channel", out IDiscordChannel botTestChannel) ||
				Guard.ReturnIfNull(ctx.Guild.GetChannel(_options.ChannelIds.DeputiesPolls), _logger, "Deputies Polls channel", out IDiscordChannel deputiesPollsChannel))
			{
				return;
			}

			// 3 reacties voorzien, :thumbsup: :thinking: :thumbsdown:
			await _messageService.ConfirmCommandExecuting(ctx.Message);

			if (ctx.Channel.Id.Equals(deputiesChannel.Id) || ctx.Channel.Id.Equals(botTestChannel.Id))
			{
				StringBuilder sb = new();
				for (int i = 0; i < optioneel_clan_naam_indien_nieuwe_kandidaat.Length; i++)
				{
					if (i > 0)
					{
						sb.Append(' ');
					}
					sb.Append(optioneel_clan_naam_indien_nieuwe_kandidaat[i]);
				}

				bool goodOption = true;
				IDiscordRole? deputiesNLBERole = ctx.Guild.GetRole(_options.RoleIds.DeputyNlbe);
				IDiscordRole? deputiesNLBE2Role = ctx.Guild.GetRole(_options.RoleIds.DeputyNlbe2);

				switch (tag.ToLower())
				{
					case "nlbe":
						tag = deputiesNLBERole != null ? deputiesNLBERole.Mention : "@Deputy-NLBE";
						break;
					case "nlbe2":
						tag = deputiesNLBE2Role != null ? deputiesNLBE2Role.Mention : "@Deputy-NLBE2";
						break;
					case "all":
						IDiscordRole? deputiesRole = ctx.Guild.GetRole(_options.RoleIds.Deputy);
						tag = "@Deputy";

						if (deputiesRole != null)
						{
							tag = deputiesRole.Mention;
						}
						else if (deputiesNLBERole != null && deputiesNLBE2Role != null)
						{
							tag = deputiesNLBERole.Mention + " " + deputiesNLBE2Role.Mention;
						}
						break;
					default:
						goodOption = false;
						break;
				}
				if (goodOption)
				{
					string originalWat = subject;
					switch (subject.ToLower())
					{
						case "nieuw":
							subject = "Er heeft zich een nieuwe kandidaat voor <clan> gemeld, <|>. Dit zijn zijn stats:\n<link>.\n\nGraag hieronder stemmen.";
							break;
						case "inactief":
							subject = "<|><clan> heeft zijn laatste battle gespeeld op <dd-mm-jjjj> en heeft de laatste 90 dagen **<90>** battles gespeeld.\nDeze speler sloot zich op <dd-mm-yyyy> aan in de clan.\nZullen we afscheid van hem nemen?\n\nGraag hieronder stemmen.";
							break;
						case "overstap":
							subject = "<|> zou graag willen overstappen van NLBE2 naar NLBE.\nGaan jullie hiermee akkoord?\n\nGraag hieronder stemmen.";
							break;
						default:
							goodOption = false;
							break;
					}
					if (goodOption)
					{
						bool hasAnswered = false;
						bool hasConfirmed = false;
						bool firstTime = true;

						WotbAccountInfo? account = null;

						while (true)
						{
							if (firstTime)
							{
								firstTime = false;
							}
							else
							{
								await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**Geef opnieuw een naam:**");
								IDiscordInteractivityExtension interactivityx = ctx.Client.GetInteractivity();
								IDiscordInteractivityResult<IDiscordMessage> messagex = await interactivityx.WaitForMessageAsync(x => x.Channel.Id == ctx.Channel.Id && x.Author.Id == ctx.User.Id);
								if (!messagex.TimedOut)
								{
									if (messagex.Result != null && messagex.Result.Content != null)
									{
										speler_naam = messagex.Result.Content;
									}
								}
								else
								{
									_logger.LogInformation("Deputy poll stopped: no new player name given in time.");
									await _messageService.SayNoResponse(ctx.Channel);
									break;
								}
							}
							account = await _userService.SearchPlayer(ctx.Channel, caller, ctx.User, ctx.Guild.Name, speler_naam);
							if (account != null)
							{
								await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**Is dit de gebruiker dat je zocht? ( ja / nee )**");
								IDiscordInteractivityExtension interactivity = ctx.Client.GetInteractivity();
								IDiscordInteractivityResult<IDiscordMessage> message = await interactivity.WaitForMessageAsync(x => x.Channel.Id == ctx.Channel.Id && x.Author.Id == ctx.User.Id);

								if (!message.TimedOut && message.Result != null && message.Result.Content != null)
								{
									if (message.Result.Content.ToLower().Equals("ja"))
									{
										hasAnswered = true;
										hasConfirmed = true;
										break;
									}
									else if (message.Result.Content.ToLower().Equals("stop"))
									{
										_logger.LogInformation("Deputy poll stopped by {Username}.", ctx.User.Username);
										hasAnswered = true;
										hasConfirmed = false;
										break;
									}
								}
								else
								{
									_logger.LogInformation("Deputy poll stopped: no confirmation of player {PlayerName} given in time.", account.Nickname);
									await _messageService.SayNoResponse(ctx.Channel);
									break;
								}
							}
							else
							{
								_logger.LogInformation("Deputy poll stopped: no WoTB player found for {PlayerName}.", speler_naam);
								break;
							}
						}

						if (hasAnswered && hasConfirmed)
						{
							goodOption = false;
							if (account != null)
							{
								if (account.Nickname != null)
								{
									if (account.Nickname.Length > 0)
									{
										WotbAccountClanInfo? accountClanInfo = await _clanRepository.GetAccountClanInfoAsync(account.AccountId);

										bool allGood = true;
										goodOption = true;
										string link = "www.blitzstars.com/player/eu/" + account.Nickname;
										subject = subject.Replace("<|>", "**" + account.Nickname.AdaptToChat() + "**");
										subject = subject.Replace("<link>", "[" + link + "](https://" + link + ")");
										if (account.LastBattleTime.HasValue)
										{
											subject = subject.Replace("<dd-mm-jjjj>", account.LastBattleTime.Value.Day + "-" + account.LastBattleTime.Value.Month + "-" + account.LastBattleTime.Value.Year);
										}
										if (accountClanInfo != null && accountClanInfo.JoinedAt.HasValue)
										{
											subject = subject.Replace("<dd-mm-yyyy>", accountClanInfo.JoinedAt.Value.Day + "-" + accountClanInfo.JoinedAt.Value.Month + "-" + accountClanInfo.JoinedAt.Value.Year);
										}
										int amountOfBattles90 = await _handler.Get90DayBattles(account.AccountId);
										subject = subject.Replace("<90>", amountOfBattles90.ToString());
										if (originalWat.ToLower().Equals("nieuw"))
										{
											if (sb.Length > 0)
											{
												subject = subject.Replace("<clan>", "**" + sb + "**");
											}
											else
											{
												_logger.LogInformation("Deputy poll not posted: no clan given for the new candidate {PlayerName}.", account.Nickname);
												await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**Je moet de clan meegeven waarin de speler wilt joinen!**");
												allGood = false;
											}
										}
										else
										{
											bool clanFound = false;
											if (accountClanInfo != null && accountClanInfo.Clan.Tag != null)
											{
												clanFound = true;
												subject = subject.Replace("<clan>", " van **" + accountClanInfo.Clan.Tag + "**");
											}
											if (!clanFound)
											{
												subject = subject.Replace("<clan>", string.Empty);
											}
										}
										if (allGood)
										{
											List<IDiscordEmoji> emojies = [];
											emojies.Add(GetRequiredEmoji(":thumbsup:"));
											emojies.Add(GetRequiredEmoji(":thinking:"));
											emojies.Add(GetRequiredEmoji(":thumbsdown:"));
											DiscordEmbedBuilder.EmbedAuthor author = new()
											{
												Name = caller.DisplayName,
												IconUrl = caller.AvatarUrl
											};
											EmbedOptions embedOptions = new()
											{
												Content = tag,
												Title = "Poll",
												Description = subject,
												Emojis = emojies,
												Author = author,
											};
											await _messageService.CreateEmbed(deputiesPollsChannel, embedOptions);
											_logger.LogInformation("Deputy poll ({Subject}) about {PlayerName} posted in {ChannelName}.", originalWat, account.Nickname, deputiesPollsChannel.Name);
										}
									}
								}
								else
								{
									goodOption = false;
								}
							}
							if (!goodOption)
							{
								_logger.LogWarning("Deputy poll not posted: the WoTB account found for {PlayerName} has no nickname.", speler_naam);
								await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**Kon de speler niet vinden.**");
							}
						}
					}
					else
					{
						_logger.LogInformation("Deputy poll not posted: unknown subject {Subject}.", originalWat);
						await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**Je hebt een verkeerde `Wat` meegegeven.**");
					}
				}
				else
				{
					_logger.LogInformation("Deputy poll not posted: unknown tag {Tag}.", tag);
					await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**Je hebt een verkeerde `Tag` meegegeven.**");
				}
			}
			else
			{
				_logger.LogInformation("Deputy poll not posted: used in {ChannelName} instead of the deputies channel.", ctx.Channel.Name);
				await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**Je mag deze commando enkel vanuit " + deputiesChannel.Mention + " uitvoeren!**");
			}
			await _messageService.ConfirmCommandExecuted(ctx.Message);
		});
	}

	[Command("Map")]
	[Aliases("m", "ma", "maps")]
	[Description("Laadt de map in de chat." +
		"Bijvoorbeeld:`" + Constants.Prefix + "map` --> geeft de lijst van mappen\n`" + Constants.Prefix + "map list` --> geeft de lijst van mappen\n`" + Constants.Prefix + "map mines` --> geeft de map \"Mines\"")]
	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	public Task MapLoader(CommandContext ctx, params string[] map)
	{
		return HandleMapLoader(new CommandContextWrapper(ctx), map);
	}

	internal async Task HandleMapLoader(IDiscordCommandContext ctx, params string[] map)
	{
		await ExecuteIfAllowedAsync(ctx, async caller =>
		{
			await _messageService.ConfirmCommandExecuting(ctx.Message);
			Dictionary<string, MapInfo> maps = await _mapService.GetAllMaps();

			StringBuilder sbMap = new();
			for (int i = 0; i < map.Length; i++)
			{
				if (i > 0)
				{
					sbMap.Append(' ');
				}
				sbMap.Append(map[i]);
			}
			if (sbMap.ToString().ToLower().Equals("list") || sbMap.Length == 0)
			{
				StringBuilder sb = new();

				foreach (KeyValuePair<string, MapInfo> map in maps)
				{
					sb.AppendLine(map.Value.Name);
				}

				EmbedOptions embedOptions = new()
				{
					Title = "Mappen",
					Description = sb.ToString(),
				};
				await _messageService.CreateEmbed(ctx.Channel, embedOptions);
			}
			else
			{
				MapInfo? map = maps.Values.FirstOrDefault(x => x.Name.Equals(sbMap.ToString(), StringComparison.OrdinalIgnoreCase));
				if (map == null)
				{
					_logger.LogInformation("Map {MapName} not found.", sbMap.ToString());
				}

				EmbedOptions embedOptions = map == null
					? new()
					{
						Title = "De map `" + sbMap.ToString() + "` kon niet gevonden worden."
					}
					: new()
					{
						Title = map.Name,
						ImageUrl = map.ImageUrl
					};

				await _messageService.CreateEmbed(ctx.Channel, embedOptions);
			}

			await _messageService.ConfirmCommandExecuted(ctx.Message);
		});
	}

	[Command("React")]
	[Aliases("reageer", "r", "re", "rea", "reag", "reage", "reagee")]
	[Description("Geeft een reactie op het gegeven bericht in het gegeven kanaal met de gegeven emoji." +
		"Bijvoorbeeld:`" + Constants.Prefix + "reageer toernooi-aanmelden 1 :two:`--> zorgt ervoor dat de bot in toernooi-aanmelden bij het meest recente bericht de emoji :two: zet\n`" + Constants.Prefix + "reageer polls 4 :tada:` --> zorgt ervoor dat de bot in polls bij het 4de meest recente bericht de emoji :tada: zet")]
	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	public Task Respond(CommandContext ctx, string naam_van_kanaal, int hoeveelste_bericht, string emoji)
	{
		return HandleRespond(new CommandContextWrapper(ctx), naam_van_kanaal, hoeveelste_bericht, emoji);
	}

	internal async Task HandleRespond(IDiscordCommandContext ctx, string naam_van_kanaal, int hoeveelste_bericht, string emoji)
	{
		await ExecuteIfAllowedAsync(ctx, async caller =>
		{
			// Confirm command start
			await _messageService.ConfirmCommandExecuting(ctx.Message);

			IEnumerable<IDiscordChannel> channels = ctx.Guild.Channels.Values;
			bool channelFound = false;

			foreach (IDiscordChannel channel in channels)
			{
				if (!channel.Name.Equals(naam_van_kanaal))
				{
					continue;
				}

				channelFound = true;
				IReadOnlyList<IDiscordMessage> xMessages = await channel.GetMessagesAsync(hoeveelste_bericht);

				if (xMessages.Count < hoeveelste_bericht)
				{
					_logger.LogInformation("Reaction not added: {ChannelName} has only {MessageCount} message(s), message {MessageNumber} requested.", naam_van_kanaal, xMessages.Count, hoeveelste_bericht);
				}

				for (int i = 0; i < xMessages.Count; i++)
				{
					if (i != hoeveelste_bericht - 1)
					{
						continue;
					}

					IDiscordEmoji? theEmoji = _discordMessageUtils.GetDiscordEmoji(emoji);

					if (theEmoji != null)
					{
						try
						{
							await xMessages[i].CreateReactionAsync(theEmoji);
							_logger.LogInformation("Added reaction {Emoji} to message {MessageNumber} in {ChannelName}.", emoji, hoeveelste_bericht, naam_van_kanaal);
							await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name,
								$"**Reactie({emoji}) van bericht({hoeveelste_bericht}) in kanaal({naam_van_kanaal}) is toegevoegd!**");
						}
						catch (Exception ex)
						{
							await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name,
								$"**Kon geen reactie({emoji}) toevoegen bij bericht({hoeveelste_bericht}) in kanaal({naam_van_kanaal})!**");
							_logger.LogWarning(ex,
								"Could not add reaction {Emoji} to message {MessageNumber} in {ChannelName}.",
								emoji, hoeveelste_bericht, naam_van_kanaal);
						}
					}
					else
					{
						_logger.LogInformation("Reaction not added: {Emoji} is not an emoji.", emoji);
						await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name,
							$"**De emoji({emoji}) geen bestaande emoji!**");
					}
				}
			}

			if (!channelFound)
			{
				_logger.LogInformation("Reaction not added: channel {ChannelName} not found.", naam_van_kanaal);
			}

			await _messageService.ConfirmCommandExecuted(ctx.Message);
		});
	}

	[Command("RemoveReaction")]
	[Aliases("verwijderreactie", "vr", "v", "ve", "ver", "verw", "verwi", "verwij", "verwijd", "verwijde", "verwijder", "verwijderr", "verwijderre", "verwijderrea", "verwijderreac", "verwijderreact", "verwijderreacti", "verwijdereactie")]
	[Description("Verwijdert een reactie van het gegeven bericht in het gegeven kanaal met de gegeven emoji." +
		"Bijvoorbeeld:`" + Constants.Prefix + "verwijderreactie toernooi-aanmelden 1 :two:`--> zorgt ervoor dat de bot in toernooi-aanmelden bij het meest recente bericht de emoji :two: verwijdert\n`" + Constants.Prefix + "verwijderreactie polls 4 :tada:` --> zorgt ervoor dat de bot in polls bij het 4de meest recente bericht de emoji :tada: verwijdert")]
	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	public Task RemoveResponse(CommandContext ctx, string naam_van_kanaal, string hoeveelste_bericht, string emoji)
	{
		return HandleRemoveResponse(new CommandContextWrapper(ctx), naam_van_kanaal, hoeveelste_bericht, emoji);
	}

	internal async Task HandleRemoveResponse(IDiscordCommandContext ctx, string naam_van_kanaal, string hoeveelste_bericht, string emoji)
	{
		await ExecuteIfAllowedAsync(ctx, async caller =>
		{
			if (Guard.ReturnIfNull(ctx.Guild.GetChannel(_options.ChannelIds.Log), _logger, "Log channel", out IDiscordChannel logChannel))
			{
				return;
			}

			await _messageService.ConfirmCommandExecuting(ctx.Message);
			int hoeveelste = -1;
			bool goodNumber = true;
			try
			{
				hoeveelste = Convert.ToInt32(hoeveelste_bericht);
			}
			catch
			{
				goodNumber = false;
			}
			if (hoeveelste > 0)
			{
				hoeveelste--;
				IEnumerable<IDiscordChannel> channels = ctx.Guild.Channels.Values;
				bool channelFound = false;
				foreach (IDiscordChannel channel in from IDiscordChannel channel in channels
													where channel.Name.Equals(naam_van_kanaal)
													select channel)
				{
					channelFound = true;
					IReadOnlyList<IDiscordMessage> zMessages = await channel.GetMessagesAsync(hoeveelste + 1);
					IReadOnlyList<IDiscordUser> userReactionsFromTheEmoji = [];
					IDiscordEmoji? theEmoji = _discordMessageUtils.GetDiscordEmoji(emoji);

					if (theEmoji != null)
					{
						try
						{
							userReactionsFromTheEmoji = await zMessages[hoeveelste].GetReactionsAsync(theEmoji);
							await zMessages[hoeveelste].DeleteReactionsEmojiAsync(theEmoji);
							_logger.LogInformation("Removed reaction {Emoji} ({ReactionCount} user(s)) from message {MessageNumber} in {ChannelName}.", emoji, userReactionsFromTheEmoji.Count, hoeveelste + 1, naam_van_kanaal);
							await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**Reactie(" + emoji + ") van bericht(" + (hoeveelste + 1) + ") in kanaal(" + naam_van_kanaal + ") is verwijderd!**");
						}
						catch (Exception ex)
						{
							await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**Kon reactie(" + emoji + ") van bericht(" + (hoeveelste + 1) + ") in kanaal(" + naam_van_kanaal + ") niet verwijderen!**");
							_logger.LogWarning(ex, "Could not remove reaction {Emoji} from message {MessageNumber} in {ChannelName}.", emoji, hoeveelste + 1, naam_van_kanaal);
						}
						if (channel.Id == options.Value.ChannelIds.TournamentSignUp)
						{
							List<IDiscordMessage> messages = [];
							try
							{
								IReadOnlyList<IDiscordMessage> xMessages = await channel.GetMessagesAsync(hoeveelste + 1);
								foreach (IDiscordMessage message in xMessages)
								{
									messages.Add(message);
								}
							}
							catch (Exception ex)
							{
								_logger.LogWarning(ex, "Could not load the messages of {ChannelName} to update the tournament log.", channel.Name);
							}

							if (messages.Count != hoeveelste + 1)
							{
								_logger.LogInformation("Tournament log not updated: message {MessageNumber} not found in {ChannelName}.", hoeveelste + 1, channel.Name);
							}
							else
							{
								IDiscordMessage theMessage = messages[hoeveelste];
								if (theMessage != null)
								{
									if (theMessage.Author.Id.Equals(_options.BotUserId))
									{
										IReadOnlyList<IDiscordMessage> logMessages = await logChannel.GetMessagesAsync(100);
										Dictionary<DateTime, List<IDiscordMessage>> sortedMessages = _discordMessageUtils.SortMessages(logMessages);
										foreach (KeyValuePair<DateTime, List<IDiscordMessage>> sMessage in sortedMessages)
										{
											string xdate = theMessage.Timestamp.ConvertToDate();
											string ydate = sMessage.Key.ConvertToDate();
											if (xdate.Equals(ydate))
											{
												List<IDiscordMessage> messagesToDelete = [];
												sMessage.Value.Sort((x, y) => x.Inner.Timestamp.CompareTo(y.Inner.Timestamp));
												foreach (IDiscordMessage discMessage in sMessage.Value)
												{
													string[] splitted = discMessage.Content.Split(Constants.LOG_SPLIT_CHAR);
													if (splitted[1].ToLower().Equals("teams"))
													{
														//splitted[2] = naam speler
														foreach (IDiscordUser user in userReactionsFromTheEmoji)
														{
															IDiscordMember? tempMemberByUser = await ctx.Guild.GetMemberAsync(user.Id);
															if (tempMemberByUser != null && tempMemberByUser.DisplayName.Equals(splitted[2]) && _discordMessageUtils.GetEmojiAsString(theEmoji.ToString()).Equals(_discordMessageUtils.GetEmojiAsString(splitted[3])))
															{
																messagesToDelete.Add(discMessage);
															}
														}
													}
												}
												foreach (IDiscordMessage toDeleteMessage in messagesToDelete)
												{
													await toDeleteMessage.DeleteAsync();
												}
												_logger.LogInformation("Removed {Count} matching tournament log entries.", messagesToDelete.Count);

												if (messagesToDelete.Count > 0)
												{
													await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**In de log werden er ook aanpassingen gedaan om het teams commando up-to-date te houden.**");
												}
												break;
											}
										}
									}
								}
								else
								{
									await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**Het bericht kon niet gevonden worden!**");
								}
							}
						}
					}
					else
					{
						_logger.LogInformation("Reaction not removed: {Emoji} is not an emoji.", emoji);
						await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**Het gegeven emoji is geen bestaande emoji!**");
					}

					break;
				}

				if (!channelFound)
				{
					_logger.LogInformation("Reaction not removed: channel {ChannelName} not found.", naam_van_kanaal);
					await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**Kanaal kon niet gevonden worden.**");
				}
			}
			else
			{
				_logger.LogInformation("Reaction not removed: {MessageNumber} is not a valid message number.", hoeveelste_bericht);
				if (goodNumber)
				{
					await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**Dat getal is te klein, het moet groter dan 0 zijn!**");
				}
				else
				{
					await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**Dat getal is geen bruikbaar getal!**");
				}
			}
			await _messageService.ConfirmCommandExecuted(ctx.Message);
		});
	}

	[Command("Help")]
	[Aliases("h", "he", "hel")]
	[Description("Geeft alle commando's of geeft uitleg voor het gegeven commando." +
		"Bijvoorbeeld:`" + Constants.Prefix + "help`\n`" + Constants.Prefix + "help teams`")]
	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	public Task Help(CommandContext ctx, params string[] optioneel_commando)
	{
		return HandleHelp(new CommandContextWrapper(ctx), optioneel_commando);
	}

	internal async Task HandleHelp(IDiscordCommandContext ctx, params string[] optioneel_commando)
	{
		await ExecuteIfAllowedAsync(ctx, async caller =>
		{
			await _messageService.ConfirmCommandExecuting(ctx.Message);
			if (optioneel_commando.Length == 0)
			{
				StringBuilder sb = new();
				IEnumerable<IDiscordCommand> commands = ctx.CommandsNext.RegisteredCommands.Values;
				List<string> commandoList = [];
				foreach (IDiscordCommand command in from IDiscordCommand command in commands
													where !commandoList.Contains(command.Name) && HasPermission(caller, command)
													select command)
				{
					commandoList.Add(command.Name);
					sb.AppendLine(command.Name);
				}

				List<DEF> deflist = [];
				DEF newDef1 = new()
				{
					Inline = true,
					Name = "Commando's",
					Value = sb.ToString()
				};
				deflist.Add(newDef1);
				EmbedOptions embedOptions = new()
				{
					Title = "Help",
					Description = "Versie: `" + Constants.Version + "`",
					Fields = deflist
				};
				await _messageService.CreateEmbed(ctx.Channel, embedOptions);
			}
			else if (optioneel_commando.Length == 1)
			{
				IReadOnlyDictionary<string, IDiscordCommand> commands = ctx.CommandsNext.RegisteredCommands;
				bool commandFound = false;
				foreach (KeyValuePair<string, IDiscordCommand> command in from KeyValuePair<string, IDiscordCommand> command in commands
																		  where command.Key.ToLower().Equals(optioneel_commando[0].ToLower())
																		  select command)
				{
					commandFound = true;
					List<DEF> deflist = [];
					DEF newDef1 = new()
					{
						Inline = true,
						Name = "Commando",
						Value = command.Value.Name
					};
					deflist.Add(newDef1);
					if (command.Value.Overloads.Count > 0)
					{
						StringBuilder overloadSB = new();
						bool firstTime = true;
						foreach (CommandArgument argument in command.Value.Overloads[0].Arguments)
						{
							if (firstTime)
							{
								firstTime = false;
							}
							else
							{
								overloadSB.Append(' ');
							}
							StringBuilder argumentName;
							if (argument.Name.Contains("optioneel_"))
							{
								string[] splitted = argument.Name.Split("__");
								argumentName = new("[" + splitted[0].Replace('_', ' ').Replace("optioneel_", string.Empty) + "]");
								if (splitted.Length > 1)
								{
									for (int i = 1; i < splitted.Length; i++)
									{
										argumentName.Append(" (" + splitted[i].Replace('_', ' ') + ")");
									}
								}
							}
							else
							{
								argumentName = new("(" + argument.Name + ")");
							}
							overloadSB.Append(argumentName.Replace("optioneel", "OPTIONEEL").Replace('_', ' '));
						}
						if (overloadSB.Length > 0)
						{
							DEF newDef2 = new()
							{
								Inline = true,
								Name = "Argument" + (command.Value.Overloads[0].Arguments.Count > 1 ? "en" : ""),
								Value = overloadSB.ToString()
							};
							deflist.Add(newDef2);
						}
					}

					if (command.Value.Aliases.Count > 0)
					{
						StringBuilder aliasSB = new();
						bool firstTime = true;
						foreach (string alias in command.Value.Aliases)
						{
							if (firstTime)
							{
								firstTime = false;
							}
							else
							{
								aliasSB.Append(", ");
							}
							aliasSB.Append(alias);
						}
						if (aliasSB.Length > 0)
						{
							DEF newDef2 = new()
							{
								Inline = true,
								Name = "Alias" + (command.Value.Aliases.Count > 1 ? "sen" : ""),
								Value = aliasSB.ToString()
							};
							deflist.Add(newDef2);
						}
					}

					if (!string.IsNullOrEmpty(command.Value.Description))
					{
						DEF newDef3 = new()
						{
							Inline = true,
							Name = "Omschrijving"
						};
						if (command.Value.Description.Contains("Bijvoorbeeld:"))
						{
							DEF newDef4 = new()
							{
								Inline = true,
								Name = "Bijvoorbeeld"
							};
							string[] splitted = command.Value.Description.Split("Bijvoorbeeld:");
							newDef3.Value = splitted[0];
							newDef4.Value = splitted[1];
							deflist.Add(newDef4);
						}
						else
						{
							newDef3.Value = command.Value.Description;
						}
						deflist.Add(newDef3);
					}

					EmbedOptions embedOptions = new()
					{
						Title = "Help voor `" + command.Key + "`",
						Fields = deflist,
					};
					await _messageService.CreateEmbed(ctx.Channel, embedOptions);
					break;
				}

				if (!commandFound)
				{
					_logger.LogInformation("Help not shown: command {CommandName} does not exist.", optioneel_commando[0]);
					await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**Kan info voor " + optioneel_commando[0] + " niet vinden omdat deze commando niet bestaat!**");
				}
			}
			else
			{
				_logger.LogInformation("Help not shown: {ArgumentCount} values given, at most 1 allowed.", optioneel_commando.Length);
				await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**Te veel parameters! Max 1 parameter!**");
			}
			await _messageService.ConfirmCommandExecuted(ctx.Message);
		});
	}

	[Command("Ignore")]
	[Description("Negeert alle commando's behalve deze commando zelf tot de gebruiker dit weer inschakelt. Indien \"event\" of \"events\" als parameter meegegeven wordt, negeert hij de events. Je kan de events met dezelfde commando terug inschakelen.")]
	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	public Task Ignore(CommandContext ctx, params string[] options)
	{
		return HandleIgnore(new CommandContextWrapper(ctx), options);
	}

	public async Task HandleIgnore(IDiscordCommandContext ctx, params string[] options)
	{
		await ExecuteIfAllowedAsync(ctx, async caller =>
		{
			await _messageService.ConfirmCommandExecuting(ctx.Message);

			bool ignoreEvents = false;

			if (options.Length > 0 && options[0].Contains("event", StringComparison.OrdinalIgnoreCase))
			{
				ignoreEvents = true;
			}

			if (ignoreEvents)
			{
				_botState.IgnoreEvents = !_botState.IgnoreEvents;
				_logger.LogWarning("Events are now {State} by {Username}.", _botState.IgnoreEvents ? "ignored" : "handled again", caller?.Username);
				await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**NLBE-Bot (`v " + Constants.Version + "`) negeert nu de events" + (_botState.IgnoreEvents ? "" : " niet meer") + "!**");
			}
			else
			{
				_botState.IgnoreCommands = !_botState.IgnoreCommands;
				_logger.LogWarning("Commands are now {State} by {Username}.", _botState.IgnoreCommands ? "ignored" : "handled again", caller?.Username);
				await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**NLBE-Bot (`v " + Constants.Version + "`) negeert nu de commando's" + (_botState.IgnoreCommands ? "" : " niet meer") + "!**");
			}

			await _messageService.ConfirmCommandExecuted(ctx.Message);
		});
	}

	[Command("User")]
	[Aliases("gebruiker", "speler", "spele", "spel", "spe", "sp", "s", "g", "ge", "geb", "gebr", "gebru", "gebrui", "gebruik", "gebruike", "gbruiker", "gbruikr", "gbrkr")]
	[Description("Geeft info over een speler.\n-i --> op ID zoeken (zoekt ook buiten de discord server)\nAnders zoekt de bot op basis van de originele gebruikersnamen van de personen in deze server." +
		"Bijvoorbeeld:`" + Constants.Prefix + "gebruiker 1`\n`" + Constants.Prefix + "gebruiker sjt`")]
	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	public Task Player(CommandContext ctx, params string[] optioneel_zoeken_op_id__zoekterm)
	{
		return HandlePlayer(new CommandContextWrapper(ctx), optioneel_zoeken_op_id__zoekterm);
	}

	public async Task HandlePlayer(IDiscordCommandContext ctx, params string[] optioneel_zoeken_op_id__zoekterm)
	{
		await ExecuteIfAllowedAsync(ctx, async caller =>
		{
			await _messageService.ConfirmCommandExecuting(ctx.Message);
			string searchTerm = "";
			string conditie = "";
			List<string> temp = GetSearchTermAndCondition(optioneel_zoeken_op_id__zoekterm);
			if (temp[0] != string.Empty)
			{
				searchTerm = temp[0];
			}
			conditie = temp[1];
			int aantalGebruikers = 0;
			if (searchTerm.ToLower().Contains('i'))
			{
				bool isInt = false;
				ulong tempID = 0;
				try
				{
					tempID = Convert.ToUInt64(conditie);
					isInt = true;
				}
				catch
				{
					isInt = false;
				}
				if (isInt)
				{
					bool found = false;
					bool error = false;
					try
					{
						IDiscordUser discordUser = await _discordClient.GetUserAsync(tempID);
						if (discordUser != null)
						{
							await _userService.ShowMemberInfo(ctx.Channel, discordUser);
							found = true;
						}
					}
					catch (NotFoundException ex)
					{
						_logger.LogDebug("Discord reported no user with ID {Id}: {Reason}", tempID, ex.Message); // Reported as not found below.
					}
					catch (Exception ex)
					{
						error = true;
						_logger.LogError(ex, "Something went wrong while showing the memberInfo for ID {Id} in guild {GuildName}.", tempID, ctx.Guild.Name);
						await _messageService.SaySomethingWentWrong(ctx.Channel, caller, ctx.Guild.Name);
					}
					if (!found && !error)
					{
						_logger.LogInformation("User not shown: no Discord user with ID {Id}.", tempID);
						await _messageService.SayNoResults(ctx.Channel, "**Gebruiker met ID `" + conditie + "` kon niet gevonden worden!**");
					}
				}
				else
				{
					_logger.LogInformation("User not shown: ID {Id} is not a number.", conditie);
					await _messageService.SayMustBeNumber(ctx.Channel);
				}
			}
			else
			{
				IReadOnlyCollection<IDiscordMember> members = await ctx.Guild.GetAllMembersAsync();
				aantalGebruikers = members.Count;
				List<IDiscordMember> foundMemberList = [];
				foundMemberList.AddRange(from IDiscordMember member in members
										 where (member.Username.ToLower() + "#" + member.Discriminator).Contains(conditie, StringComparison.OrdinalIgnoreCase)
										 select member);
				if (foundMemberList.Count > 1)
				{
					StringBuilder sbFound = new();
					for (int i = 0; i < foundMemberList.Count; i++)
					{
						sbFound.AppendLine(i + 1 + ". `" + foundMemberList[i].Username + "#" + foundMemberList[i].Discriminator.ToString() + "`");
					}
					if (sbFound.Length < 1024)
					{
						IDiscordMessage? discMessage = await _messageService.SayMultipleResults(ctx.Channel, sbFound.ToString());
						IDiscordInteractivityExtension interactivity = ctx.Client.GetInteractivity();
						IDiscordInteractivityResult<IDiscordMessage> message = await interactivity.WaitForMessageAsync(x => x.Channel.Id == ctx.Channel.Id && x.Author.Id == ctx.User.Id);
						if (!message.TimedOut)
						{
							bool isInt = false;
							int number = -1;
							try
							{
								number = Convert.ToInt32(message.Result.Content);
								isInt = true;
							}
							catch
							{
								isInt = false;
							}
							if (isInt)
							{
								if (number > 0 && number <= foundMemberList.Count)
								{
									await _userService.ShowMemberInfo(ctx.Channel, foundMemberList[number - 1]);
								}
								else if (number > foundMemberList.Count)
								{
									_logger.LogInformation("User not shown: choice {Choice} is not in the list of {MatchCount} users.", number, foundMemberList.Count);
									await _messageService.SayNumberTooBig(ctx.Channel);
								}
								else if (1 > number)
								{
									_logger.LogInformation("User not shown: choice {Choice} is not in the list of {MatchCount} users.", number, foundMemberList.Count);
									await _messageService.SayNumberTooSmall(ctx.Channel);
								}
							}
							else
							{
								_logger.LogInformation("User not shown: choice {Choice} is not a number.", message.Result.Content);
								await _messageService.SayMustBeNumber(ctx.Channel);
							}
						}
						else if (discMessage != null)
						{
							List<IDiscordEmoji> reacted = [];
							for (int i = 1; i <= 10; i++)
							{
								IDiscordEmoji? emoji = _discordMessageUtils.GetDiscordEmoji(Emoj.GetName(i));
								if (emoji != null)
								{
									IReadOnlyList<IDiscordUser> users = await discMessage.GetReactionsAsync(emoji);
									reacted.AddRange(from IDiscordUser user in users
													 where user.Id.Equals(ctx.User.Id)
													 select emoji);
								}
							}

							if (reacted.Count == 1)
							{
								int index = Emoj.GetIndex(_discordMessageUtils.GetEmojiAsString(reacted[0].Name));
								if (index > 0 && index <= foundMemberList.Count)
								{
									await _userService.ShowMemberInfo(ctx.Channel, foundMemberList[index - 1]);
								}
								else
								{
									_logger.LogInformation("User not shown: the clicked emoji is not one of the {MatchCount} options.", foundMemberList.Count);
									await ctx.Channel.SendMessageAsync("**Dat was geen van de optionele emoji's!**");
								}
							}
							else if (reacted.Count > 1)
							{
								_logger.LogInformation("User not shown: {ReactionCount} emojis clicked instead of 1.", reacted.Count);
								await ctx.Channel.SendMessageAsync("**Je mocht maar 1 reactie geven!**");
							}
							else
							{
								_logger.LogInformation("User not shown: no choice made from {MatchCount} matches for {SearchTerm}.", foundMemberList.Count, conditie);
								await _messageService.SayNoResponse(ctx.Channel);
							}
						}
						else
						{
							_logger.LogInformation("User not shown: no choice made from {MatchCount} matches for {SearchTerm}.", foundMemberList.Count, conditie);
							await _messageService.SayNoResponse(ctx.Channel);
						}
					}
					else
					{
						_logger.LogInformation("User not shown: too many matches ({MatchCount}) for {SearchTerm}.", foundMemberList.Count, conditie);
						await _messageService.SayBeMoreSpecific(ctx.Channel);
					}
				}
				else if (foundMemberList.Count == 1)
				{
					await _userService.ShowMemberInfo(ctx.Channel, foundMemberList[0]);
				}
				else if (foundMemberList.Count == 0)
				{
					_logger.LogInformation("User not shown: no match for {SearchTerm} among {MemberCount} members.", conditie, aantalGebruikers);
					await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**Gebruiker(**`" + conditie.Replace("\\", string.Empty) + "`**) kon niet gevonden worden! (In een lijst van " + aantalGebruikers + " gebruikers)**");
				}
			}
			await _messageService.ConfirmCommandExecuted(ctx.Message);
		});
	}

	[Command("UserList")]
	[Aliases("gebruikerslijst", "gl")]
	[Description("Geeft alle members van de server als format: username#discriminator.\n-u --> username\n-d --> discriminator\n-n --> nickname\n-! --> not\n-b --> geeft bijnamen ipv standaard format (enkel voor de weergave, niet voor de filtering)\n-o --> sorteert op datum van creatie van WarGaming account (de niet gevonden accounts sorteert ie alfabetisch)\n-c --> sorteert op clanjoindatum (de niet gevonden accounts sorteert ie alfabetisch)"
	+ "Bijvoorbeeld:\n`" + Constants.Prefix + "gl -n [NLBE]` --> geeft alle leden waarbij \"[NLBE]\" in de bijnaam voorkomt (die dus de NLBE rol hebben)\n" +
		"`" + Constants.Prefix + "gl -n!u [NLBE]` --> geeft de gebruikers waarbij \"[NLBE]\" niet in de gebruikersnaam voorkomt maar wel in de bijnaam\n" +
		"`" + Constants.Prefix + "gl -!n [NLBE` --> geeft alle leden waarbij \"[NLBE\" niet in de bijnaam voorkomt (dus de personen die niet in een NLBE clan zitten)\n" +
		"`" + Constants.Prefix + "gl -d 98` --> geeft alle leden waarbij de discriminator \"98\" bevat\n" +
		"`" + Constants.Prefix + "gl -nu [NLBE]` --> geeft alle leden waarvan zowel de gebruikersnaam als de bijnaam \"[NLBE]\" bevat\n" +
		"`" + Constants.Prefix + "gl -!nu [NLBE]` --> geeft de leden waarbij \"[NLBE]\" noch in de gebruikersnaam noch in de bijnaam voorkomt" +
		"`" + Constants.Prefix + "gl -on [NLBE]` --> geeft de leden waarbij \"[NLBE]\" in de bijnaam voorkomt en sorteert dit op de creatie van het WG account")]
	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	public Task PlayerList(CommandContext ctx, params string[] optioneel_optie_met_als_default_ud__waarde)
	{
		return HandlePlayerList(new CommandContextWrapper(ctx), optioneel_optie_met_als_default_ud__waarde);
	}

	internal async Task HandlePlayerList(IDiscordCommandContext ctx, params string[] optioneel_optie_met_als_default_ud__waarde)
	{
		await ExecuteIfAllowedAsync(ctx, async caller =>
		{
			await _messageService.ConfirmCommandExecuting(ctx.Message);
			const int COLUMNS = 3;
			List<string> temp = GetSearchTermAndCondition(optioneel_optie_met_als_default_ud__waarde);
			bool optionGiven = temp[0] != string.Empty;
			string searchTerm = optionGiven ? temp[0] : "ud";
			string conditie = temp[1].Split('*')[0];

			if (optionGiven && !IsValidUserListOption(searchTerm))
			{
				_logger.LogInformation("User list not shown: option {Option} does not exist.", searchTerm);
				await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**Oei! De parameter waarop gezocht moet worden (`" + searchTerm + "`) bestaat niet!**");
				await _messageService.ConfirmCommandExecuted(ctx.Message);
				return;
			}

			IReadOnlyCollection<IDiscordMember> members = await ctx.Guild.GetAllMembersAsync();
			List<IDiscordMember> memberList = [.. members.Where(member => MatchesUserListFilter(member, searchTerm, conditie, optionGiven))];
			bool usersFound = memberList.Count > 0;
			string sortedBy;

			if (searchTerm.Contains('o') || searchTerm.Contains('c'))
			{
				bool byAccountCreation = searchTerm.Contains('o');
				sortedBy = byAccountCreation ? "Creatie WG account" : "Clanjoindatum";
				memberList = await SortByAccountDateAsync(ctx, caller, memberList, byAccountCreation, searchTerm.Contains('b'));
			}
			else
			{
				sortedBy = "alfabetisch";
				memberList = searchTerm.Contains('b') ? [.. memberList.OrderBy(p => p.DisplayName)] : [.. memberList.OrderBy(p => p.Username)];
			}

			int amountOfMembers = memberList.Count;
			List<DEF> deflist = amountOfMembers > 0 ? _userService.ListInMemberEmbed(COLUMNS, memberList, searchTerm) : [];

			EmbedOptions embedOptions = new()
			{
				Title = "Gebruikerslijst [" + ctx.Guild.Name.AdaptToChat() + ": " + members.Count + "] (Gevonden: " + amountOfMembers + ") " + "(Gesorteerd: " + sortedBy + ")",
				Description = usersFound ? string.Empty : "Geen gebruikers gevonden die voldoen aan de zoekterm!",
				Fields = usersFound ? deflist : []
			};
			await _messageService.CreateEmbed(ctx.Channel, embedOptions);
			_logger.LogInformation("User list shown: {MatchCount} of {MemberCount} members match {SearchTerm} (option {Option}).", amountOfMembers, members.Count, conditie, searchTerm);
			await _messageService.ConfirmCommandExecuted(ctx.Message);
		});
	}

	/// <summary>
	/// An option of <c>nlbe userlist</c> starts with <c>-</c> and only uses the letters the help describes.
	/// </summary>
	private static bool IsValidUserListOption(string option)
	{
		const string AllowedLetters = "udnboc!";
		string letters = option.TrimStart('-');
		return option.StartsWith('-') && letters.Length > 0 && letters.All(c => AllowedLetters.Contains(char.ToLowerInvariant(c)));
	}

	/// <summary>
	/// Without an option the search term must occur in <c>username#discriminator</c>. With an option it must occur in every field it
	/// names (<c>u</c> username, <c>d</c> discriminator, <c>n</c> nickname); after <c>!</c> it must not occur in the fields that follow.
	/// </summary>
	private static bool MatchesUserListFilter(IDiscordMember member, string option, string condition, bool optionGiven)
	{
		if (!optionGiven)
		{
			return (member.Username + "#" + member.Discriminator).Contains(condition, StringComparison.OrdinalIgnoreCase);
		}

		bool negate = false;

		foreach (char letter in option.TrimStart('-').ToLowerInvariant())
		{
			string? field = letter switch
			{
				'u' => member.Username,
				'd' => member.Discriminator,
				'n' => member.DisplayName,
				_ => null
			};

			if (letter == '!')
			{
				negate = true;
			}
			else if (field != null && field.Contains(condition, StringComparison.OrdinalIgnoreCase) == negate)
			{
				return false;
			}
		}

		return true;
	}

	/// <summary>
	/// Sorts members by the creation date of their WoTB account or the date they joined their clan, most recent first. Members whose
	/// account or date is not found follow alphabetically.
	/// </summary>
	private async Task<List<IDiscordMember>> SortByAccountDateAsync(IDiscordCommandContext ctx, IDiscordMember caller, List<IDiscordMember> memberList, bool byAccountCreation, bool byNickname)
	{
		List<(DateTime Date, IDiscordMember Member)> dated = [];
		List<IDiscordMember> dateNotFound = [];

		foreach (IDiscordMember member in memberList)
		{
			DateTime? date = await GetAccountDateAsync(ctx, caller, member, byAccountCreation);

			if (date.HasValue)
			{
				dated.Add((date.Value, member));
			}
			else
			{
				dateNotFound.Add(member);
			}
		}

		IEnumerable<IDiscordMember> notFoundSorted = byNickname ? dateNotFound.OrderBy(p => p.DisplayName) : dateNotFound.OrderBy(p => p.Username);
		return [.. dated.OrderByDescending(item => item.Date).Select(item => item.Member), .. notFoundSorted];
	}

	private async Task<DateTime?> GetAccountDateAsync(IDiscordCommandContext ctx, IDiscordMember caller, IDiscordMember member, bool byAccountCreation)
	{
		string playerName = UserService.SplitClanTag(member.DisplayName).PlayerName;
		IReadOnlyList<WotbAccountListItem> searchResults = await _accountRepository.SearchByNameAsync(SearchType.Exact, playerName);
		WotbAccountListItem? account = searchResults.FirstOrDefault(result => string.Equals(result.Nickname, playerName, StringComparison.OrdinalIgnoreCase));

		if (account == null)
		{
			return null;
		}

		try
		{
			if (byAccountCreation)
			{
				WotbAccountInfo? accountInfo = await _accountRepository.GetByIdAsync(account.AccountId);
				return accountInfo?.CreatedAt;
			}

			WotbAccountClanInfo? accountClanInfo = await _clanRepository.GetAccountClanInfoAsync(account.AccountId);
			return accountClanInfo?.JoinedAt;
		}
		catch (Exception ex)
		{
			_logger.LogWarning(ex, "Could not load the account details of {PlayerName} ({AccountId}) for the user list.", account.Nickname, account.AccountId);
			await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**Kon gegevens niet nakijken bij **`" + account.Nickname.Replace("\\", string.Empty) + "`** met als ID **`" + account.AccountId + "`");
			return null;
		}
	}

	[Command("Clan")]
	[Aliases("c", "cl", "cla")]
	[Description("Geeft info over de clan.")]
	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	public Task Clan(CommandContext ctx, string clan_naam)
	{
		return HandleClan(new CommandContextWrapper(ctx), clan_naam);
	}

	internal async Task HandleClan(IDiscordCommandContext ctx, string name)
	{
		await ExecuteIfAllowedAsync(ctx, async caller =>
		{
			await _messageService.ConfirmCommandExecuting(ctx.Message);

			WotbClanListItem? clan = await _clanService.SearchForClan(ctx.Channel, caller, ctx.Guild.Name, name, false, ctx.User);
			WotbClanInfo? clanInfo = clan != null ? await _clanRepository.GetByIdAsync(clan.ClanId) : null;

			if (clanInfo != null)
			{
				await _clanService.ShowClanInfo(ctx.Channel, clanInfo);
			}
			else
			{
				LogClanNotShown("Clan", name, clan);
				await _messageService.SayNoResults(ctx.Channel, "Geen clan gevonden met deze naam");
			}

			await _messageService.ConfirmCommandExecuted(ctx.Message);
		});
	}

	[Command("Clanmembers")]
	[Aliases("cm", "clanm", "clanme", "clanmem", "clanmembe", "clanmember")]
	[Description("Geeft spelers van de clan.\n-s --> duid discordmembers aan\n-d --> sorteren op laatst actief")]
	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	public Task ClanMembers(CommandContext ctx, params string[] optioneel_discordmembers_aanduiden_en_of_sorteren_op_laatst_actief__clan_naam)
	{
		return HandleClanMembers(new CommandContextWrapper(ctx), optioneel_discordmembers_aanduiden_en_of_sorteren_op_laatst_actief__clan_naam);
	}

	internal async Task HandleClanMembers(IDiscordCommandContext ctx, params string[] optioneel_discordmembers_aanduiden_en_of_sorteren_op_laatst_actief__clan_naam)
	{
		await ExecuteIfAllowedAsync(ctx, async caller =>
		{
			await _messageService.ConfirmCommandExecuting(ctx.Message);
			string searchTerm = "";
			string conditie = "";
			List<string> temp = GetSearchTermAndCondition(optioneel_discordmembers_aanduiden_en_of_sorteren_op_laatst_actief__clan_naam);
			if (temp[0] != string.Empty)
			{
				searchTerm = temp[0];
			}
			conditie = temp[1];

			WotbClanListItem? clan = await _clanService.SearchForClan(ctx.Channel, caller, ctx.Guild.Name, conditie, true, ctx.User);
			WotbClanInfo? clanInfo = clan != null ? await _clanRepository.GetByIdAsync(clan.ClanId, true) : null;

			if (clan != null && clanInfo != null)
			{
				List<WotbClanMember> playersList = !searchTerm.Contains('d') ? [.. clanInfo.Members.OrderBy(p => p.AccountName.ToLower())] : clanInfo.Members;

				List<DEF> defList = await _userService.ListInPlayerEmbed(3, playersList, searchTerm, ctx.Guild);
				string sorting = "alfabetisch";
				if (searchTerm.Contains('d'))
				{
					sorting = "laatst actief";
				}
				EmbedOptions embedOptions = new()
				{
					Title = "Clanmembers van [" + clan.Tag.AdaptToChat() + "] (Gevonden: " + clan.MembersCount + ") (Gesorteerd: " + sorting + ")",
					Fields = defList
				};
				await _messageService.CreateEmbed(ctx.Channel, embedOptions);
			}
			else
			{
				LogClanNotShown("Clan members", conditie, clan);
				await _messageService.SayNoResults(ctx.Channel, "Geen clan gevonden met deze naam");
			}
			await _messageService.ConfirmCommandExecuted(ctx.Message);
		});
	}

	private void LogClanNotShown(string what, string searchTerm, WotbClanListItem? clan)
	{
		if (clan == null)
		{
			_logger.LogInformation("{What} not shown: no clan found for {SearchTerm}.", what, searchTerm);
		}
		else
		{
			_logger.LogInformation("{What} not shown: the details of clan {ClanTag} ({ClanId}) could not be loaded.", what, clan.Tag, clan.ClanId);
		}
	}

	[Command("PlayerInfo")]
	[Aliases("spelerinfo", "si")]
	[Description("Geeft wotb info van een account.\n-i --> zoekt op spelerID")]
	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	public Task PlayerInfo(CommandContext ctx, params string[] optioneel_zoeken_op_ID__ign_naam)
	{
		return HandlePlayerInfo(new CommandContextWrapper(ctx), optioneel_zoeken_op_ID__ign_naam);
	}

	internal async Task HandlePlayerInfo(IDiscordCommandContext ctx, params string[] optioneel_zoeken_op_ID__ign_naam)
	{
		await ExecuteIfAllowedAsync(ctx, async caller =>
		{
			await _messageService.ConfirmCommandExecuting(ctx.Message);
			// -i --> zoek op ID
			List<string> temp = GetSearchTermAndCondition(optioneel_zoeken_op_ID__ign_naam);
			string searchTerm = temp[0];
			string conditie = temp[1];

			if (searchTerm.Contains('i'))
			{
				await ShowPlayerById(ctx, caller, conditie);
			}
			else
			{
				await _userService.SearchPlayer(ctx.Channel, caller, ctx.User, ctx.Guild.Name, conditie);
			}
			await _messageService.ConfirmCommandExecuted(ctx.Message);
		});
	}

	private async Task ShowPlayerById(IDiscordCommandContext ctx, IDiscordMember caller, string conditie)
	{
		if (!long.TryParse(conditie, out long id))
		{
			_logger.LogInformation("Player info not shown: {Id} is not an ID.", conditie);
			await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**Geef een ID!**");
			return;
		}

		try
		{
			WotbAccountInfo? account = await _accountRepository.GetByIdAsync(id);
			if (account == null)
			{
				_logger.LogInformation("Player info not shown: no player with ID {Id}.", id);
				await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**GebruikersID (`" + id + "`) kon niet gevonden worden!**");
			}
			else
			{
				await _userService.ShowMemberInfo(ctx.Channel, account);
			}
		}
		catch (Exception ex)
		{
			await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**GebruikersID (`" + id + "`) kon niet gevonden worden!**");
			_logger.LogError(ex, "User with ID {Id} could not be found or loaded.", id);
		}
	}

	[Command("ResetHOF")]
	[Aliases("res", "rese", "rest", "rst", "rset", "reset")]
	[Description("Verwijdert alle opgeslagen replays in de Hall Of Fame.")]
	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	public Task ResetHof(CommandContext ctx)
	{
		return HandleResetHof(new CommandContextWrapper(ctx));
	}

	internal async Task HandleResetHof(IDiscordCommandContext ctx)
	{
		await ExecuteIfAllowedAsync(ctx, async caller =>
		{
			if (Guard.ReturnIfNull(ctx.Guild.GetChannel(_options.ChannelIds.HallOfFame), _logger, "Hall Of Fame channel", out IDiscordChannel hallOfFameChannel))
			{
				await _messageService.SaySomethingWentWrong(ctx.Channel, caller, ctx.Guild.Name, HofChannelNotFound);
				return;
			}

			await _messageService.ConfirmCommandExecuting(ctx.Message);

			bool noErrors = true;
			List<Tuple<int, IDiscordMessage>> tiersFound = [];
			try
			{
				IReadOnlyList<IDiscordMessage> messages = await hallOfFameChannel.GetMessagesAsync(100);

				foreach (IDiscordMessage message in messages)
				{
					if (!message.Pinned && message.Embeds != null && message.Embeds.Count > 0)
					{
						for (int i = 1; i <= 10; i++)
						{
							bool containsItem = false;
							foreach (var _ in from IDiscordEmbed embed in message.Embeds
											  where embed.Title != null && embed.Title.Contains(GetRequiredEmoji(Emoj.GetName(i)).ToString())
											  select new
											  {
											  })
							{
								tiersFound.Add(new Tuple<int, IDiscordMessage>(i, message));
								containsItem = true;
								break;
							}

							if (containsItem)
							{
								break;
							}
						}
					}
				}
			}
			catch (Exception ex)
			{
				_logger.LogError(ex, "Error while getting the Hall Of Fame messages.");
				noErrors = false;
			}
			if (noErrors)
			{
				_logger.LogInformation("Resetting the Hall of Fame: found {TierMessageCount} existing tier message(s).", tiersFound.Count);

				if (await _hallOfFameService.CreateOrCleanHOFMessages(hallOfFameChannel, tiersFound))
				{
					_logger.LogInformation("Hall of Fame reset.");
					await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**De Hall Of Fame is gereset!**");
				}
				else
				{
					await _messageService.SaySomethingWentWrong(ctx.Channel, caller, ctx.Guild.Name, "**De Hall Of Fame kon de berichten niet resetten!**");
				}
			}
			else
			{
				await _messageService.SaySomethingWentWrong(ctx.Channel, caller, ctx.Guild.Name, "**De Hall Of Fame kon niet gereset worden door een interne reden!**");
			}

			await _messageService.ConfirmCommandExecuted(ctx.Message);
		});
	}

	[Command("MigrateHOF")]
	[Aliases("migreerhof")]
	[Description("Plaatst de Hall Of Fame berichten opnieuw als deze bot, zodat ze weer aangepast kunnen worden. Nodig nadat de bot vervangen is. " +
				 "Daarna worden de resultaten met een HOF-positie die niet in de HOF staan toegevoegd, en worden gemiste replays alsnog gecontroleerd. " +
				 "Toont eerst een voorbeeld; pas na het antwoord 'ja' wordt er iets aangepast.")]
	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	public Task MigrateHof(CommandContext ctx)
	{
		return HandleMigrateHof(new CommandContextWrapper(ctx));
	}

	internal async Task HandleMigrateHof(IDiscordCommandContext ctx)
	{
		await ExecuteIfAllowedAsync(ctx, async caller =>
		{
			await _messageService.ConfirmCommandExecuting(ctx.Message);

			if (await ConfirmHofMigration(ctx, caller))
			{
				await MigrateAndRestoreHof(ctx, caller);
			}

			await _messageService.ConfirmCommandExecuted(ctx.Message);
		});
	}

	/// <summary>
	/// Shows what <c>nlbe migratehof</c> would change, without changing anything, and waits for the caller to confirm it.
	/// </summary>
	/// <returns><c>true</c> when the caller confirmed; <c>false</c> when there is nothing to do, or it was not confirmed in time.</returns>
	private async Task<bool> ConfirmHofMigration(IDiscordCommandContext ctx, IDiscordMember caller)
	{
		HofMigrationPreview? migration = await _hallOfFameService.PreviewMigration(ctx.Guild);

		if (migration == null)
		{
			await _messageService.SaySomethingWentWrong(ctx.Channel, caller, ctx.Guild.Name, HofChannelNotFound);
			return false;
		}

		HofRestoreResult? restore = await _hallOfFameService.RestoreMissingEntries(ctx.Guild, preview: true);

		if (restore == null)
		{
			await _messageService.SaySomethingWentWrong(ctx.Channel, caller, ctx.Guild.Name, HofRestoreNotPossible);
			return false;
		}

		if (!HofMigrationText.HasChanges(migration, restore))
		{
			_logger.LogInformation("Hall of Fame migration not needed: nothing to repost or restore.");
			await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**Er is niets te migreren of te herstellen: de Hall Of Fame is bijgewerkt.**");
			return false;
		}

		await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, HofMigrationText.Preview(migration, restore, HofConfirmationTimeoutInMinutes));
		IDiscordInteractivityResult<IDiscordMessage> reply = await ctx.Channel.GetNextMessageAsync(ctx.User, TimeSpan.FromMinutes(HofConfirmationTimeoutInMinutes));

		if (reply.TimedOut || !string.Equals(reply.Result?.Content?.Trim(), HofMigrationText.ConfirmationWord, StringComparison.OrdinalIgnoreCase))
		{
			_logger.LogInformation("Hall of Fame migration cancelled: {Username} did not confirm the preview.", caller.Username);
			await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**Geannuleerd: er is niets aangepast.**");
			return false;
		}

		_logger.LogInformation("Hall of Fame migration confirmed by {Username}.", caller.Username);
		return true;
	}

	private async Task MigrateAndRestoreHof(IDiscordCommandContext ctx, IDiscordMember caller)
	{
		// The Hall of Fame can only be restored once this bot can edit all tier messages. When reposting them fails, the
		// exception ends the command before the restore.
		int? reposted = await _hallOfFameService.MigrateHOFMessages(ctx.Guild);

		if (reposted == null)
		{
			await _messageService.SaySomethingWentWrong(ctx.Channel, caller, ctx.Guild.Name, HofChannelNotFound);
			return;
		}

		string migrated = reposted == 0
			? "**Alle Hall Of Fame berichten zijn al van deze bot.**"
			: $"**{reposted} Hall Of Fame bericht(en) opnieuw geplaatst!**";
		await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, migrated);

		HofRestoreResult? restored = await _hallOfFameService.RestoreMissingEntries(ctx.Guild);

		if (restored == null)
		{
			await _messageService.SaySomethingWentWrong(ctx.Channel, caller, ctx.Guild.Name, HofRestoreNotPossible);
		}
		else
		{
			await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, HofMigrationText.Summary(restored));
		}
	}

	[Command("RemovePlayerHOF")]
	[Aliases("verwijderspelerhof")]
	[Description("Verwijdert een bepaalde persoon van de HOF. (Hoofdlettergevoelig)")]
	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	public Task RemovePlayerFromHOF(CommandContext ctx, string naam)
	{
		return HandleRemovePlayerFromHOF(new CommandContextWrapper(ctx), naam);
	}

	internal async Task HandleRemovePlayerFromHOF(IDiscordCommandContext ctx, string naam)
	{
		await ExecuteIfAllowedAsync(ctx, async caller =>
		{
			if (Guard.ReturnIfNull(ctx.Guild.GetChannel(_options.ChannelIds.HallOfFame), _logger, "Hall Of Fame channel", out IDiscordChannel hallOfFameChannel))
			{
				await _messageService.SaySomethingWentWrong(ctx.Channel, caller, ctx.Guild.Name, HofChannelNotFound);
				return;
			}

			await _messageService.ConfirmCommandExecuting(ctx.Message);
			bool foundAtLeastOnce = false;
			naam = naam.Replace(Constants.UNDERSCORE_REPLACEMENT_CHAR, '_');
			naam = naam.Replace('_', Constants.UNDERSCORE_REPLACEMENT_CHAR);

			IReadOnlyList<IDiscordMessage> messages = await hallOfFameChannel.GetMessagesAsync(100);
			for (int i = 1; i <= 10; i++)
			{
				List<IDiscordMessage> tempTierMessages = _hallOfFameService.GetTierMessages(i, messages);
				foreach (IDiscordMessage message in tempTierMessages)
				{
					bool playerRemoved = false;
					List<Tuple<string, List<TankHof>>> tupleList = _hallOfFameService.ConvertHOFMessageToTupleListAsync(message, i);
					if (tupleList != null)
					{
						List<Tuple<string, List<TankHof>>> tempTupleList = [];
						for (int j = 0; j < tupleList.Count; j++)
						{
							if (tupleList[j].Item2 != null)
							{
								List<TankHof> tempTupleListItem2 = [];
								for (int k = 0; k < tupleList[j].Item2.Count; k++)
								{
									if (!tupleList[j].Item2[k].Speler.Equals(naam))
									{
										tempTupleListItem2.Add(tupleList[j].Item2[k]);
									}
									else
									{
										playerRemoved = true;
									}
								}
								if (tempTupleListItem2.Count > 0)
								{
									tempTupleList.Add(new Tuple<string, List<TankHof>>(tempTupleListItem2[0].Tank, tempTupleListItem2));
								}
							}
						}
						tupleList = tempTupleList;
					}
					if (playerRemoved && tupleList != null)
					{
						if (!foundAtLeastOnce)
						{
							foundAtLeastOnce = true;
						}
						await _hallOfFameService.EditHOFMessage(message, tupleList);
						_logger.LogInformation("Removed {PlayerName} from the tier {Tier} Hall of Fame.", naam, i);
						await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**" + naam + " werd verwijdert uit tier " + _discordMessageUtils.GetDiscordEmoji(Emoj.GetName(i)) + "**");
					}
				}
			}

			if (!foundAtLeastOnce)
			{
				_logger.LogInformation("{PlayerName} does not appear in the Hall of Fame; nothing removed.", naam);
				await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**Persoon met `" + naam + "` als naam komt niet voor in de HOF.**");
			}
			await _messageService.ConfirmCommandExecuted(ctx.Message);
		});
	}

	[Command("RenamePlayerHOF")]
	[Aliases("hernoemspelerhof")]
	[Description("Verandert de naam in de HOF naar een andere naam. (Hoofdlettergevoelig)")]
	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	public Task RenamePlayerHOF(CommandContext ctx, string oldName, string niewe_naam)
	{
		return HandleRenamePlayerHOF(new CommandContextWrapper(ctx), oldName, niewe_naam);
	}

	internal async Task HandleRenamePlayerHOF(IDiscordCommandContext ctx, string oldName, string niewe_naam)
	{
		await ExecuteIfAllowedAsync(ctx, async caller =>
		{
			if (Guard.ReturnIfNull(ctx.Guild.GetChannel(_options.ChannelIds.HallOfFame), _logger, "Hall Of Fame channel", out IDiscordChannel hallOfFameChannel))
			{
				await _messageService.SaySomethingWentWrong(ctx.Channel, caller, ctx.Guild.Name, HofChannelNotFound);
				return;
			}

			await _messageService.ConfirmCommandExecuting(ctx.Message);
			bool foundAtLeastOnce = false;
			oldName = oldName.Replace(Constants.UNDERSCORE_REPLACEMENT_CHAR, '_');
			oldName = oldName.Replace('_', Constants.UNDERSCORE_REPLACEMENT_CHAR);
			niewe_naam = niewe_naam.Replace('_', Constants.UNDERSCORE_REPLACEMENT_CHAR);

			IReadOnlyList<IDiscordMessage> messages = await hallOfFameChannel.GetMessagesAsync(100);
			for (int i = 1; i <= 10; i++)
			{
				List<IDiscordMessage> tempTierMessages = _hallOfFameService.GetTierMessages(i, messages);
				foreach (IDiscordMessage message in tempTierMessages)
				{
					bool nameChanged = false;
					List<Tuple<string, List<TankHof>>> tupleList = _hallOfFameService.ConvertHOFMessageToTupleListAsync(message, i);
					foreach (TankHof tankHofItem in from Tuple<string, List<TankHof>> tupleItem in tupleList
													where tupleItem.Item2 != null
													from TankHof tankHofItem in tupleItem.Item2
													where tankHofItem.Speler.Equals(oldName)
													select tankHofItem)
					{
						nameChanged = true;
						tankHofItem.Speler = niewe_naam;
					}
					if (nameChanged)
					{
						foundAtLeastOnce = true;
						await _hallOfFameService.EditHOFMessage(message, tupleList);
						_logger.LogInformation("Renamed {OldName} to {NewName} in the tier {Tier} Hall of Fame.", oldName, niewe_naam, i);
						await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**" + oldName + " werd verandert naar " + niewe_naam + " in tier " + _discordMessageUtils.GetDiscordEmoji(Emoj.GetName(i)) + "**");
					}
				}
			}

			if (!foundAtLeastOnce)
			{
				_logger.LogInformation("{OldName} does not appear in the Hall of Fame; nothing renamed.", oldName);
				await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**Persoon met `" + oldName + "` als naam komt niet voor in de HOF.**");
			}
			await _messageService.ConfirmCommandExecuted(ctx.Message);
		});
	}

	[Command("hof")]
	[Aliases("hf")]
	[Description("Geeft een lijst van de spelers die in de Hall of Fame voorkomen.")]
	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	public Task Hof(CommandContext ctx)
	{
		return HandleHof(new CommandContextWrapper(ctx));
	}

	internal async Task HandleHof(IDiscordCommandContext ctx)
	{
		await ExecuteIfAllowedAsync(ctx, async caller =>
		{
			await _messageService.ConfirmCommandExecuting(ctx.Message);
			List<Tuple<string, List<TankHof>>> playerList = await _hallOfFameService.GetTankHofsPerPlayer(ctx.Guild);
			playerList = [.. playerList.OrderBy(x => x.Item2.Count)];
			playerList.Reverse();
			StringBuilder sb = new("```");
			bool firstTime = true;
			foreach (Tuple<string, List<TankHof>> player in playerList)
			{
				if (firstTime)
				{
					firstTime = false;
				}
				else
				{
					sb.Append('\n');
				}
				sb.Append(player.Item1.Replace(Constants.UNDERSCORE_REPLACEMENT_CHAR, '_'));
				for (int i = player.Item1.Length; i < MAX_NAME_LENGTH_IN_WOTB + 7; i++) //25 = max name length in wotb (minimum 2)
				{
					sb.Append(' ');
				}
				sb.Append(player.Item2.Count);
			}
			sb.Append("```");
			EmbedOptions embedOptions = new()
			{
				Title = "Hall Of Fame plekken per speler",
				Description = sb.ToString()
			};
			await _messageService.CreateEmbed(ctx.Channel, embedOptions);
			await _messageService.ConfirmCommandExecuted(ctx.Message);
		});
	}

	[Command("hofplayer")]
	[Aliases("hofp", "hp", "hofplaye", "hofplay", "hofpla", "hofpl", "hfplayer")]
	[Description("Geeft een lijst van plekken dat de speler in de Hall Of Fame gehaald heeft.")]
	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	public Task HofPlayer(CommandContext ctx, string name)
	{
		return HandleHofPlayer(new CommandContextWrapper(ctx), name);
	}

	internal async Task HandleHofPlayer(IDiscordCommandContext ctx, string name)
	{
		await ExecuteIfAllowedAsync(ctx, async caller =>
		{
			name = name.Replace('_', Constants.UNDERSCORE_REPLACEMENT_CHAR);
			await _messageService.ConfirmCommandExecuting(ctx.Message);
			List<Tuple<string, List<TankHof>>> playerList = await _hallOfFameService.GetTankHofsPerPlayer(ctx.Guild);
			List<DEF> defList = [];
			playerList.Reverse();
			bool found = false;
			StringBuilder sb = new();
			foreach (Tuple<string, List<TankHof>> player in playerList)
			{
				if (name.ToLower().Equals(player.Item1.ToLower()))
				{
					List<int> alreadyUsedTiers = [];
					List<string> alreadyUsedTanks = [];
					bool firstTime = true;
					int lastTier = 0;
					foreach (TankHof tank in player.Item2)
					{
						if (!alreadyUsedTiers.Contains(tank.Tier))
						{
							alreadyUsedTiers.Add(tank.Tier);
							alreadyUsedTanks = [];
							if (lastTier > 0)
							{
								sb.Append("```");
								DEF tempDef = new()
								{
									Name = "Tier " + lastTier,
									Inline = false,
									Value = sb.ToString()
								};
								defList.Add(tempDef);
								sb = new StringBuilder();
							}
							sb.Append("```");
						}
						if (firstTime)
						{
							firstTime = false;
						}
						else
						{
							sb.Append('\n');
						}
						if (!alreadyUsedTanks.Contains(tank.Tank))
						{
							alreadyUsedTanks.Add(tank.Tank);
							if (alreadyUsedTanks.Count > 1)
							{
								sb.Append('\n');
							}
						}
						if (tank.Tank.Length > MAX_TANK_NAME_LENGTH_IN_WOTB)
						{
							sb.Append(tank.Tank[..MAX_TANK_NAME_LENGTH_IN_WOTB]);
						}
						else
						{
							sb.Append(tank.Tank);
						}
						for (int i = tank.Tank.Length < MAX_TANK_NAME_LENGTH_IN_WOTB ? tank.Tank.Length : MAX_TANK_NAME_LENGTH_IN_WOTB; i < MAX_TANK_NAME_LENGTH_IN_WOTB + 2; i++)
						{
							sb.Append(' ');
						}
						sb.Append("nr." + tank.Place.ToString());
						for (int i = 0; i < 7; i++)
						{
							sb.Append(' ');
						}
						sb.Append(tank.Damage + " dmg");
						lastTier = tank.Tier;
					}
					sb.Append("```");
					DEF tempDef2 = new()
					{
						Name = "Tier " + lastTier,
						Inline = false,
						Value = sb.ToString()
					};
					defList.Add(tempDef2);
					found = true;
					break;
				}
			}
			if (!found)
			{
				_logger.LogInformation("Hall of Fame places not shown: {PlayerName} has no places.", name.Replace(Constants.UNDERSCORE_REPLACEMENT_CHAR, '_'));
			}

			EmbedOptions embedOptions = new()
			{
				Title = "Hall Of Fame plekken van " + name.Replace(Constants.UNDERSCORE_REPLACEMENT_CHAR, '_'),
				Description = found ? string.Empty : "Deze speler heeft nog geen plekken in de Hall Of Fame gehaald.",
				Fields = defList,
			};
			await _messageService.CreateEmbed(ctx.Channel, embedOptions);
			await _messageService.ConfirmCommandExecuted(ctx.Message);
		});
	}

	[Command("Weekly")]
	[Description("Start het proces van het instellen van de tank voor het wekelijkse event.")]
	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	public Task Weekly(CommandContext ctx, params string[] options)
	{
		return HandleWeekly(new CommandContextWrapper(ctx), options);
	}

	internal async Task HandleWeekly(IDiscordCommandContext ctx, params string[] options)
	{
		await ExecuteIfAllowedAsync(ctx, async caller =>
		{
			if (Guard.ReturnIfNull(ctx.Guild.GetChannel(_options.ChannelIds.WeeklyEvent), _logger, "Weekly Event channel", out IDiscordChannel weeklyEventChannel))
			{
				return;
			}

			await _messageService.ConfirmCommandExecuting(ctx.Message);

			if (options.Length > 0)
			{
				StringBuilder sb = new();

				for (short i = 0; i < options.Length; i++)
				{
					if (i > 0)
					{
						sb.Append(' ');
					}

					sb.Append(options[i]);
				}

				_logger.LogInformation("Starting a new weekly event with tank {TankName}.", sb.ToString());
				await _weeklyEventHandler.CreateNewWeeklyEvent(sb.ToString(), weeklyEventChannel);
			}
			else
			{
				await caller.SendMessageAsync("Hallo\nWelke tank wil je bij het volgende wekelijkse event instellen?"); //deze triggert OOK het dmchannelcreated event
				_botState.WeeklyEventWinner = new WeeklyEventWinner { UserId = caller.Id, LastEventDate = DateTime.Now };
				_logger.LogInformation("Asked {Username} by private message which tank to use for the next weekly event.", caller.Username);
			}

			await _messageService.ConfirmCommandExecuted(ctx.Message);
		});
	}

	private static List<string> GetSearchTermAndCondition(params string[] parameter)
	{
		string searchTerm = string.Empty;
		string conditie = string.Empty;
		if (parameter.Length > 1)
		{
			// -s --> duid discordmembers aan met ``
			StringBuilder sb = new();
			for (int i = 0; i < parameter.Length; i++)
			{
				if (i == 0)
				{
					if (parameter[0].StartsWith('-'))
					{
						searchTerm = parameter[0];
					}
					else
					{
						sb.Append(parameter[0]);
					}
				}
				else
				{
					if (sb.Length > 0)
					{
						sb.Append(' ');
					}
					sb.Append(parameter[i]);
				}
			}
			conditie = sb.ToString();
		}
		else if (parameter.Length == 1)
		{
			conditie = parameter[0];
		}
		List<string> temp = [];
		temp.Add(searchTerm);
		temp.Add(conditie);
		return temp;
	}

	/// <summary>
	/// Runs the command inside a logging scope (command, user, channel, correlation ID) when commands are not ignored,
	/// the guild is the configured server and the member has permission, and logs that outcome.
	/// Errors are not caught here: CommandsNext reports them to <see cref="EventHandlers.CommandEventHandler"/>.
	/// The action gets the member who ran the command; a command without a member (a private message) is never allowed.
	/// </summary>
	private async Task ExecuteIfAllowedAsync(IDiscordCommandContext ctx, Func<IDiscordMember, Task> action)
	{
		string? commandName = ctx.Command?.Name;
		IDiscordMember? member = ctx.Member;
		using IDisposable? scope = _logger.BeginInteractionScope("Command", new InteractionContext(ctx.Guild.Id, ctx.Channel.Id, ctx.Member?.Id, ctx.Member?.Username, ctx.Message.Id), commandName);

		// The ignore command itself must keep working, or ignoring commands (which is saved in the bot state) could never be undone.
		if (_botState.IgnoreCommands && !string.Equals(commandName, nameof(Ignore), StringComparison.OrdinalIgnoreCase))
		{
			_logger.LogInformation("Command {CommandName} ignored: commands are disabled (nlbe ignore commands).", commandName);
			return;
		}

		if (ctx.Guild.Id != _options.ServerId)
		{
			_logger.LogDebug("Command {CommandName} ignored: guild {GuildId} is not the configured server.", commandName, ctx.Guild.Id);
			return;
		}

		// TODO: refactor the ignore command and permission check using Preconditions (https://docs.discordnet.dev/guides/text_commands/preconditions.html)
		if (!HasPermission(member, ctx.Command))
		{
			_logger.LogInformation("Command {CommandName} denied: {Username} does not have a required role.", commandName, ctx.Member?.Username);
			await _messageService.SayTheUserIsNotAllowed(ctx.Channel);
			return;
		}

		_logger.LogInformation("Command {CommandName} started by {Username} in {ChannelName}: {Content}", commandName, ctx.Member?.Username, ctx.Channel.Name, ctx.Message.Content);
		long started = System.Diagnostics.Stopwatch.GetTimestamp();

		await action(member);

		_logger.LogInformation("Command {CommandName} finished in {ElapsedMs:F0} ms.", commandName, System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds);
	}
	/// <summary>
	/// Gets an emoji the bot itself uses; it always exists, so a missing one is a bug.
	/// </summary>
	private IDiscordEmoji GetRequiredEmoji(string name)
	{
		return _discordMessageUtils.GetDiscordEmoji(name) ?? throw new InvalidOperationException($"Emoji {name} does not exist.");
	}

	private bool HasPermission([NotNullWhen(true)] IDiscordMember? member, [NotNullWhen(true)] IDiscordCommand? command)
	{
		RoleIdsOptions roles = _options.RoleIds;

		return member != null && command != null && command.Name.ToLower() switch
		{
			"help" or "map" or "user" or "userlist" or "clan" or "clanmembers" or "playerinfo" or "bonuscode" => true, // These commands are allowed for everyone.
			"tournament" or "tournaments" => HasAnyRole(member, roles.TournamentDirectors),
			"teams" => HasAnyRole(member, roles.Nlbe, roles.Nlbe2, roles.DiscordAdmin, roles.Deputy, roles.Administrator, roles.TournamentDirectors),
			"tagteams" => HasAnyRole(member, roles.DiscordAdmin, roles.Administrator, roles.TournamentDirectors),
			"hof" or "hofplayer" => HasAnyRole(member, roles.Nlbe, roles.Nlbe2),
			"resethof" or "migratehof" or "weekly" or "updategebruikers" => HasAnyRole(member, roles.Administrator, roles.DiscordAdmin),
			"removeplayerhof" or "renameplayerhof" => HasAnyRole(member, roles.DiscordAdmin, roles.Deputy),
			"poll" => _options.PollCreatorUserIds.Contains(member.Id) || HasAnyRole(member, roles.DiscordAdmin, roles.Deputy, roles.Administrator, roles.TournamentDirectors),
			"deputypoll" => HasAnyRole(member, roles.Deputy, roles.DeputyNlbe, roles.DeputyNlbe2, roles.DiscordAdmin),
			_ => HasAnyRole(member, roles.DiscordAdmin, roles.Deputy, roles.Administrator, roles.TournamentDirectors),
		};
	}

	private static bool HasAnyRole(IDiscordMember member, params ulong[] roleIds)
	{
		// An optional role that is not configured (0) never matches.
		return member.Roles.Any(role => role.Id != 0 && roleIds.Contains(role.Id));
	}
}
