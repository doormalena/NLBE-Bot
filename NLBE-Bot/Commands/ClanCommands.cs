namespace NLBE_Bot.Commands;

using DSharpPlus.CommandsNext;
using DSharpPlus.CommandsNext.Attributes;
using Microsoft.Extensions.Logging;
using NLBE_Bot.Helpers;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Models;
using NLBE_Bot.Services;
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading.Tasks;
using WorldOfTanksBlitzApi.Interfaces;
using WorldOfTanksBlitzApi.Models;

/// <summary>
/// The commands that show a WoTB clan and its members.
/// </summary>
[RequireConfiguredServer]
[RequireCommandsEnabled]
internal class ClanCommands(ILogger<ClanCommands> logger,
							BotServices services,
							WotbLookups lookups) : BotCommandModule(logger, services.Messages)
{
	private readonly ILogger<ClanCommands> _logger = logger ?? throw new ArgumentNullException(nameof(logger));
	private readonly IClansRepository _clanRepository = lookups?.Clans ?? throw new ArgumentNullException(nameof(lookups));
	private readonly IMessageService _messageService = services?.Messages ?? throw new ArgumentNullException(nameof(services));
	private readonly IUserService _userService = services.Users;
	private readonly IClanService _clanService = services.Clans;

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
}
