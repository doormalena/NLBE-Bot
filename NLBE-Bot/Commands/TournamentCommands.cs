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
using System.Text;
using System.Threading.Tasks;
using WorldOfTanksBlitzApi.Models;

/// <summary>
/// The commands of the tournaments, registered when <see cref="FeaturesOptions.Tournaments"/> is on.
/// </summary>
[RequireConfiguredServer]
[RequireCommandsEnabled]
internal class TournamentCommands(ILogger<TournamentCommands> logger,
								  IOptions<BotOptions> options,
								  IDiscordMessageUtils discordMessageUtils,
								  BotServices services) : BotCommandModule(logger, services.Messages)
{
	private readonly ILogger<TournamentCommands> _logger = logger ?? throw new ArgumentNullException(nameof(logger));
	private readonly BotOptions _options = options?.Value ?? throw new ArgumentNullException(nameof(options));
	private readonly IDiscordMessageUtils _discordMessageUtils = discordMessageUtils ?? throw new ArgumentNullException(nameof(discordMessageUtils));
	private readonly IMessageService _messageService = services?.Messages ?? throw new ArgumentNullException(nameof(services));
	private readonly ITournamentService _tournamentService = services.Tournaments;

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
}
