namespace NLBE_Bot.Services;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NLBE_Bot.Configuration;
using NLBE_Bot.Helpers;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using WorldOfTanksBlitzApi;
using WorldOfTanksBlitzApi.Interfaces;
using WorldOfTanksBlitzApi.Models;

internal class ClanRoleRequestService(IOptions<BotOptions> options,
									  ILogger<ClanRoleRequestService> logger,
									  IAccountsRepository accountsRepository,
									  IClansRepository clansRepository) : IClanRoleRequestService
{
	private readonly BotOptions _options = options?.Value ?? throw new ArgumentNullException(nameof(options));
	private readonly ILogger<ClanRoleRequestService> _logger = logger ?? throw new ArgumentNullException(nameof(logger));
	private readonly IAccountsRepository _accountsRepository = accountsRepository ?? throw new ArgumentNullException(nameof(accountsRepository));
	private readonly IClansRepository _clansRepository = clansRepository ?? throw new ArgumentNullException(nameof(clansRepository));

	public async Task<bool> RequestClanRoleAsync(IDiscordGuild guild, IDiscordMember member)
	{
		if (member.Roles?.Any(role => role.Id == _options.RoleIds.Nlbe || role.Id == _options.RoleIds.Nlbe2) == true)
		{
			_logger.LogDebug("{Username} already has a clan role; the deputies are not asked.", member.Username);
			return false;
		}

		string playerName = InGameName.PlayerNameOf(member.DisplayName);
		string? clanTag = await GetNlbeClanTagAsync(member, playerName);

		if (clanTag == null ||
			Guard.ReturnIfNull(guild.GetChannel(_options.ChannelIds.Deputies), _logger, "Deputies channel", out IDiscordChannel deputiesChannel))
		{
			return false;
		}

		return await PostRequestAsync(guild, deputiesChannel, member, playerName, clanTag);
	}

	/// <summary>
	/// The tag of the player's clan in the game when it is one of the NLBE clans; <c>null</c> for another clan, no clan, an unknown
	/// player or a failed lookup. The daily nickname check then still reports a missing clan role.
	/// </summary>
	private async Task<string?> GetNlbeClanTagAsync(IDiscordMember member, string playerName)
	{
		try
		{
			IReadOnlyList<WotbAccountListItem> accounts = await _accountsRepository.SearchByNameAsync(SearchType.Exact, playerName, 1);
			WotbAccountClanInfo? clanInfo = accounts.Count == 0 ? null : await _clansRepository.GetAccountClanInfoAsync(accounts[0].AccountId);

			if (clanInfo?.ClanId is long clanId && _options.ClanIds.Contains(clanId))
			{
				return clanInfo.Clan.Tag;
			}

			_logger.LogDebug("WoTB player {PlayerName} of {Username} is not in an NLBE clan; the deputies are not asked.", playerName, member.Username);
		}
		catch (Exception ex)
		{
			_logger.LogWarning(ex, "Could not look up the clan of {Username} (WoTB player {PlayerName}); the deputies are not asked to check the clan role.", member.Username, playerName);
		}

		return null;
	}

	private async Task<bool> PostRequestAsync(IDiscordGuild guild, IDiscordChannel deputiesChannel, IDiscordMember member, string playerName, string clanTag)
	{
		string clan = InGameName.Format(clanTag);
		IDiscordEmbed embed = MessageStyle.CreateEmbed(MessageSeverity.Warning, "Clanrol controleren",
			$"{member.Mention} gaf bij de registratie de spelersnaam **{InGameName.Format(playerName)}** op. Die speler zit in het spel bij **{clan}**, maar het lid heeft de clanrol nog niet.\n\n" +
			"**Deputies:** controleer of het account echt van dit lid is en meld dat hier.\n" +
			$"**Discord-admins:** geef na die bevestiging de rol **{clan}**. De bot zet de clantag er daarna zelf bij.");

		try
		{
			// The mentions go next to the embed: a mention in an embed notifies nobody.
			string mentions = GetMentions(guild, clanTag);
			await (mentions.Length == 0 ? deputiesChannel.SendMessageAsync(embed) : deputiesChannel.SendMessageAsync(mentions, embed));
			_logger.LogInformation("Asked the deputies to check {Username} (WoTB player {PlayerName}) and the Discord admins to give them the clan role {ClanTag}.", member.Username, playerName, clanTag);
			return true;
		}
		catch (Exception ex)
		{
			_logger.LogError(ex, "Could not ask the deputies to check {Username} (WoTB player {PlayerName}) for the clan role {ClanTag}. Give the bot's role View Channel, Send Messages and Embed Links in the Deputies channel.", member.Username, playerName, clanTag);
			return false;
		}
	}

	/// <summary>
	/// The deputies check the account, and a Discord admin gives the role: deputies can't give roles on Discord. A role that does not
	/// exist is logged and left out.
	/// </summary>
	private string GetMentions(IDiscordGuild guild, string clanTag)
	{
		IDiscordRole? adminRole = Guard.ReturnIfNull(guild.GetRole(_options.RoleIds.DiscordAdmin), _logger, "Discord admin role", out IDiscordRole role) ? null : role;
		return string.Join(' ', new[] { GetDeputyRole(guild, clanTag), adminRole }.OfType<IDiscordRole>().Select(mentionedRole => mentionedRole.Mention));
	}

	/// <summary>
	/// The deputy role of the clan, or the role of all deputies when the clan has none in the configuration or on the server.
	/// </summary>
	private IDiscordRole? GetDeputyRole(IDiscordGuild guild, string clanTag)
	{
		ulong clanDeputyRoleId = clanTag switch
		{
			"NLBE" => _options.RoleIds.DeputyNlbe,
			"NLBE2" => _options.RoleIds.DeputyNlbe2,
			_ => 0
		};
		IDiscordRole? clanDeputyRole = clanDeputyRoleId == 0 ? null : guild.GetRole(clanDeputyRoleId);

		if (clanDeputyRole != null)
		{
			return clanDeputyRole;
		}

		return Guard.ReturnIfNull(guild.GetRole(_options.RoleIds.Deputy), _logger, "Deputy role", out IDiscordRole deputyRole) ? null : deputyRole;
	}
}
