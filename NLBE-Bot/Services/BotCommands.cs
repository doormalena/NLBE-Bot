namespace NLBE_Bot.Services;

using DSharpPlus.CommandsNext;
using DSharpPlus.CommandsNext.Attributes;
using DSharpPlus.Exceptions;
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
using System.Text;
using System.Threading.Tasks;
using WorldOfTanksBlitzApi;
using WorldOfTanksBlitzApi.Interfaces;
using WorldOfTanksBlitzApi.Models;

[RequireConfiguredServer]
[RequireCommandsEnabled]
internal class BotCommands(IDiscordClient discordClient,
						   ILogger<BotCommands> logger,
						   IOptions<BotOptions> options,
						   IDiscordMessageUtils discordMessageUtils,
						   BotRuntime runtime,
						   BotServices services,
						   WotbLookups lookups) : BotCommandModule(logger, services.Messages)
{
	private const string HofChannelNotFound = "**Hall Of Fame kanaal kon niet gevonden worden!**";
	private const string HofRestoreNotPossible = "**De Hall Of Fame kon niet hersteld worden: het mastery-replays kanaal of de bot zelf is niet gevonden.**";
	private const int HofConfirmationTimeoutInMinutes = 5;
	private const int MAX_NAME_LENGTH_IN_WOTB = 25;
	private const int MAX_TANK_NAME_LENGTH_IN_WOTB = 14;

	private readonly IDiscordClient _discordClient = discordClient ?? throw new ArgumentNullException(nameof(discordClient));
	private readonly ILogger<BotCommands> _logger = logger ?? throw new ArgumentNullException(nameof(logger));
	private readonly BotOptions _options = options?.Value ?? throw new ArgumentNullException(nameof(options));
	private readonly IDiscordMessageUtils _discordMessageUtils = discordMessageUtils ?? throw new ArgumentNullException(nameof(discordMessageUtils));
	private readonly IBotState _botState = runtime?.State ?? throw new ArgumentNullException(nameof(runtime));
	private readonly IAccountsRepository _accountRepository = lookups?.Accounts ?? throw new ArgumentNullException(nameof(lookups));
	private readonly IClansRepository _clanRepository = lookups.Clans;
	private readonly IMessageService _messageService = services?.Messages ?? throw new ArgumentNullException(nameof(services));
	private readonly IMapService _mapService = services.Maps;
	private readonly IHallOfFameService _hallOfFameService = services.HallOfFame;
	private readonly ITournamentService _tournamentService = services.Tournaments;
	private readonly IUserService _userService = services.Users;
	private readonly IClanService _clanService = services.Clans;
	private readonly ICatchUpService _catchUpService = runtime.CatchUp;

	[Command("Tournament")]
	[RequireBotRoles(BotRole.TournamentDirectors)]
	[Aliases("toernooi")]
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
		await RunCommandAsync(ctx, async caller =>
		{
			if (Guard.ReturnIfNull(ctx.Guild.GetChannel(_options.ChannelIds.TournamentSignUp), _logger, "Tournament Sign Up channel", out IDiscordChannel tournamentSignUpChannel))
			{
				await _messageService.ConfirmCommandFailed(ctx.Message);
				return;
			}

			await _messageService.ConfirmCommandExecuting(ctx.Message);

			bool succeeded = false;

			if (tiers_gesplitst_met_spatie.Length == 0)
			{
				_logger.LogInformation("Tournament sign-up not posted: no tiers given.");
				await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**Je moet minstens één tier geven!**", MessageSeverity.Warning);
			}
			else if (!tiers_gesplitst_met_spatie.All(tier => int.TryParse(tier, out _)))
			{
				_logger.LogInformation("Tournament sign-up not posted: tiers {Tiers} are not numbers.", string.Join(", ", tiers_gesplitst_met_spatie));
				await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**Je moet als tiers getallen opgeven!**", MessageSeverity.Warning);
			}
			else if (!_tournamentService.CheckIfAllWithinRange(tiers_gesplitst_met_spatie, 1, 10))
			{
				_logger.LogInformation("Tournament sign-up not posted: tiers {Tiers} are not between 1 and 10.", string.Join(", ", tiers_gesplitst_met_spatie));
				await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**De tiers moeten groter dan 0 en maximum 10 zijn!**", MessageSeverity.Warning);
			}
			else
			{
				await PostTournamentSignUp(tournamentSignUpChannel, caller, string.IsNullOrEmpty(type) ? "Quick Tournament" : type, wanneer, tiers_gesplitst_met_spatie);
				succeeded = true;
			}

			await ConfirmOutcome(ctx, succeeded);
		});
	}

	private async Task PostTournamentSignUp(IDiscordChannel tournamentSignUpChannel, IDiscordMember organiser, string type, string wanneer, string[] tiers)
	{
		EmbedOptions embedOptions = new()
		{
			Content = "@everyone",
			Title = "Toernooi",
			Fields =
			[
				new EmbedField { Name = "Type", Value = type.AdaptToChat(), Inline = true },
				new EmbedField { Name = "Wanneer?", Value = wanneer.AdaptToChat(), Inline = true },
				new EmbedField { Name = "Organisator", Value = InGameName.Format(organiser), Inline = true }
			],
			Emojis = [.. tiers.Select(tier => _discordMessageUtils.GetRequiredEmoji(Emoj.GetName(Convert.ToInt32(tier))))]
		};
		await _messageService.CreateEmbed(tournamentSignUpChannel, embedOptions);
		_logger.LogInformation("Tournament sign-up posted in {ChannelName}: {TournamentType}, {When}, tiers {Tiers}.",
			tournamentSignUpChannel.Name, type, wanneer, string.Join(", ", tiers));
	}

	[Command("Tournaments")]
	[RequireBotRoles(BotRole.TournamentDirectors)]
	[Aliases("toernooien")]
	[Description("Geeft zowel de komende toernooien als de toernooien die maximaal 30 dagen geleden eindigden.")]
	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	public Task Tournaments(CommandContext ctx, params string[] optioneel_nummer)
	{
		return HandleTournaments(new CommandContextWrapper(ctx), optioneel_nummer);
	}

	internal async Task HandleTournaments(IDiscordCommandContext ctx, params string[] optioneel_nummer)
	{
		await RunCommandAsync(ctx, async caller =>
		{
			await _messageService.ConfirmCommandExecuting(ctx.Message);

			bool succeeded = false;

			if (optioneel_nummer.Length > 1)
			{
				_logger.LogInformation("Tournaments not shown: {ArgumentCount} values given, at most 1 allowed.", optioneel_nummer.Length);
				await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**Je mag maar 1 extra waarde meegeven.**", MessageSeverity.Warning);
			}
			else
			{
				succeeded = await ShowTournaments(ctx, caller, optioneel_nummer);
			}

			await ConfirmOutcome(ctx, succeeded);
		});
	}

	/// <summary>
	/// Shows the tournament with the given number (1 is the first), or the list of all tournaments when no valid number is given.
	/// </summary>
	/// <returns><c>false</c> when there is no such tournament or no tournament could be loaded.</returns>
	private async Task<bool> ShowTournaments(IDiscordCommandContext ctx, IDiscordMember caller, string[] optioneel_nummer)
	{
		int? requestedIndex = optioneel_nummer.Length > 0 && int.TryParse(optioneel_nummer[0], out int number) && number > 0 ? number - 1 : null;
		List<WotbTournamentInfo> tournamentsList = await _tournamentService.InitialiseTournaments(false);
		_logger.LogInformation("Loaded {TournamentCount} Wargaming tournament(s).", tournamentsList.Count);

		if (requestedIndex is not int index)
		{
			return await ListTournaments(ctx, caller, tournamentsList);
		}
		else if (index >= tournamentsList.Count)
		{
			_logger.LogInformation("Tournament {Number} requested, but only {TournamentCount} tournament(s) are available.", index + 1, tournamentsList.Count);
			await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**Er zijn maar " + tournamentsList.Count + " toernooien beschikbaar.**", MessageSeverity.Warning);
			return false;
		}

		await _tournamentService.ShowTournamentInfo(ctx.Channel, tournamentsList[index], (index + 1) + (index == 0 ? "ste" : "de") + " toernooi");
		return true;
	}

	private async Task<bool> ListTournaments(IDiscordCommandContext ctx, IDiscordMember caller, List<WotbTournamentInfo> tournamentsList)
	{
		if (tournamentsList.Count == 0)
		{
			await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**Geen enkel toernooi kon ingeladen worden.**", MessageSeverity.Error);
			return false;
		}

		StringBuilder sb = new();

		for (int i = 0; i < tournamentsList.Count; i++)
		{
			WotbTournamentInfo tournament = tournamentsList[i];
			string registrationStart = tournament.RegistrationStartAt?.ToLocalTime().ConvertToDate() ?? "?";
			string registrationEnd = tournament.RegistrationEndAt?.ToLocalTime().ConvertToDate() ?? "?";
			sb.AppendLine((i + 1) + ": " + tournament.Title + DescribeTiers(tournament) + " -> Registraties: " + registrationStart + " - " + registrationEnd + "\n");
		}

		await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, sb.ToString(), MessageSeverity.Information);
		return true;
	}

	private static string DescribeTiers(WotbTournamentInfo tournament)
	{
		if (tournament.Stages.Count == 0)
		{
			return string.Empty;
		}

		int laagste = tournament.Stages.Min(stage => stage.MinTier);
		int hoogste = tournament.Stages.Max(stage => stage.MaxTier);
		return " -> Tier" + (hoogste != laagste ? "s" : "") + ": " + TierText.ToRoman(laagste) + (laagste != hoogste ? " - " + TierText.ToRoman(hoogste) : "");
	}

	[Command("Bonuscode")]
	[AllowEveryone]
	[Aliases("bc")]
	[Description("Geeft de link om een bonuscode in te vullen (enkel nodig voor pc spelers, anderen kunnen dit via het spel doen).")]
	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	public Task BonusCode(CommandContext ctx)
	{
		return HandleBonusCode(new CommandContextWrapper(ctx));
	}

	internal async Task HandleBonusCode(IDiscordCommandContext ctx)
	{
		await RunCommandAsync(ctx, async caller =>
		{
			await _messageService.ConfirmCommandExecuting(ctx.Message);
			await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name,
				"**Redeem code:**\nhttps://eu.wargaming.net/shop/redeem/?utm_content=bonus-code&utm_source=global-nav&utm_medium=link&utm_campaign=wotb-portal", MessageSeverity.Information);
			await _messageService.ConfirmCommandExecuted(ctx.Message);
		});
	}

	[Command("Tagteams")]
	[RequireBotRoles(BotRole.DiscordAdmin, BotRole.Administrator, BotRole.TournamentDirectors)]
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
		await RunCommandAsync(ctx, async caller =>
		{
			await _messageService.ConfirmCommandExecuting(ctx.Message);
			//remove message
			await ctx.Channel.DeleteMessageAsync(ctx.Message);

			//execute rest of command
			List<Tier>? tiers = await _tournamentService.ReadTeams(ctx.Channel, caller, ctx.Guild.Name, ["1"]);

			if (tiers == null)
			{
				_logger.LogWarning("Tagteams: the tournament teams could not be loaded.");
				await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**De teams konden niet geladen worden.**", MessageSeverity.Warning);
				return;
			}

			List<Tuple<ulong, string>> uniqueMemberList = await _tournamentService.GetIndividualParticipants(tiers, ctx.Guild);
			List<string>? mentionList = await _tournamentService.GetMentions(uniqueMemberList, ctx.Guild.Id);

			if (mentionList == null)
			{
				_logger.LogWarning("The mentions of the tournament participants could not be loaded.");
				await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**De mentions konden niet geladen worden.**", MessageSeverity.Error);
			}
			else if (mentionList.Count == 0)
			{
				_logger.LogInformation("No tournament participants to tag.");
				await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**Er konden geen mentions geladen worden.**", MessageSeverity.Warning);
			}
			else
			{
				// The mentions stay outside the embed: inside it they notify nobody.
				string mentions = "**" + string.Join(' ', mentionList) + "**";
				string text = optioneel_wat_je_wilt_zeggen.Length > 0 ? string.Join(' ', optioneel_wat_je_wilt_zeggen) : "Oproep voor de deelnemers van het toernooi.";
				await ctx.Channel.SendMessageAsync(mentions, MessageStyle.CreateEmbed(MessageSeverity.Information, text));
				_logger.LogInformation("Tagged {ParticipantCount} tournament participant(s) in {ChannelName}.", mentionList.Count, ctx.Channel.Name);
			}
		});
	}

	[Command("Teams")]
	[RequireBotRoles(BotRole.Nlbe, BotRole.Nlbe2, BotRole.DiscordAdmin, BotRole.Deputy, BotRole.Administrator, BotRole.TournamentDirectors)]
	[Description("Geeft de teams voor het gegeven toernooi." +
		"Bijvoorbeeld:`" + Constants.Prefix + "teams` --> geeft de teams van het meest recente bericht in Toernooi-aanmelden\n`" + Constants.Prefix + "teams 1` --> geeft de teams van het meest recente bericht in Toernooi-aanmelden\n`" + Constants.Prefix + "teams 2` --> geeft de teams van het 2de meest recente bericht in Toernooi-aanmelden")]
	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	public Task Teams(CommandContext ctx, params string[] optioneel_hoeveelste_toernooi_startende_vanaf_1_wat_de_recentste_voorstelt)
	{
		return HandleTeams(new CommandContextWrapper(ctx), optioneel_hoeveelste_toernooi_startende_vanaf_1_wat_de_recentste_voorstelt);
	}

	internal async Task HandleTeams(IDiscordCommandContext ctx, params string[] optioneel_hoeveelste_toernooi_startende_vanaf_1_wat_de_recentste_voorstelt)
	{
		await RunCommandAsync(ctx, async caller =>
		{
			await _messageService.ConfirmCommandExecuting(ctx.Message);
			List<Tier>? tiers = await _tournamentService.ReadTeams(ctx.Channel, caller, ctx.Guild.Name, optioneel_hoeveelste_toernooi_startende_vanaf_1_wat_de_recentste_voorstelt);

			bool succeeded = tiers != null;

			if (tiers == null)
			{
				_logger.LogWarning("Teams: the tournament teams could not be loaded.");
				await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**De teams konden niet geladen worden.**", MessageSeverity.Warning);
			}
			else if (tiers.Count == 0)
			{
				_logger.LogInformation("Teams: the tournament has no participants yet.");
			}
			else
			{
				await ShowTeams(ctx, tiers);
			}

			await ConfirmOutcome(ctx, succeeded);
		});
	}

	private async Task ShowTeams(IDiscordCommandContext ctx, List<Tier> tiers)
	{
		List<EmbedField> embedFields = [];

		foreach (Tier aTier in tiers)
		{
			// The log and the reactions hold the tier as an emoji; one that is not a tier is shown as it is.
			AddListFields(embedFields, aTier.Index > 0 ? TierText.Format(aTier.Index) : "Tier " + aTier.TierNummer, await ListTeamMembers(ctx.Guild, aTier));
		}

		List<Tuple<ulong, string>> tempParticipants = await _tournamentService.GetIndividualParticipants(tiers, ctx.Guild);
		List<Tuple<ulong, string>> participants = tempParticipants.RemoveSyntax();

		if (tiers.Count > 1)
		{
			participants.Sort();
			participants.Reverse();
			AddListFields(embedFields, "Alle deelnemers (" + participants.Count + "):", [.. participants.Select(participant => InGameName.Format(participant.Item2))]);
		}

		EmbedOptions embedOptions = new()
		{
			Title = "Teams",
			Description = "Organisator: " + InGameName.Format(tiers[0].Organisator),
			Fields = embedFields,
		};

		await _messageService.CreateEmbed(ctx.Channel, embedOptions);
		_logger.LogInformation("Teams shown: {TierCount} tier(s), {ParticipantCount} participant(s).", tiers.Count, participants.Count);
	}

	/// <summary>
	/// Adds the lines as a field, and continues in a next field when they do not fit in one.
	/// </summary>
	private static void AddListFields(List<EmbedField> embedFields, string name, List<string> lines)
	{
		StringBuilder sb = new();
		string fieldName = name;

		foreach (string line in lines)
		{
			if (sb.Length > 0 && sb.Length + line.Length + Environment.NewLine.Length > MemberReport.MaxFieldLength)
			{
				embedFields.Add(new EmbedField { Inline = true, Name = fieldName, Value = sb.ToString() });
				fieldName = name + " (vervolg)";
				sb.Clear();
			}

			sb.AppendLine(line);
		}

		embedFields.Add(new EmbedField { Inline = true, Name = fieldName, Value = sb.ToString() });
	}

	private async Task<List<string>> ListTeamMembers(IDiscordGuild guild, Tier tier)
	{
		List<string> lines = [];

		foreach (Tuple<ulong, string> user in tier.Deelnemers)
		{
			lines.Add(lines.Count + 1 + ". " + await GetParticipantName(guild, tier, user));
		}

		return lines;
	}

	/// <summary>
	/// The current in-game name of a participant, or the stored name when the participant left the server.
	/// </summary>
	private async Task<string> GetParticipantName(IDiscordGuild guild, Tier tier, Tuple<ulong, string> user)
	{
		if (tier.IsEditedWithRedundance())
		{
			return user.Item2;
		}

		string name = string.Empty;

		try
		{
			IDiscordMember? member = await guild.GetMemberAsync(user.Item1);

			if (member != null && !string.IsNullOrEmpty(member.DisplayName))
			{
				name = InGameName.Format(member);
			}
		}
		catch (Exception ex)
		{
			// Expected when the participant left the server; the stored name is used instead.
			_logger.LogDebug(ex, "Member {UserId} not found; using the stored name {Name}.", user.Item1, user.Item2);
		}

		return string.IsNullOrEmpty(name) ? user.Item2 : name;
	}

	[Command("Map")]
	[AllowEveryone]
	[Aliases("maps")]
	[Description("Laadt de map in de chat." +
		"Bijvoorbeeld:`" + Constants.Prefix + "map` --> geeft de lijst van mappen\n`" + Constants.Prefix + "map list` --> geeft de lijst van mappen\n`" + Constants.Prefix + "map mines` --> geeft de map \"Mines\"")]
	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	public Task MapLoader(CommandContext ctx, params string[] map)
	{
		return HandleMapLoader(new CommandContextWrapper(ctx), map);
	}

	internal async Task HandleMapLoader(IDiscordCommandContext ctx, params string[] map)
	{
		await RunCommandAsync(ctx, async caller =>
		{
			await _messageService.ConfirmCommandExecuting(ctx.Message);
			Dictionary<string, MapInfo> maps = await _mapService.GetAllMaps();
			string mapName = string.Join(' ', map);

			bool found = mapName.Length == 0 || mapName.Equals("list", StringComparison.OrdinalIgnoreCase) || FindMap(maps, mapName) != null;
			EmbedOptions embedOptions = mapName.Length == 0 || mapName.ToLower().Equals("list")
				? CreateMapListEmbed(maps)
				: CreateMapEmbed(maps, mapName);
			await _messageService.CreateEmbed(ctx.Channel, embedOptions);

			await ConfirmOutcome(ctx, found);
		});
	}

	private static EmbedOptions CreateMapListEmbed(Dictionary<string, MapInfo> maps)
	{
		return new()
		{
			Title = "Mappen",
			Description = string.Concat(maps.Values.Select(mapInfo => mapInfo.Name + Environment.NewLine)),
		};
	}

	private static MapInfo? FindMap(Dictionary<string, MapInfo> maps, string mapName)
	{
		return maps.Values.FirstOrDefault(x => x.Name.Equals(mapName, StringComparison.OrdinalIgnoreCase));
	}

	private EmbedOptions CreateMapEmbed(Dictionary<string, MapInfo> maps, string mapName)
	{
		MapInfo? mapInfo = FindMap(maps, mapName);

		if (mapInfo == null)
		{
			_logger.LogInformation("Map {MapName} not found.", mapName);
			return new()
			{
				Title = "De map `" + mapName + "` kon niet gevonden worden.",
				Severity = MessageSeverity.Warning
			};
		}

		return new()
		{
			Title = mapInfo.Name,
			Url = mapInfo.PageUrl,
			Description = mapInfo.PageUrl.Length > 0 ? "[Bekijk de map in 3D op BlitzInfo](" + mapInfo.PageUrl + ")" : string.Empty,
			Thumbnail = mapInfo.ImageUrl
		};
	}

	[Command("Help")]
	[AllowEveryone]
	[Description("Geeft alle commando's of geeft uitleg voor het gegeven commando." +
		"Bijvoorbeeld:`" + Constants.Prefix + "help`\n`" + Constants.Prefix + "help teams`")]
	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	public Task Help(CommandContext ctx, params string[] optioneel_commando)
	{
		return HandleHelp(new CommandContextWrapper(ctx), optioneel_commando);
	}

	internal async Task HandleHelp(IDiscordCommandContext ctx, params string[] optioneel_commando)
	{
		await RunCommandAsync(ctx, async caller =>
		{
			await _messageService.ConfirmCommandExecuting(ctx.Message);

			bool succeeded = true;

			if (optioneel_commando.Length == 0)
			{
				await ShowCommandList(ctx, caller);
			}
			else if (optioneel_commando.Length == 1)
			{
				succeeded = await ShowCommandHelp(ctx, caller, optioneel_commando[0]);
			}
			else
			{
				_logger.LogInformation("Help not shown: {ArgumentCount} values given, at most 1 allowed.", optioneel_commando.Length);
				await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**Te veel parameters! Max 1 parameter!**", MessageSeverity.Warning);
				succeeded = false;
			}

			await ConfirmOutcome(ctx, succeeded);
		});
	}

	private async Task ShowCommandList(IDiscordCommandContext ctx, IDiscordMember caller)
	{
		IEnumerable<string> commandNames = ctx.CommandsNext.RegisteredCommands.Values
			.Where(command => RequireBotRolesAttribute.IsAllowed(caller, command, _options.RoleIds))
			.Select(command => command.Name)
			.Distinct();
		StringBuilder sb = new();

		foreach (string commandName in commandNames)
		{
			sb.AppendLine(commandName);
		}

		EmbedOptions embedOptions = new()
		{
			Title = "Help",
			Description = "Versie: `" + Constants.Version + "`",
			Fields =
			[
				new EmbedField
				{
					Inline = true,
					Name = "Commando's",
					Value = sb.ToString()
				}
			]
		};
		await _messageService.CreateEmbed(ctx.Channel, embedOptions);
	}

	private async Task<bool> ShowCommandHelp(IDiscordCommandContext ctx, IDiscordMember caller, string commandName)
	{
		KeyValuePair<string, IDiscordCommand>? command = ctx.CommandsNext.RegisteredCommands
			.Where(registered => registered.Key.Equals(commandName, StringComparison.OrdinalIgnoreCase))
			.Select(registered => (KeyValuePair<string, IDiscordCommand>?) registered)
			.FirstOrDefault();

		if (command == null)
		{
			_logger.LogInformation("Help not shown: command {CommandName} does not exist.", commandName);
			await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**Kan info voor " + commandName + " niet vinden omdat deze commando niet bestaat!**", MessageSeverity.Warning);
			return false;
		}

		EmbedOptions embedOptions = new()
		{
			Title = "Help voor `" + command.Value.Key + "`",
			Fields = CreateCommandHelpFields(command.Value.Value),
		};
		await _messageService.CreateEmbed(ctx.Channel, embedOptions);
		return true;
	}

	private static List<EmbedField> CreateCommandHelpFields(IDiscordCommand command)
	{
		List<EmbedField> fields =
		[
			new EmbedField
			{
				Inline = true,
				Name = "Commando",
				Value = command.Name
			}
		];

		if (command.Overloads.Count > 0)
		{
			string arguments = string.Join(' ', command.Overloads[0].Arguments.Select(argument => FormatArgumentName(argument.Name)));

			if (arguments.Length > 0)
			{
				fields.Add(new EmbedField
				{
					Inline = true,
					Name = "Argument" + (command.Overloads[0].Arguments.Count > 1 ? "en" : ""),
					Value = arguments
				});
			}
		}

		if (command.Aliases.Count > 0)
		{
			string aliases = string.Join(", ", command.Aliases);

			if (aliases.Length > 0)
			{
				fields.Add(new EmbedField
				{
					Inline = true,
					Name = "Alias" + (command.Aliases.Count > 1 ? "sen" : ""),
					Value = aliases
				});
			}
		}

		if (!string.IsNullOrEmpty(command.Description))
		{
			fields.AddRange(CreateDescriptionFields(command.Description));
		}

		return fields;
	}

	/// <summary>
	/// An optional argument is named <c>optioneel_what__extra</c>: it is shown as <c>[OPTIONEEL what] (extra)</c>.
	/// </summary>
	private static string FormatArgumentName(string name)
	{
		string formatted;

		if (name.Contains("optioneel_"))
		{
			string[] splitted = name.Split("__");
			formatted = "[" + splitted[0].Replace('_', ' ').Replace("optioneel_", string.Empty) + "]" + string.Concat(splitted.Skip(1).Select(part => " (" + part.Replace('_', ' ') + ")"));
		}
		else
		{
			formatted = "(" + name + ")";
		}

		return formatted.Replace("optioneel", "OPTIONEEL").Replace('_', ' ');
	}

	/// <summary>
	/// The part of a description before <c>Bijvoorbeeld:</c> is the description, the part after it the example.
	/// </summary>
	private static List<EmbedField> CreateDescriptionFields(string description)
	{
		EmbedField descriptionField = new()
		{
			Inline = true,
			Name = "Omschrijving"
		};

		if (!description.Contains("Bijvoorbeeld:"))
		{
			descriptionField.Value = description;
			return [descriptionField];
		}

		string[] splitted = description.Split("Bijvoorbeeld:");
		descriptionField.Value = splitted[0];
		EmbedField exampleField = new()
		{
			Inline = true,
			Name = "Bijvoorbeeld",
			Value = splitted[1]
		};
		return [exampleField, descriptionField];
	}

	[Command("Ignore")]
	[RequireBotRoles(BotRole.DiscordAdmin, BotRole.Deputy, BotRole.Administrator, BotRole.TournamentDirectors)]
	[Description("Negeert alle commando's behalve deze commando zelf tot de gebruiker dit weer inschakelt. Indien \"event\" of \"events\" als parameter meegegeven wordt, negeert hij de events. Je kan de events met dezelfde commando terug inschakelen.")]
	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	public Task Ignore(CommandContext ctx, params string[] optioneel_events)
	{
		return HandleIgnore(new CommandContextWrapper(ctx), optioneel_events);
	}

	public async Task HandleIgnore(IDiscordCommandContext ctx, params string[] options)
	{
		await RunCommandAsync(ctx, async caller =>
		{
			await _messageService.ConfirmCommandExecuting(ctx.Message);

			if (options.Length > 0 && options[0].Contains("event", StringComparison.OrdinalIgnoreCase))
			{
				_botState.IgnoreEvents = !_botState.IgnoreEvents;
				await ReportIgnoreState(ctx, caller, "Events", "de events", _botState.IgnoreEvents);

				if (!_botState.IgnoreEvents)
				{
					// Discord did not keep the events of the meantime: catch up in the background, like after a restart.
					_ = _catchUpService.CatchUpAsync(_discordClient, ctx.Guild, DateTimeOffset.UtcNow);
				}
			}
			else
			{
				_botState.IgnoreCommands = !_botState.IgnoreCommands;
				await ReportIgnoreState(ctx, caller, "Commands", "de commando's", _botState.IgnoreCommands);
			}

			await _messageService.ConfirmCommandExecuted(ctx.Message);
		});
	}

	private async Task ReportIgnoreState(IDiscordCommandContext ctx, IDiscordMember caller, string what, string whatInDutch, bool ignored)
	{
		_logger.LogWarning("{What} are now {State} by {Username}.", what, ignored ? "ignored" : "handled again", caller?.Username);
		await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**NLBE-Bot (`v " + Constants.Version + "`) negeert nu " + whatInDutch + (ignored ? "" : " niet meer") + "!**", MessageSeverity.Information);
	}

	[Command("User")]
	[AllowEveryone]
	[Aliases("gebruiker", "speler")]
	[Description("Geeft info over een speler.\n-i --> op ID zoeken (zoekt ook buiten de discord server)\nAnders zoekt de bot op basis van de originele gebruikersnamen van de personen in deze server." +
		"\nBijvoorbeeld:`" + Constants.Prefix + "gebruiker naam` --> zoekt op naam, ook als de naam een getal is\n`" + Constants.Prefix + "gebruiker -i 123456789012345678` --> zoekt op Discord ID")]
	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	public Task Player(CommandContext ctx, params string[] optioneel_zoeken_op_id__zoekterm)
	{
		return HandlePlayer(new CommandContextWrapper(ctx), optioneel_zoeken_op_id__zoekterm);
	}

	public async Task HandlePlayer(IDiscordCommandContext ctx, params string[] optioneel_zoeken_op_id__zoekterm)
	{
		await RunCommandAsync(ctx, async caller =>
		{
			await _messageService.ConfirmCommandExecuting(ctx.Message);
			List<string> temp = GetSearchTermAndCondition(optioneel_zoeken_op_id__zoekterm);
			string searchTerm = temp[0];
			string conditie = temp[1];

			bool succeeded = searchTerm.ToLower().Contains('i')
				? await ShowDiscordUserById(ctx, caller, conditie)
				: await ShowMemberByName(ctx, caller, conditie);

			await ConfirmOutcome(ctx, succeeded);
		});
	}

	private async Task<bool> ShowDiscordUserById(IDiscordCommandContext ctx, IDiscordMember caller, string conditie)
	{
		if (!ulong.TryParse(conditie, out ulong id))
		{
			_logger.LogInformation("User not shown: ID {Id} is not a number.", conditie);
			await _messageService.SayMustBeNumber(ctx.Channel);
			return false;
		}

		bool found = false;
		bool error = false;

		try
		{
			IDiscordUser discordUser = await _discordClient.GetUserAsync(id);

			if (discordUser != null)
			{
				await _userService.ShowMemberInfo(ctx.Channel, discordUser);
				found = true;
			}
		}
		catch (NotFoundException ex)
		{
			_logger.LogDebug(ex, "Discord reported no user with ID {Id}.", id); // Reported as not found below.
		}
		catch (Exception ex)
		{
			error = true;
			_logger.LogError(ex, "Something went wrong while showing the memberInfo for ID {Id} in guild {GuildName}.", id, ctx.Guild.Name);
			await _messageService.SaySomethingWentWrong(ctx.Channel, caller, ctx.Guild.Name);
		}

		if (!found && !error)
		{
			_logger.LogInformation("User not shown: no Discord user with ID {Id}.", id);
			await _messageService.SayNoResults(ctx.Channel, "**Gebruiker met ID `" + conditie + "` kon niet gevonden worden!**");
		}

		return found;
	}

	private async Task<bool> ShowMemberByName(IDiscordCommandContext ctx, IDiscordMember caller, string conditie)
	{
		IReadOnlyCollection<IDiscordMember> members = await ctx.Guild.GetAllMembersAsync();
		List<IDiscordMember> foundMemberList = [.. members.Where(member => (member.Username.ToLower() + "#" + member.Discriminator).Contains(conditie, StringComparison.OrdinalIgnoreCase))];

		if (foundMemberList.Count > 1)
		{
			return await ChooseMember(ctx, foundMemberList, conditie);
		}
		else if (foundMemberList.Count == 1)
		{
			await _userService.ShowMemberInfo(ctx.Channel, foundMemberList[0]);
			return true;
		}
		else
		{
			_logger.LogInformation("User not shown: no match for {SearchTerm} among {MemberCount} members.", conditie, members.Count);
			await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**Gebruiker(**`" + conditie.Replace("\\", string.Empty) + "`**) kon niet gevonden worden! (In een lijst van " + members.Count + " gebruikers)**", MessageSeverity.Warning);
			return false;
		}
	}

	/// <summary>
	/// Lets the caller choose one of several matching members, by typing a number or by clicking a number emoji.
	/// </summary>
	private async Task<bool> ChooseMember(IDiscordCommandContext ctx, List<IDiscordMember> foundMemberList, string conditie)
	{
		StringBuilder sbFound = new();

		for (int i = 0; i < foundMemberList.Count; i++)
		{
			sbFound.AppendLine(i + 1 + ". `" + foundMemberList[i].Username + "#" + foundMemberList[i].Discriminator.ToString() + "`");
		}

		if (sbFound.Length >= 1024)
		{
			_logger.LogInformation("User not shown: too many matches ({MatchCount}) for {SearchTerm}.", foundMemberList.Count, conditie);
			await _messageService.SayBeMoreSpecific(ctx.Channel);
			return false;
		}

		IDiscordMessage? discMessage = await _messageService.SayMultipleResults(ctx.Channel, sbFound.ToString());
		IDiscordInteractivityExtension interactivity = ctx.Client.GetInteractivity();
		IDiscordInteractivityResult<IDiscordMessage> message = await interactivity.WaitForMessageAsync(x => x.Channel.Id == ctx.Channel.Id && x.Author.Id == ctx.User.Id);

		if (!message.TimedOut)
		{
			return await ShowMemberByNumber(ctx, foundMemberList, message.Result.Content);
		}

		return await ShowMemberByReaction(ctx, foundMemberList, discMessage, conditie);
	}

	private async Task<bool> ShowMemberByNumber(IDiscordCommandContext ctx, List<IDiscordMember> foundMemberList, string choice)
	{
		if (!int.TryParse(choice, out int number))
		{
			_logger.LogInformation("User not shown: choice {Choice} is not a number.", choice);
			await _messageService.SayMustBeNumber(ctx.Channel);
			return false;
		}

		if (number > 0 && number <= foundMemberList.Count)
		{
			await _userService.ShowMemberInfo(ctx.Channel, foundMemberList[number - 1]);
			return true;
		}

		_logger.LogInformation("User not shown: choice {Choice} is not in the list of {MatchCount} users.", number, foundMemberList.Count);

		if (number > foundMemberList.Count)
		{
			await _messageService.SayNumberTooBig(ctx.Channel);
		}
		else
		{
			await _messageService.SayNumberTooSmall(ctx.Channel);
		}

		return false;
	}

	/// <summary>
	/// When the caller did not type a number in time, the number emoji the caller clicked on the list is the choice.
	/// </summary>
	private async Task<bool> ShowMemberByReaction(IDiscordCommandContext ctx, List<IDiscordMember> foundMemberList, IDiscordMessage? discMessage, string conditie)
	{
		List<IDiscordEmoji> reacted = discMessage == null ? [] : await GetReactedNumberEmojis(ctx, discMessage);

		if (reacted.Count == 1)
		{
			int index = Emoj.GetIndex(_discordMessageUtils.GetEmojiAsString(reacted[0].Name));

			if (index > 0 && index <= foundMemberList.Count)
			{
				await _userService.ShowMemberInfo(ctx.Channel, foundMemberList[index - 1]);
				return true;
			}

			_logger.LogInformation("User not shown: the clicked emoji is not one of the {MatchCount} options.", foundMemberList.Count);
			await ctx.Channel.SendMessageAsync(MessageStyle.CreateEmbed(MessageSeverity.Warning, "**Dat was geen van de optionele emoji's!**"));
		}
		else if (reacted.Count > 1)
		{
			_logger.LogInformation("User not shown: {ReactionCount} emojis clicked instead of 1.", reacted.Count);
			await ctx.Channel.SendMessageAsync(MessageStyle.CreateEmbed(MessageSeverity.Warning, "**Je mocht maar 1 reactie geven!**"));
		}
		else
		{
			_logger.LogInformation("User not shown: no choice made from {MatchCount} matches for {SearchTerm}.", foundMemberList.Count, conditie);
			await _messageService.SayNoResponse(ctx.Channel);
		}

		return false;
	}

	private async Task<List<IDiscordEmoji>> GetReactedNumberEmojis(IDiscordCommandContext ctx, IDiscordMessage discMessage)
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

		return reacted;
	}

	[Command("UserList")]
	[AllowEveryone]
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
		await RunCommandAsync(ctx, async caller =>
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
				await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**Oei! De parameter waarop gezocht moet worden (`" + searchTerm + "`) bestaat niet!**", MessageSeverity.Warning);
				await _messageService.ConfirmCommandFailed(ctx.Message);
				return;
			}

			IReadOnlyCollection<IDiscordMember> members = await ctx.Guild.GetAllMembersAsync();
			List<IDiscordMember> memberList = [.. members.Where(member => MatchesUserListFilter(member, searchTerm, conditie, optionGiven))];
			bool usersFound = memberList.Count > 0;
			(memberList, string sortedBy) = await SortUserListAsync(ctx, caller, memberList, searchTerm);

			int amountOfMembers = memberList.Count;
			List<EmbedField> embedFields = amountOfMembers > 0 ? _userService.ListInMemberEmbed(COLUMNS, memberList, searchTerm) : [];

			EmbedOptions embedOptions = new()
			{
				Title = "Gebruikerslijst [" + ctx.Guild.Name.AdaptToChat() + ": " + members.Count + "] (Gevonden: " + amountOfMembers + ") " + "(Gesorteerd: " + sortedBy + ")",
				Description = usersFound ? string.Empty : "Geen gebruikers gevonden die voldoen aan de zoekterm!",
				Fields = usersFound ? embedFields : [],
				Severity = usersFound ? MessageSeverity.Information : MessageSeverity.Warning
			};
			await _messageService.CreateEmbed(ctx.Channel, embedOptions);
			_logger.LogInformation("User list shown: {MatchCount} of {MemberCount} members match {Condition} (option {Option}).", amountOfMembers, members.Count, conditie, searchTerm);
			await _messageService.ConfirmCommandExecuted(ctx.Message);
		});
	}

	/// <summary>
	/// Sorts the user list by the creation date of the WoTB account (<c>o</c>), the clan join date (<c>c</c>) or alphabetically,
	/// by nickname when the option contains <c>b</c> and by username otherwise.
	/// </summary>
	private async Task<(List<IDiscordMember> Members, string SortedBy)> SortUserListAsync(IDiscordCommandContext ctx, IDiscordMember caller, List<IDiscordMember> memberList, string searchTerm)
	{
		bool byNickname = searchTerm.Contains('b');

		if (searchTerm.Contains('o') || searchTerm.Contains('c'))
		{
			bool byAccountCreation = searchTerm.Contains('o');
			return (await SortByAccountDateAsync(ctx, caller, memberList, byAccountCreation, byNickname), byAccountCreation ? "Creatie WG account" : "Clanjoindatum");
		}

		return (byNickname ? [.. memberList.OrderBy(p => p.DisplayName)] : [.. memberList.OrderBy(p => p.Username)], "alfabetisch");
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
			await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**Kon gegevens niet nakijken bij **`" + account.Nickname.Replace("\\", string.Empty) + "`** met als ID **`" + account.AccountId + "`", MessageSeverity.Error);
			return null;
		}
	}

	[Command("Clan")]
	[AllowEveryone]
	[Description("Geeft info over de clan.")]
	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	public Task Clan(CommandContext ctx, string clan_naam)
	{
		return HandleClan(new CommandContextWrapper(ctx), clan_naam);
	}

	internal async Task HandleClan(IDiscordCommandContext ctx, string name)
	{
		await RunCommandAsync(ctx, async caller =>
		{
			await _messageService.ConfirmCommandExecuting(ctx.Message);

			WotbClanListItem? clan = await _clanService.SearchForClan(ctx.Channel, caller, ctx.Guild.Name, name, false, ctx.User);
			WotbClanInfo? clanInfo = clan != null ? await _clanRepository.GetByIdAsync(clan.ClanId) : null;

			bool succeeded = clanInfo != null;

			if (clanInfo != null)
			{
				await _clanService.ShowClanInfo(ctx.Channel, clanInfo);
			}
			else
			{
				LogClanNotShown("Clan", name, clan);
				await _messageService.SayNoResults(ctx.Channel, "Geen clan gevonden met deze naam");
			}

			await ConfirmOutcome(ctx, succeeded);
		});
	}

	[Command("Clanmembers")]
	[AllowEveryone]
	[Aliases("cm")]
	[Description("Geeft spelers van de clan.\n-s --> duid discordmembers aan\n-d --> sorteren op laatst actief")]
	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	public Task ClanMembers(CommandContext ctx, params string[] optioneel_discordmembers_aanduiden_en_of_sorteren_op_laatst_actief__clan_naam)
	{
		return HandleClanMembers(new CommandContextWrapper(ctx), optioneel_discordmembers_aanduiden_en_of_sorteren_op_laatst_actief__clan_naam);
	}

	internal async Task HandleClanMembers(IDiscordCommandContext ctx, params string[] optioneel_discordmembers_aanduiden_en_of_sorteren_op_laatst_actief__clan_naam)
	{
		await RunCommandAsync(ctx, async caller =>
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

			bool succeeded = clan != null && clanInfo != null;

			if (clan != null && clanInfo != null)
			{
				List<WotbClanMember> playersList = !searchTerm.Contains('d') ? [.. clanInfo.Members.OrderBy(p => p.AccountName.ToLower())] : clanInfo.Members;

				List<EmbedField> embedFields = await _userService.ListInPlayerEmbed(3, playersList, searchTerm, ctx.Guild);
				string sorting = "alfabetisch";
				if (searchTerm.Contains('d'))
				{
					sorting = "laatst actief";
				}
				EmbedOptions embedOptions = new()
				{
					Title = "Clanmembers van [" + clan.Tag.AdaptToChat() + "] (Gevonden: " + clan.MembersCount + ") (Gesorteerd: " + sorting + ")",
					Fields = embedFields
				};
				await _messageService.CreateEmbed(ctx.Channel, embedOptions);
			}
			else
			{
				LogClanNotShown("Clan members", conditie, clan);
				await _messageService.SayNoResults(ctx.Channel, "Geen clan gevonden met deze naam");
			}
			await ConfirmOutcome(ctx, succeeded);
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
	[AllowEveryone]
	[Aliases("spelerinfo", "si")]
	[Description("Geeft wotb info van een account.\n-i --> zoekt op spelerID")]
	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	public Task PlayerInfo(CommandContext ctx, params string[] optioneel_zoeken_op_ID__ign_naam)
	{
		return HandlePlayerInfo(new CommandContextWrapper(ctx), optioneel_zoeken_op_ID__ign_naam);
	}

	internal async Task HandlePlayerInfo(IDiscordCommandContext ctx, params string[] optioneel_zoeken_op_ID__ign_naam)
	{
		await RunCommandAsync(ctx, async caller =>
		{
			await _messageService.ConfirmCommandExecuting(ctx.Message);
			// -i --> zoek op ID
			List<string> temp = GetSearchTermAndCondition(optioneel_zoeken_op_ID__ign_naam);
			string searchTerm = temp[0];
			string conditie = temp[1];

			bool succeeded = searchTerm.Contains('i')
				? await ShowPlayerById(ctx, caller, conditie)
				: await _userService.SearchPlayer(ctx.Channel, caller, ctx.User, ctx.Guild.Name, conditie) != null;
			await ConfirmOutcome(ctx, succeeded);
		});
	}

	private async Task<bool> ShowPlayerById(IDiscordCommandContext ctx, IDiscordMember caller, string conditie)
	{
		if (!long.TryParse(conditie, out long id))
		{
			_logger.LogInformation("Player info not shown: {Id} is not an ID.", conditie);
			await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**Geef een ID!**", MessageSeverity.Warning);
			return false;
		}

		try
		{
			WotbAccountInfo? account = await _accountRepository.GetByIdAsync(id);
			if (account == null)
			{
				_logger.LogInformation("Player info not shown: no player with ID {Id}.", id);
				await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**GebruikersID (`" + id + "`) kon niet gevonden worden!**", MessageSeverity.Warning);
				return false;
			}

			await _userService.ShowMemberInfo(ctx.Channel, account);
			return true;
		}
		catch (Exception ex)
		{
			await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**GebruikersID (`" + id + "`) kon niet gevonden worden!**", MessageSeverity.Error);
			_logger.LogError(ex, "User with ID {Id} could not be found or loaded.", id);
			return false;
		}
	}

	[Command("ResetHOF")]
	[RequireBotRoles(BotRole.Administrator, BotRole.DiscordAdmin)]
	[Description("Verwijdert alle opgeslagen replays in de Hall Of Fame. Toont eerst wat er gereset wordt; pas na het antwoord 'ja' wordt er iets aangepast.")]
	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	public Task ResetHof(CommandContext ctx)
	{
		return HandleResetHof(new CommandContextWrapper(ctx));
	}

	internal async Task HandleResetHof(IDiscordCommandContext ctx)
	{
		await RunHofChangeAsync(ctx, async caller =>
		{
			if (Guard.ReturnIfNull(ctx.Guild.GetChannel(_options.ChannelIds.HallOfFame), _logger, "Hall Of Fame channel", out IDiscordChannel hallOfFameChannel))
			{
				await _messageService.SaySomethingWentWrong(ctx.Channel, caller, ctx.Guild.Name, HofChannelNotFound, MessageSeverity.Warning);
				await _messageService.ConfirmCommandFailed(ctx.Message);
				return;
			}

			await _messageService.ConfirmCommandExecuting(ctx.Message);

			List<Tuple<int, IDiscordMessage>>? tiersFound = await FindHofTierMessages(hallOfFameChannel);
			bool succeeded = tiersFound != null;

			if (tiersFound != null)
			{
				string preview = "**Voorbeeld van `nlbe resethof`: er is nog niets aangepast.**\n" +
					$"Alle opgeslagen replays worden uit de Hall Of Fame verwijderd: {tiersFound.Count} bestaand(e) tier-bericht(en) worden leeggemaakt, ontbrekende tier-berichten worden aangemaakt en overtollige worden verwijderd. " +
					"Eerst wordt een back-up gemaakt; met `nlbe restorehof` zet je die terug." +
					HofMigrationText.ConfirmationLine(HofConfirmationTimeoutInMinutes);

				if (!await AskHofConfirmation(ctx, caller, preview, "reset"))
				{
					await _messageService.ConfirmCommandExecuted(ctx.Message);
					return;
				}

				_logger.LogInformation("Resetting the Hall of Fame: found {TierMessageCount} existing tier message(s).", tiersFound.Count);

				if (await _hallOfFameService.CreateOrCleanHOFMessages(hallOfFameChannel))
				{
					_logger.LogInformation("Hall of Fame reset.");
					await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**De Hall Of Fame is gereset!**", MessageSeverity.Information);
				}
				else
				{
					succeeded = false;
					await _messageService.SaySomethingWentWrong(ctx.Channel, caller, ctx.Guild.Name, "**De Hall Of Fame kon de berichten niet resetten!**", MessageSeverity.Error);
				}
			}
			else
			{
				await _messageService.SaySomethingWentWrong(ctx.Channel, caller, ctx.Guild.Name, "**De Hall Of Fame kon niet gereset worden door een interne reden!**", MessageSeverity.Error);
			}

			await ConfirmOutcome(ctx, succeeded);
		});
	}

	/// <summary>
	/// Finds the unpinned tier messages of the Hall of Fame, with their tier.
	/// </summary>
	/// <returns>The messages found, or <c>null</c> when the messages could not be read.</returns>
	private async Task<List<Tuple<int, IDiscordMessage>>?> FindHofTierMessages(IDiscordChannel hallOfFameChannel)
	{
		try
		{
			return await _hallOfFameService.FindTierMessages(hallOfFameChannel);
		}
		catch (Exception ex)
		{
			_logger.LogError(ex, "Error while getting the Hall Of Fame messages.");
			return null;
		}
	}

	[Command("MigrateHOF")]
	[RequireBotRoles(BotRole.Administrator, BotRole.DiscordAdmin)]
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
		await RunHofChangeAsync(ctx, async caller =>
		{
			await _messageService.ConfirmCommandExecuting(ctx.Message);

			bool? confirmed = await ConfirmHofMigration(ctx, caller);
			bool succeeded = confirmed switch
			{
				null => false,
				true => await MigrateAndRestoreHof(ctx, caller),
				_ => true // Nothing to migrate, or not confirmed: nothing went wrong.
			};

			await ConfirmOutcome(ctx, succeeded);
		});
	}

	/// <summary>
	/// Shows what <c>nlbe migratehof</c> would change, without changing anything, and waits for the caller to confirm it.
	/// </summary>
	/// <returns><c>true</c> when the caller confirmed; <c>false</c> when there is nothing to do, or it was not confirmed in time; <c>null</c> when the preview could not be made.</returns>
	private async Task<bool?> ConfirmHofMigration(IDiscordCommandContext ctx, IDiscordMember caller)
	{
		HofMigrationPreview? migration = await _hallOfFameService.PreviewMigration(ctx.Guild);

		if (migration == null)
		{
			await _messageService.SaySomethingWentWrong(ctx.Channel, caller, ctx.Guild.Name, HofChannelNotFound, MessageSeverity.Warning);
			return null;
		}

		HofRestoreResult? restore = await _hallOfFameService.RestoreMissingEntries(ctx.Guild, preview: true);

		if (restore == null)
		{
			await _messageService.SaySomethingWentWrong(ctx.Channel, caller, ctx.Guild.Name, HofRestoreNotPossible, MessageSeverity.Warning);
			return null;
		}

		if (!HofMigrationText.HasChanges(migration, restore))
		{
			_logger.LogInformation("Hall of Fame migration not needed: nothing to repost or restore.");
			await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**Er is niets te migreren of te herstellen: de Hall Of Fame is bijgewerkt.**", MessageSeverity.Information);
			return false;
		}

		return await AskHofConfirmation(ctx, caller, HofMigrationText.Preview(migration, restore, HofConfirmationTimeoutInMinutes), "migration");
	}

	/// <summary>
	/// Posts a preview and waits for the caller to answer <c>ja</c> within <see cref="HofConfirmationTimeoutInMinutes"/> minutes.
	/// Anything else, or no answer, cancels. Shared by the commands that change the whole Hall of Fame.
	/// </summary>
	private async Task<bool> AskHofConfirmation(IDiscordCommandContext ctx, IDiscordMember caller, string preview, string action)
	{
		await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, preview, MessageSeverity.Information);
		IDiscordInteractivityResult<IDiscordMessage> reply = await ctx.Channel.GetNextMessageAsync(ctx.User, TimeSpan.FromMinutes(HofConfirmationTimeoutInMinutes));

		if (reply.TimedOut || !string.Equals(reply.Result?.Content?.Trim(), HofMigrationText.ConfirmationWord, StringComparison.OrdinalIgnoreCase))
		{
			_logger.LogInformation("Hall of Fame {Action} cancelled: {Username} did not confirm the preview.", action, caller.Username);
			await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**Geannuleerd: er is niets aangepast.**", MessageSeverity.Information);
			return false;
		}

		_logger.LogInformation("Hall of Fame {Action} confirmed by {Username}.", action, caller.Username);
		return true;
	}

	private async Task<bool> MigrateAndRestoreHof(IDiscordCommandContext ctx, IDiscordMember caller)
	{
		// The Hall of Fame can only be restored once this bot can edit all tier messages. When reposting them fails, the
		// exception ends the command before the restore.
		int? reposted = await _hallOfFameService.MigrateHOFMessages(ctx.Guild);

		if (reposted == null)
		{
			await _messageService.SaySomethingWentWrong(ctx.Channel, caller, ctx.Guild.Name, HofChannelNotFound, MessageSeverity.Warning);
			return false;
		}

		string migrated = reposted == 0
			? "**Alle Hall Of Fame berichten zijn al van deze bot.**"
			: $"**{reposted} Hall Of Fame bericht(en) opnieuw geplaatst!**";
		await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, migrated, MessageSeverity.Information);

		HofRestoreResult? restored = await _hallOfFameService.RestoreMissingEntries(ctx.Guild);

		if (restored == null)
		{
			await _messageService.SaySomethingWentWrong(ctx.Channel, caller, ctx.Guild.Name, HofRestoreNotPossible, MessageSeverity.Warning);
			return false;
		}

		await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, HofMigrationText.Summary(restored), MessageSeverity.Information);
		return true;
	}

	[Command("UpdateHOF")]
	[RequireBotRoles(BotRole.Administrator, BotRole.DiscordAdmin)]
	[Aliases("bijwerkenhof")]
	[Description("Geeft tanks met een oude naam in de Hall Of Fame de naam uit het spel, zet de tier in de titels in Romeinse cijfers en verwijdert dubbele tanks. " +
				 "Toont eerst een voorbeeld; pas na het antwoord 'ja' wordt er een back-up gemaakt en iets aangepast.")]
	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	public Task UpdateHof(CommandContext ctx)
	{
		return HandleUpdateHof(new CommandContextWrapper(ctx));
	}

	internal async Task HandleUpdateHof(IDiscordCommandContext ctx)
	{
		await RunHofChangeAsync(ctx, async caller =>
		{
			await _messageService.ConfirmCommandExecuting(ctx.Message);
			await ConfirmOutcome(ctx, await UpdateHof(ctx, caller));
		});
	}

	/// <returns><c>false</c> when something went wrong; not when there was nothing to do or it was not confirmed.</returns>
	private async Task<bool> UpdateHof(IDiscordCommandContext ctx, IDiscordMember caller)
	{
		HofUpdateResult preview = await _hallOfFameService.UpdateTanksAndTitles(ctx.Guild, preview: true);

		if (preview.Problem != HofUpdateProblem.None)
		{
			return await SayHofProblem(ctx, caller, preview.Problem);
		}

		if (!HofUpdateText.HasChanges(preview))
		{
			_logger.LogInformation("Hall of Fame update not needed: {FailedCount} message(s) could not be read, {NotRenamedCount} tank(s) keep an old name.", preview.Failed, preview.NotRenamed.Count);
			await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, HofUpdateText.NothingToUpdate(preview), preview.Failed == 0 ? MessageSeverity.Information : MessageSeverity.Warning);
			return preview.Failed == 0;
		}

		if (!await AskHofConfirmation(ctx, caller, HofUpdateText.UpdatePreview(preview, HofConfirmationTimeoutInMinutes), "update"))
		{
			return true;
		}

		HofUpdateResult result = await _hallOfFameService.UpdateTanksAndTitles(ctx.Guild);

		if (result.Problem != HofUpdateProblem.None)
		{
			return await SayHofProblem(ctx, caller, result.Problem);
		}

		await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, HofUpdateText.UpdateSummary(result), result.Failed == 0 ? MessageSeverity.Information : MessageSeverity.Warning);
		return result.Failed == 0;
	}

	/// <summary>
	/// Runs a command that changes the Hall of Fame. These save a backup first; when that fails, the caller hears that nothing was changed.
	/// </summary>
	private Task RunHofChangeAsync(IDiscordCommandContext ctx, Func<IDiscordMember, Task> action)
	{
		return RunCommandAsync(ctx, async caller =>
		{
			try
			{
				await action(caller);
			}
			catch (HofBackupFailedException ex)
			{
				_logger.LogWarning(ex, "The Hall of Fame was not changed, because it could not be backed up.");
				await _messageService.SaySomethingWentWrong(ctx.Channel, caller, ctx.Guild.Name, HofUpdateText.BackupFailed, MessageSeverity.Error);
				await _messageService.ConfirmCommandFailed(ctx.Message);
			}
		});
	}

	private async Task<bool> SayHofProblem(IDiscordCommandContext ctx, IDiscordMember caller, HofUpdateProblem problem)
	{
		_logger.LogWarning("The Hall of Fame was not changed: {Problem}.", problem);
		await _messageService.SaySomethingWentWrong(ctx.Channel, caller, ctx.Guild.Name, HofUpdateText.Problem(problem), MessageSeverity.Warning);
		return false;
	}

	[Command("RestoreHOF")]
	[RequireBotRoles(BotRole.Administrator, BotRole.DiscordAdmin)]
	[Aliases("herstelhof")]
	[Description("Zet een back-up van de Hall Of Fame terug: de laatste die anders is dan nu, of die met het opgegeven nummer. Toont eerst een voorbeeld; pas na het antwoord 'ja' wordt er iets aangepast.")]
	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	public Task RestoreHof(CommandContext ctx, int nummer = 0)
	{
		return HandleRestoreHof(new CommandContextWrapper(ctx), nummer);
	}

	internal async Task HandleRestoreHof(IDiscordCommandContext ctx, int number = 0)
	{
		await RunHofChangeAsync(ctx, async caller =>
		{
			await _messageService.ConfirmCommandExecuting(ctx.Message);
			await ConfirmOutcome(ctx, await RestoreHof(ctx, caller, number));
		});
	}

	/// <returns><c>false</c> when something went wrong; not when there was nothing to do or it was not confirmed.</returns>
	private async Task<bool> RestoreHof(IDiscordCommandContext ctx, IDiscordMember caller, int number)
	{
		HofBackupResult preview = await _hallOfFameService.PreviewBackup(ctx.Guild, number);

		if (preview.Problem != HofUpdateProblem.None)
		{
			return await SayHofProblem(ctx, caller, preview.Problem);
		}

		if (preview.Messages == 0)
		{
			_logger.LogInformation("Hall of Fame backup not put back: the Hall of Fame is the same.");
			await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**De Hall Of Fame is al gelijk aan de back-up.**", MessageSeverity.Information);
			return true;
		}

		if (!await AskHofConfirmation(ctx, caller, HofUpdateText.RestorePreview(preview, HofConfirmationTimeoutInMinutes), "restore"))
		{
			return true;
		}

		HofBackupResult result = await _hallOfFameService.RestoreBackup(ctx.Guild, preview.Backup!);

		if (result.Problem != HofUpdateProblem.None)
		{
			return await SayHofProblem(ctx, caller, result.Problem);
		}

		await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, HofUpdateText.RestoreSummary(result), result.Failed == 0 ? MessageSeverity.Information : MessageSeverity.Warning);
		return result.Failed == 0;
	}

	[Command("RemovePlayerHOF")]
	[RequireBotRoles(BotRole.DiscordAdmin, BotRole.Deputy)]
	[Aliases("verwijderspelerhof")]
	[Description("Verwijdert een bepaalde persoon van de HOF. (Hoofdlettergevoelig)")]
	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	public Task RemovePlayerFromHOF(CommandContext ctx, string naam)
	{
		return HandleRemovePlayerFromHOF(new CommandContextWrapper(ctx), naam);
	}

	internal async Task HandleRemovePlayerFromHOF(IDiscordCommandContext ctx, string naam)
	{
		await RunHofChangeAsync(ctx, async caller =>
		{
			if (Guard.ReturnIfNull(ctx.Guild.GetChannel(_options.ChannelIds.HallOfFame), _logger, "Hall Of Fame channel", out IDiscordChannel hallOfFameChannel))
			{
				await _messageService.SaySomethingWentWrong(ctx.Channel, caller, ctx.Guild.Name, HofChannelNotFound, MessageSeverity.Warning);
				await _messageService.ConfirmCommandFailed(ctx.Message);
				return;
			}

			await _messageService.ConfirmCommandExecuting(ctx.Message);
			naam = naam.Replace(Constants.UNDERSCORE_REPLACEMENT_CHAR, '_');
			naam = naam.Replace('_', Constants.UNDERSCORE_REPLACEMENT_CHAR);

			HofPlayerChange change = await _hallOfFameService.RemovePlayer(hallOfFameChannel, naam);
			bool foundAtLeastOnce = change.ChangedTiers.Count > 0 || change.FailedTiers.Count > 0;

			foreach (int tier in change.ChangedTiers)
			{
				_logger.LogInformation("Removed {PlayerName} from the tier {Tier} Hall of Fame.", naam, tier);
				await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**" + naam + " werd verwijderd uit tier " + TierText.ToRoman(tier) + "**", MessageSeverity.Information);
			}

			await SayFailedTiers(ctx, caller, naam, change.FailedTiers);

			if (!foundAtLeastOnce)
			{
				_logger.LogInformation("{PlayerName} does not appear in the Hall of Fame; nothing removed.", naam);
				await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**Persoon met `" + naam + "` als naam komt niet voor in de HOF.**", MessageSeverity.Warning);
			}
			await ConfirmOutcome(ctx, foundAtLeastOnce && change.FailedTiers.Count == 0);
		});
	}

	[Command("RenamePlayerHOF")]
	[RequireBotRoles(BotRole.DiscordAdmin, BotRole.Deputy)]
	[Aliases("hernoemspelerhof")]
	[Description("Verandert de naam in de HOF naar een andere naam. (Hoofdlettergevoelig)")]
	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	public Task RenamePlayerHOF(CommandContext ctx, string oldName, string niewe_naam)
	{
		return HandleRenamePlayerHOF(new CommandContextWrapper(ctx), oldName, niewe_naam);
	}

	internal async Task HandleRenamePlayerHOF(IDiscordCommandContext ctx, string oldName, string niewe_naam)
	{
		await RunHofChangeAsync(ctx, async caller =>
		{
			if (Guard.ReturnIfNull(ctx.Guild.GetChannel(_options.ChannelIds.HallOfFame), _logger, "Hall Of Fame channel", out IDiscordChannel hallOfFameChannel))
			{
				await _messageService.SaySomethingWentWrong(ctx.Channel, caller, ctx.Guild.Name, HofChannelNotFound, MessageSeverity.Warning);
				await _messageService.ConfirmCommandFailed(ctx.Message);
				return;
			}

			await _messageService.ConfirmCommandExecuting(ctx.Message);
			oldName = oldName.Replace(Constants.UNDERSCORE_REPLACEMENT_CHAR, '_');
			oldName = oldName.Replace('_', Constants.UNDERSCORE_REPLACEMENT_CHAR);
			niewe_naam = niewe_naam.Replace('_', Constants.UNDERSCORE_REPLACEMENT_CHAR);

			HofPlayerChange change = await _hallOfFameService.RenamePlayer(hallOfFameChannel, oldName, niewe_naam);
			bool foundAtLeastOnce = change.ChangedTiers.Count > 0 || change.FailedTiers.Count > 0;

			foreach (int tier in change.ChangedTiers)
			{
				_logger.LogInformation("Renamed {OldName} to {NewName} in the tier {Tier} Hall of Fame.", oldName, niewe_naam, tier);
				await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**" + oldName + " werd veranderd naar " + niewe_naam + " in tier " + TierText.ToRoman(tier) + "**", MessageSeverity.Information);
			}

			await SayFailedTiers(ctx, caller, oldName, change.FailedTiers);

			if (!foundAtLeastOnce)
			{
				_logger.LogInformation("{OldName} does not appear in the Hall of Fame; nothing renamed.", oldName);
				await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**Persoon met `" + oldName + "` als naam komt niet voor in de HOF.**", MessageSeverity.Warning);
			}
			await ConfirmOutcome(ctx, foundAtLeastOnce && change.FailedTiers.Count == 0);
		});
	}

	private async Task SayFailedTiers(IDiscordCommandContext ctx, IDiscordMember caller, string playerName, IReadOnlyList<int> failedTiers)
	{
		foreach (int tier in failedTiers)
		{
			// The service logged the error itself.
			_logger.LogWarning("The tier {Tier} Hall of Fame could not be changed (completely) for {PlayerName}.", tier, playerName);
			await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name,
				$"**Tier {TierText.ToRoman(tier)} kon niet (helemaal) aangepast worden, dus {playerName} kan daar nog in staan.** Zie het log en voer het commando later nog eens uit.", MessageSeverity.Error);
		}
	}

	[Command("hof")]
	[RequireBotRoles(BotRole.Nlbe, BotRole.Nlbe2)]
	[Description("Geeft een lijst van de spelers die in de Hall of Fame voorkomen.")]
	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	public Task Hof(CommandContext ctx)
	{
		return HandleHof(new CommandContextWrapper(ctx));
	}

	internal async Task HandleHof(IDiscordCommandContext ctx)
	{
		await RunCommandAsync(ctx, async caller =>
		{
			await _messageService.ConfirmCommandExecuting(ctx.Message);
			List<Tuple<string, List<TankHof>>> playerList = await _hallOfFameService.GetTankHofsPerPlayer(ctx.Guild);
			playerList = [.. playerList.OrderByDescending(x => x.Item2.Count).ThenBy(x => x.Item1, StringComparer.OrdinalIgnoreCase)];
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
	[RequireBotRoles(BotRole.Nlbe, BotRole.Nlbe2)]
	[Aliases("hofp")]
	[Description("Geeft een lijst van plekken dat de speler in de Hall Of Fame gehaald heeft.")]
	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	public Task HofPlayer(CommandContext ctx, string name)
	{
		return HandleHofPlayer(new CommandContextWrapper(ctx), name);
	}

	internal async Task HandleHofPlayer(IDiscordCommandContext ctx, string name)
	{
		await RunCommandAsync(ctx, async caller =>
		{
			name = name.Replace('_', Constants.UNDERSCORE_REPLACEMENT_CHAR);
			await _messageService.ConfirmCommandExecuting(ctx.Message);
			List<Tuple<string, List<TankHof>>> playerList = await _hallOfFameService.GetTankHofsPerPlayer(ctx.Guild);
			playerList.Reverse();
			Tuple<string, List<TankHof>>? player = playerList.FirstOrDefault(p => name.ToLower().Equals(p.Item1.ToLower()));
			string displayName = name.Replace(Constants.UNDERSCORE_REPLACEMENT_CHAR, '_');

			if (player == null)
			{
				_logger.LogInformation("Hall of Fame places not shown: {PlayerName} has no places.", displayName);
			}

			EmbedOptions embedOptions = new()
			{
				Title = "Hall Of Fame plekken van " + displayName,
				Description = player != null ? string.Empty : "Deze speler heeft nog geen plekken in de Hall Of Fame gehaald.",
				Fields = player != null ? CreateHofPlayerFields(player.Item2) : [],
			};
			await _messageService.CreateEmbed(ctx.Channel, embedOptions);
			await _messageService.ConfirmCommandExecuted(ctx.Message);
		});
	}

	/// <summary>
	/// One field per tier, each with a code block that lists the places of the player per tank.
	/// </summary>
	private static List<EmbedField> CreateHofPlayerFields(List<TankHof> tanks)
	{
		List<EmbedField> fields = [];
		List<int> alreadyUsedTiers = [];
		List<string> alreadyUsedTanks = [];
		StringBuilder sb = new();
		bool firstTime = true;
		int lastTier = 0;

		foreach (TankHof tank in tanks)
		{
			if (!alreadyUsedTiers.Contains(tank.Tier))
			{
				alreadyUsedTiers.Add(tank.Tier);
				alreadyUsedTanks = [];

				if (lastTier > 0)
				{
					sb.Append("```");
					fields.Add(CreateHofTierField(lastTier, sb));
					sb = new StringBuilder();
				}

				sb.Append("```");
			}

			if (!firstTime)
			{
				sb.Append('\n');
			}

			firstTime = false;

			if (!alreadyUsedTanks.Contains(tank.Tank))
			{
				alreadyUsedTanks.Add(tank.Tank);

				if (alreadyUsedTanks.Count > 1)
				{
					sb.Append('\n');
				}
			}

			AppendHofTankLine(sb, tank);
			lastTier = tank.Tier;
		}

		sb.Append("```");
		fields.Add(CreateHofTierField(lastTier, sb));
		return fields;
	}

	private static EmbedField CreateHofTierField(int tier, StringBuilder text)
	{
		return new EmbedField
		{
			Name = TierText.Format(tier),
			Inline = false,
			Value = text.ToString()
		};
	}

	private static void AppendHofTankLine(StringBuilder sb, TankHof tank)
	{
		int shownLength = Math.Min(tank.Tank.Length, MAX_TANK_NAME_LENGTH_IN_WOTB);
		sb.Append(tank.Tank[..shownLength]);
		sb.Append(' ', MAX_TANK_NAME_LENGTH_IN_WOTB + 2 - shownLength);
		sb.Append("nr." + tank.Place.ToString());
		sb.Append(' ', 7);
		sb.Append(tank.Damage + " dmg");
	}

	private static List<string> GetSearchTermAndCondition(params string[] parameter)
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
