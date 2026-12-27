namespace NLBE_Bot.Services;

using Microsoft.Extensions.Logging;
using NLBE_Bot.Helpers;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using WorldOfTanksBlitzApi;
using WorldOfTanksBlitzApi.Interfaces;
using WorldOfTanksBlitzApi.Models;

internal class ClanService(IMessageService messageService,
						   IClansRepository clanRepository,
						   TimeProvider timeProvider,
						   ILogger<ClanService> logger) : IClanService
{
	private readonly IMessageService _messageService = messageService ?? throw new ArgumentNullException(nameof(messageService));
	private readonly IClansRepository _clanRepository = clanRepository ?? throw new ArgumentNullException(nameof(clanRepository));
	private readonly TimeProvider _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
	private readonly ILogger<ClanService> _logger = logger ?? throw new ArgumentNullException(nameof(logger));

	public async Task ShowClanInfo(IDiscordChannel channel, WotbClanInfo clan)
	{
		List<EmbedField> embedFields = [];
		EmbedField field1 = new()
		{
			Name = "Clannaam",
			Value = clan.Name.AdaptToChat(),
			Inline = true
		};
		embedFields.Add(field1);
		EmbedField field2 = new()
		{
			Name = "Aantal leden",
			Value = clan.MembersCount.ToString(),
			Inline = true
		};
		embedFields.Add(field2);
		EmbedField field3 = new()
		{
			Name = "ClanID",
			Value = clan.ClanId.ToString(),
			Inline = true
		};
		embedFields.Add(field3);
		EmbedField field4 = new()
		{
			Name = "ClanTag",
			Value = clan.Tag.AdaptToChat(),
			Inline = true
		};
		embedFields.Add(field4);
		if (clan.CreatedAt.HasValue)
		{
			EmbedField field5 = new()
			{
				Name = "Gemaakt op"
			};
			string[] splitted = clan.CreatedAt.Value.ToLocalTime(_timeProvider).ConvertToDate().Split(' ');
			field5.Value = splitted[0] + " " + splitted[1];
			field5.Inline = true;
			embedFields.Add(field5);
		}
		EmbedField field6 = new()
		{
			Name = "Clan motto",
			Value = clan.Motto.AdaptLink().AdaptToChat(),
			Inline = false
		};
		embedFields.Add(field6);
		EmbedField field7 = new()
		{
			Name = "Clan beschrijving",
			Value = clan.Description.AdaptLink().AdaptToChat(),
			Inline = false
		};
		embedFields.Add(field7);

		EmbedOptions embedOptions = new()
		{
			Title = "Info over " + clan.Name.AdaptToChat(),
			Fields = embedFields,
		};
		await _messageService.CreateEmbed(channel, embedOptions);
	}

	public async Task<WotbClanListItem?> SearchForClan(IDiscordChannel channel, IDiscordMember member, string guildName, string name, bool loadMembers, IDiscordUser user)
	{
		IReadOnlyList<WotbClanListItem> clans = await _clanRepository.SearchByNameAsync(SearchType.StartsWith, name, loadMembers);
		int aantalClans = clans.Count;
		List<WotbClanListItem> clanList = [];
		clanList.AddRange(from WotbClanListItem clan in clans
						  where name.ToLower().Equals(clan.Tag.ToLower())
						  select clan);

		if (clanList.Count > 1)
		{
			// The tags all match the search term, so the name and member count tell the clans apart.
			StringBuilder sbFound = new();
			for (int i = 0; i < clanList.Count; i++)
			{
				sbFound.AppendLine(i + 1 + ". **" + clanList[i].Tag + "** - " + clanList[i].Name + " (" + clanList[i].MembersCount + " leden)");
			}
			if (sbFound.Length < 1024)
			{
				// The tags are the same, so the clan is chosen by its name.
				int index = await _messageService.WaitForReply(channel, user, sbFound.ToString(), [.. clanList.Select(clan => clan.Name)]);
				if (index >= 0)
				{
					return clanList[index];
				}

				_logger.LogInformation("Clan search for {SearchTerm} ended without a clan: no clan was chosen from {Count} matching tags.", name, clanList.Count);
			}
			else
			{
				_logger.LogInformation("Clan search for {SearchTerm} ended without a clan: {Count} matching tags are too many to choose from.", name, clanList.Count);
				await _messageService.SayBeMoreSpecific(channel);
			}
		}
		else if (clanList.Count == 1)
		{
			return clanList[0];
		}
		else if (clanList.Count == 0)
		{
			_logger.LogInformation("Clan search for {SearchTerm} found no clan with that tag among {Count} result(s).", name, aantalClans);
			await _messageService.SendMessage(channel, member, guildName, "**Clan(" + name + ") is niet gevonden! (In een lijst van " + aantalClans + " clans)**", MessageSeverity.Warning);
		}

		return null;
	}
}
