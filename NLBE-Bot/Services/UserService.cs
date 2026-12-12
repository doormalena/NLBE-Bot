namespace NLBE_Bot.Services;

using DSharpPlus.Entities;
using DSharpPlus.Exceptions;
using DSharpPlus.Net.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NLBE_Bot.Configuration;
using NLBE_Bot.Helpers;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Models;
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using WorldOfTanksBlitzApi;
using WorldOfTanksBlitzApi.Interfaces;
using WorldOfTanksBlitzApi.Models;

internal class UserService(ILogger<UserService> logger,
						   IMessageService messageService,
						   IAccountsRepository accountRepository,
						   IClansRepository clanRepository,
						   IOptions<BotOptions> options) : IUserService
{
	private readonly BotOptions _options = options?.Value ?? throw new ArgumentNullException(nameof(options));
	private readonly ILogger<UserService> _logger = logger ?? throw new ArgumentNullException(nameof(logger));
	private readonly IMessageService _messageService = messageService ?? throw new ArgumentNullException(nameof(messageService));
	private readonly IAccountsRepository _accountRepository = accountRepository ?? throw new ArgumentNullException(nameof(accountRepository));
	private readonly IClansRepository _clanRepository = clanRepository ?? throw new ArgumentNullException(nameof(clanRepository));

	public async Task<IDiscordMember?> GetDiscordMember(IDiscordGuild guild, ulong userID)
	{
		return await guild.GetMemberAsync(userID);
	}

	public async Task<bool> ChangeMemberNickname(IDiscordMember member, string nickname)
	{
		string oldNickname = member.DisplayName;

		try
		{
			void mem(MemberEditModel item)
			{
				item.Nickname = nickname;
				item.AuditLogReason = "Changed by NLBE-Bot in compliance with the server rules.";
			}
			await member.ModifyAsync(mem);
			_logger.LogInformation("Nickname of {Username} changed from {OldNickname} to {Nickname}.", member.Username, oldNickname, nickname);
			return true;
		}
		catch (Exception ex) when (ex is UnauthorizedException or UnauthorizedAccessException)
		{
			throw new UnauthorizedAccessException("Failed to update member nickname due to insufficient permissions.", ex);
		}
		catch (Exception ex)
		{
			_logger.LogError(ex, "Failed to change the nickname of {Username} from {OldNickname} to {Nickname}.", member.Username, oldNickname, nickname);
			return false;
		}
	}

	public string UpdateName(IDiscordMember member, string oldName)
	{
		string returnString = oldName;
		IEnumerable<IDiscordRole> memberRoles = member.Roles;
		if (oldName.Contains('[') && oldName.Contains(']'))
		{
			string[] splitted = oldName.Split('[');
			StringBuilder sb = new();
			if (oldName.StartsWith('['))
			{
				for (int i = 1; i < splitted.Length; i++)
				{
					sb.Append(splitted[i]);
				}
				splitted = sb.ToString().Split(']');

				sb.Clear();

				foreach (IDiscordRole role in memberRoles)
				{
					if (IsClanRole(role))
					{
						if (!oldName.StartsWith("[" + role.Name + "]"))
						{
							returnString = oldName.Replace("[" + splitted[0] + "]", "[" + role.Name + "]");
						}
						if (!returnString.StartsWith("[" + role.Name + "] "))
						{
							returnString = returnString.Replace("[" + role.Name + "]", "[" + role.Name + "] ");
						}
						break;
					}
				}
			}
			else
			{
				foreach (IDiscordRole role in memberRoles)
				{
					if (IsClanRole(role))
					{
						if (oldName.StartsWith(role.Name + "] "))
						{
							returnString = "[" + oldName;
						}
						else
						{
							for (int i = 1; i < splitted.Length; i++)
							{
								if (i > 1)
								{
									sb.Append('[');
								}
								sb.Append(splitted[i]);
							}
							splitted = sb.ToString().Split(']');
							sb = new StringBuilder();
							for (int i = 1; i < splitted.Length; i++)
							{
								if (i > 1)
								{
									sb.Append(']');
								}
								sb.Append(splitted[i]);
							}
							returnString = "[" + role.Name + "] " + sb.ToString();
						}
					}
				}
			}

		}
		else if (oldName.Contains('['))
		{
			foreach (IDiscordRole role in memberRoles)
			{
				if (IsClanRole(role))
				{
					if (!oldName.StartsWith("[" + role.Name))
					{
						string[] splitted = oldName.Split(' ');
						if (splitted.Length > 1)
						{
							StringBuilder sb = new();
							for (int i = 1; i < splitted.Length; i++)
							{
								if (i > 1)
								{
									sb.Append(' ');
								}
								sb.Append(splitted[i]);
							}
							returnString = "[" + role.Name + "] " + sb.ToString();
						}
						else
						{
							returnString = "[" + role.Name + "] " + oldName.Replace("[", string.Empty);
						}
					}
					else
					{
						string[] splitted = oldName.Split(' ');
						if (splitted.Length > 1)
						{
							StringBuilder sb = new();
							for (int i = 1; i < splitted.Length; i++)
							{
								if (i > 1)
								{
									sb.Append(' ');
								}
								sb.Append(splitted[i]);
							}
							returnString = "[" + role.Name + "] " + sb.ToString();
						}
						else
						{
							returnString = oldName.Replace("[" + role.Name, "[" + role.Name + "] ") + oldName.Replace("[" + role.Name, string.Empty);
						}
					}
				}
			}
		}
		else if (oldName.Contains(']'))
		{
			foreach (IDiscordRole role in memberRoles)
			{
				if (IsClanRole(role))
				{
					if (!oldName.StartsWith(role.Name + "]"))
					{
						string[] splitted = oldName.Split(' ');
						if (splitted.Length > 1)
						{
							StringBuilder sb = new();
							for (int i = 1; i < splitted.Length; i++)
							{
								if (i > 1)
								{
									sb.Append(' ');
								}
								sb.Append(splitted[i]);
							}
							returnString = "[" + role.Name + "] " + sb.ToString().Replace("]", string.Empty);
						}
						else
						{
							returnString = "[" + role.Name + "] " + oldName.Replace("]", string.Empty);
						}
					}
					else
					{
						string[] splitted = oldName.Split(' ');
						if (splitted.Length > 1)
						{
							StringBuilder sb = new();
							for (int i = 1; i < splitted.Length; i++)
							{
								if (i > 1)
								{
									sb.Append(' ');
								}
								sb.Append(splitted[i]);
							}
							returnString = "[" + role.Name + "] " + sb.ToString();
						}
						else
						{
							returnString = oldName.Replace(role.Name + "]", "[" + role.Name + "] ") + oldName.Replace("]" + role.Name, string.Empty);
						}
					}
				}
			}
		}
		else
		{
			foreach (IDiscordRole role in memberRoles)
			{
				if (IsClanRole(role))
				{
					string[] splitted = oldName.Split(' ');
					if (splitted.Length > 1)
					{
						StringBuilder sb = new();
						for (int i = 0; i < splitted.Length; i++)
						{
							if (i > 0)
							{
								sb.Append(' ');
							}
							if (!splitted[i].Equals(string.Empty) && !splitted[i].Equals(" "))
							{
								sb.Append(splitted[i]);
							}
						}
						returnString = "[" + role.Name + "] " + sb.ToString();
					}
					else
					{
						returnString = "[" + role.Name + "] " + oldName;
					}
				}
			}
		}

		bool isFromNLBE = false;
		foreach (IDiscordRole role in member.Roles)
		{
			if (IsClanRole(role))
			{
				isFromNLBE = true;
			}
		}
		if (!isFromNLBE && (returnString.StartsWith("[NLBE]") || returnString.StartsWith("[NLBE2]")))
		{
			returnString = returnString.Replace("[NLBE2]", "[]").Replace("[NLBE]", "[]");
		}

		while (returnString.EndsWith(' '))
		{
			returnString = returnString.Remove(returnString.Length - 1);
		}

		return returnString;
	}

	public WotbPlayerNameInfo GetWotbPlayerNameFromDisplayName(string displayName)
	{
		// Pattern: optional [CLAN] (with or without space), then player name
		// Examples matched: "[TAG] Player", "[NLBE]John", "[] NoClanTagName", "NoClanTagName"
		Match match = Regex.Match(displayName, @"^(?:\[(?<clan>[^\]]*)\]\s*)?(?<player>.+)$", RegexOptions.NonBacktracking);
		if (match.Success)
		{
			string clanTag = match.Groups["clan"].Success ? $"[{match.Groups["clan"].Value}]" : string.Empty;
			string playerName = match.Groups["player"].Value.Trim();
			return new WotbPlayerNameInfo(clanTag, playerName);
		}

		// Fallback: no match, treat whole as player name
		return new WotbPlayerNameInfo(string.Empty, displayName.Trim());
	}

	public async Task<string?> GetExpectedNicknameAsync(string playerName)
	{
		IReadOnlyList<WotbAccountListItem> accounts = await _accountRepository.SearchByNameAsync(SearchType.Exact, playerName, 1);

		if (accounts.Count == 0)
		{
			return null;
		}

		WotbAccountListItem account = accounts[0];
		WotbAccountClanInfo? clanInfo = await _clanRepository.GetAccountClanInfoAsync(account.AccountId);
		return FormatNickname(clanInfo?.Clan?.Tag, account.Nickname);
	}

	/// <summary>
	/// Formats a nickname as the server rules require: <c>[CLAN] PlayerName</c>, with empty brackets when there is no clan tag.
	/// </summary>
	internal static string FormatNickname(string? clanTag, string playerName)
	{
		return $"[{clanTag}] {playerName}";
	}

	public async Task ShowMemberInfo(IDiscordChannel channel, object? gebruiker)
	{
		EmbedOptions? embedOptions = gebruiker switch
		{
			IDiscordMember discordMember => CreateMemberInfo(discordMember),
			WotbAccountInfo account => await CreateAccountInfo(account),
			DiscordUser discordUser => CreateUserInfo(discordUser),
			_ => null
		};

		if (embedOptions != null)
		{
			await _messageService.CreateEmbed(channel, embedOptions);
		}
	}

	private static DEF InlineField(string name, string value)
	{
		return new DEF { Name = name, Value = value, Inline = true };
	}

	private static EmbedOptions CreateMemberInfo(IDiscordMember discordMember)
	{
		string roles = string.Join(", ", discordMember.Roles.Select(role => role.Name.Replace('_', '▁')));
		List<DEF> deflist =
		[
			InlineField("Gebruiker", (discordMember.Username + "#" + discordMember.Discriminator).AdaptToChat()),
			InlineField("Bijnaam", discordMember.DisplayName.AdaptToChat()),
			InlineField("GebruikersID", discordMember.Id.ToString()),
			InlineField("Rol" + (discordMember.Roles.Count() > 1 ? "len" : string.Empty), (roles.Length > 0 ? roles : "`Had geen rol`").AdaptToChat()),
			InlineField("Gejoined op", discordMember.JoinedAt.ConvertToDate())
		];

		if (discordMember.Presence != null)
		{
			deflist.Add(InlineField("Status", FormatStatus(discordMember.Presence)));
		}

		if (discordMember.Verified == false)
		{
			deflist.Add(InlineField("Niet bevestigd!", "Dit account is niet bevestigd!"));
		}

		return new EmbedOptions
		{
			Title = "Info over " + discordMember.DisplayName.AdaptToChat() + (discordMember.IsBot ? " [BOT]" : ""),
			Fields = deflist,
			Author = new DiscordEmbedBuilder.EmbedAuthor
			{
				Name = discordMember.Username.Replace('_', '▁'),
				IconUrl = discordMember.AvatarUrl
			},
		};
	}

	[ExcludeFromCodeCoverage(Justification = "DiscordPresence cannot be created in tests.")]
	private static string FormatStatus(DiscordPresence presence)
	{
		StringBuilder sb = new();
		sb.AppendLine(presence.Status.ToString());
		if (presence.Activity?.CustomStatus?.Name != null)
		{
			sb.AppendLine(presence.Activity.CustomStatus.Name);
		}
		return sb.ToString();
	}

	private async Task<EmbedOptions> CreateAccountInfo(WotbAccountInfo account)
	{
		WotbAccountClanInfo? accountClanInfo = await _clanRepository.GetAccountClanInfoAsync(account.AccountId);

		List<DEF> deflist = [];
		try
		{
			deflist.Add(InlineField("Gebruikersnaam", account.Nickname.AdaptToChat()));
			AddClanFields(deflist, accountClanInfo);
		}
		catch (Exception ex)
		{
			_logger.LogWarning(ex, "Could not add all account details of {PlayerName} ({AccountId}) to the info message.", account.Nickname, account.AccountId);
		}

		deflist.Add(InlineField("SpelerID", account.AccountId.ToString()));
		if (account.CreatedAt.HasValue)
		{
			deflist.Add(InlineField("Gestart op", account.CreatedAt.Value.ConvertToDate()));
		}
		if (account.LastBattleTime.HasValue)
		{
			deflist.Add(InlineField("Laatst actief", account.LastBattleTime.Value.ConvertToDate()));
		}
		AddStatisticsFields(deflist, account.Statistics);

		return new EmbedOptions
		{
			Title = "Info over " + account.Nickname.AdaptToChat(),
			Fields = deflist,
			Color = Constants.BOT_COLOR,
			NextMessage = account.BlitzStars
		};
	}

	private static void AddClanFields(List<DEF> deflist, WotbAccountClanInfo? accountClanInfo)
	{
		if (accountClanInfo == null || accountClanInfo.Clan.Tag == null)
		{
			return;
		}

		deflist.Add(InlineField("Clan", accountClanInfo.Clan.Tag.AdaptToChat()));
		deflist.Add(InlineField("Rol", accountClanInfo.Role.ToString().AdaptToChat()));
		if (accountClanInfo.JoinedAt.HasValue)
		{
			deflist.Add(InlineField("Clan gejoined op", accountClanInfo.JoinedAt.Value.ConvertToDate()));
		}
	}

	private static void AddStatisticsFields(List<DEF> deflist, WotbAccountStatistics? statistics)
	{
		if (statistics?.Rating != null)
		{
			deflist.Add(InlineField("Rating (WR)", statistics.Rating.Battles > 0 ? string.Format("{0:.##}", CalculateWinRate(statistics.Rating.Wins, statistics.Rating.Battles)) : "Nog geen rating gespeeld"));
		}
		if (statistics?.All != null)
		{
			deflist.Add(InlineField("Winrate", string.Format("{0:.##}", CalculateWinRate(statistics.All.Wins, statistics.All.Battles))));
			deflist.Add(InlineField("Gem. damage", (statistics.All.DamageDealt / statistics.All.Battles).ToString()));
			deflist.Add(InlineField("Battles", statistics.All.Battles.ToString()));
		}
	}

	[ExcludeFromCodeCoverage(Justification = "DiscordUser cannot be created in tests.")]
	private static EmbedOptions CreateUserInfo(DiscordUser discordUser)
	{
		List<DEF> deflist =
		[
			InlineField("Gebruikersnaam", discordUser.Username.AdaptToChat()),
			InlineField("GebruikersID", discordUser.Id.ToString()),
			InlineField("Gecreëerd op", discordUser.CreationTimestamp.ConvertToDate())
		];
		if (discordUser.Flags.HasValue && !discordUser.Flags.Value.ToString().Equals("None"))
		{
			deflist.Add(InlineField("Discord Medailles", discordUser.Flags.Value.ToString()));
		}
		if (!string.IsNullOrEmpty(discordUser.Email))
		{
			deflist.Add(InlineField("E-mail", discordUser.Email));
		}
		if (!string.IsNullOrEmpty(discordUser.Locale))
		{
			deflist.Add(InlineField("Taal", discordUser.Locale));
		}
		if (discordUser.Presence != null)
		{
			AddPresenceFields(deflist, discordUser.Presence);
		}
		if (discordUser.PremiumType.HasValue)
		{
			deflist.Add(InlineField("Premiumtype", discordUser.PremiumType.Value.ToString()));
		}
		if (discordUser.Verified == false)
		{
			deflist.Add(InlineField("Niet bevestigd!", "Dit account is niet bevestigd!"));
		}

		return new EmbedOptions
		{
			Title = "Info over " + discordUser.Username.AdaptToChat() + "#" + discordUser.Discriminator + (discordUser.IsBot ? " [BOT]" : ""),
			Fields = deflist,
			Author = new DiscordEmbedBuilder.EmbedAuthor
			{
				Name = discordUser.Username.AdaptToChat(),
				IconUrl = discordUser.AvatarUrl
			},
		};
	}

	[ExcludeFromCodeCoverage(Justification = "DiscordPresence cannot be created in tests.")]
	private static void AddPresenceFields(List<DEF> deflist, DiscordPresence presence)
	{
		DiscordActivity? activity = presence.Activity;
		if (activity?.CustomStatus?.Name != null)
		{
			deflist.Add(InlineField("Custom status", activity.CustomStatus.Emoji?.Name + activity.CustomStatus.Name.AdaptToChat()));
		}
		if (presence.Activities != null && presence.Activities.Count > 0)
		{
			deflist.Add(InlineField("Recente activiteiten", string.Concat(presence.Activities.Select(item => LinkStream(item, ActivityName(item, item.CustomStatus?.Name.Length > 0)) + Environment.NewLine)).AdaptToChat()));
		}
		if (activity?.Name != null)
		{
			bool useCustomStatus = !string.IsNullOrEmpty(activity.CustomStatus?.Name);
			deflist.Add(InlineField("Activiteit", useCustomStatus ? ActivityName(activity, true) : LinkStream(activity, activity.Name)));
		}

		string clients = FormatClients(presence.ClientStatus);
		if (clients.Length > 0)
		{
			deflist.Add(InlineField("Op discord via", clients));
		}
	}

	[ExcludeFromCodeCoverage(Justification = "DiscordActivity cannot be created in tests.")]
	private static string ActivityName(DiscordActivity activity, bool useCustomStatus)
	{
		return useCustomStatus ? activity.CustomStatus.Emoji?.Name + activity.CustomStatus.Name : activity.Name;
	}

	[ExcludeFromCodeCoverage(Justification = "DiscordActivity cannot be created in tests.")]
	private static string LinkStream(DiscordActivity activity, string text)
	{
		return string.IsNullOrEmpty(activity.StreamUrl) ? text : "[" + text + "](" + activity.StreamUrl + ")";
	}

	[ExcludeFromCodeCoverage(Justification = "DiscordClientStatus cannot be created in tests.")]
	private static string FormatClients(DiscordClientStatus? clientStatus)
	{
		StringBuilder sb = new();
		if (clientStatus?.Desktop.HasValue == true)
		{
			sb.AppendLine("Desktop");
		}
		if (clientStatus?.Mobile.HasValue == true)
		{
			sb.AppendLine("Mobiel");
		}
		if (clientStatus?.Web.HasValue == true)
		{
			sb.AppendLine("Web");
		}
		return sb.ToString();
	}

	public List<DEF> ListInMemberEmbed(int columns, List<IDiscordMember> memberList, string searchTerm)
	{
		List<IDiscordMember> backupMemberList = [];
		backupMemberList.AddRange(memberList);
		List<StringBuilder> sbs = [];
		for (int i = 0; i < columns; i++)
		{
			sbs.Add(new StringBuilder());
		}
		int counter = 0;
		int columnCounter = 0;
		int rest = memberList.Count % columns;
		int membersPerColumn = (memberList.Count - rest) / columns;
		int amountOfMembers = memberList.Count;
		if (amountOfMembers > 0)
		{
			while (memberList.Count > 0)
			{
				try
				{
					if (searchTerm.ToLower().Contains('b'))
					{
						sbs[columnCounter].AppendLine(memberList[0].DisplayName.AdaptToChat());
					}
					else
					{
						sbs[columnCounter].AppendLine(memberList[0].Username + "#" + memberList[0].Discriminator);
					}

					//hier

					memberList.RemoveAt(0);

					if (counter == membersPerColumn + (columnCounter == columns - 1 ? rest : 0) || memberList.Count == 1)
					{
						if (columnCounter < columns - 1)
						{
							columnCounter++;
						}
						counter = 0;
					}
					else
					{
						counter++;
					}
				}
				catch (Exception ex)
				{
					_logger.LogError(ex, "Error while processing member list for embed.");
				}
			}
			List<DEF> deflist = [];
			bool firstTime = true;
			foreach (StringBuilder item in sbs)
			{
				if (item.Length > 0)
				{
					string defValue = item.ToString().AdaptToChat();
					if (defValue.Length > 1024)
					{
						return ListInMemberEmbed(columns + 1, backupMemberList, searchTerm);
					}
					string[] splitted = item.ToString().Split(Environment.NewLine);
					string firstChar = splitted[0].RemoveSyntax().Substring(0, 1);
					string lastChar = string.Empty;
					string defName = string.Empty;
					if (searchTerm.Contains('o') || searchTerm.Contains('c'))
					{
						if (firstTime)
						{
							firstTime = false;
							defName = "Recentst";
						}
						else
						{
							defName = item.Equals(sbs[sbs.Count - 1]) ? "minst recent" : "minder recent";
						}
					}
					else
					{
						defName = firstChar.ToUpper() + (splitted.Length > 2 ? " - " + lastChar.ToUpper() : "");
					}

					DEF newDef = new()
					{
						Inline = true,
						Name = defName.AdaptToChat(),
						Value = defValue
					};
					deflist.Add(newDef);
				}
			}
			return deflist;
		}
		return [];
	}

	public async Task<List<DEF>> ListInPlayerEmbed(int columns, List<WotbClanMember> memberList, string searchTerm, IDiscordGuild guild)
	{
		if (memberList.Count == 0)
		{
			return [];
		}

		List<string> nameList;

		if (searchTerm.Contains('d'))
		{
			IEnumerable<Task<WotbAccountInfo?>> tasks = memberList.Select(member => _accountRepository.GetByIdAsync(member.AccountId));
			List<WotbAccountInfo> wgAccountList = [.. (await Task.WhenAll(tasks)).OfType<WotbAccountInfo>().OrderByDescending(p => p.LastBattleTime)];

			nameList = [.. wgAccountList.Select(member => member.Nickname)];
		}
		else
		{
			nameList = [.. memberList.Select(member => member.AccountName)];
		}

		List<StringBuilder> sbs = [];
		for (int i = 0; i < columns; i++)
		{
			sbs.Add(new StringBuilder());
		}

		int counter = 0;
		int columnCounter = 0;
		int rest = nameList.Count % columns;
		int membersPerColumn = (nameList.Count - rest) / columns;

		IReadOnlyCollection<IDiscordMember> members = [];
		if (searchTerm.Contains('s'))
		{
			members = await guild.GetAllMembersAsync();
		}
		while (nameList.Count > 0)
		{
			try
			{
				if (searchTerm.Contains('s'))
				{
					bool found = false;
					foreach (IDiscordMember memberx in members)
					{
						string[] splittedName = memberx.DisplayName.Split(']');
						if (splittedName.Length > 1)
						{
							string tempName = splittedName[1].Trim(' ');
							if (tempName.ToLower().Equals(nameList[0].ToLower()))
							{
								sbs[columnCounter].AppendLine("`" + nameList[0] + "`");
								found = true;
								break;
							}
						}
					}
					if (!found)
					{
						sbs[columnCounter].AppendLine("**" + nameList[0].AdaptToChat() + "**");
					}
				}
				else
				{
					sbs[columnCounter].AppendLine(nameList[0].AdaptToChat());
				}

				nameList.RemoveAt(0);

				if (counter == membersPerColumn + (columnCounter == columns - 1 ? rest : 0) || nameList.Count == 1)
				{
					if (columnCounter < columns - 1)
					{
						columnCounter++;
					}
					counter = 0;
				}
				else
				{
					counter++;
				}
			}
			catch (Exception ex)
			{
				_logger.LogError(ex, "Error while processing member list for embed.");
			}
		}

		List<DEF> deflist = [];
		bool firstTime = true;
		foreach (StringBuilder item in sbs)
		{
			if (item.Length > 0)
			{
				string[] splitted = item.ToString().Split(Environment.NewLine);
				string firstChar = splitted[0].RemoveSyntax().Substring(0, 1);
				string lastChar = string.Empty;
				for (int i = splitted.Length - 1; i > 0; i--)
				{
					if (splitted[i] != string.Empty)
					{
						lastChar = splitted[i].RemoveSyntax().ToUpper().First().ToString();
						break;
					}
				}
				string defName = string.Empty;
				if (searchTerm.Contains('d'))
				{
					if (firstTime)
					{
						firstTime = false;
						defName = "Recentst";
					}
					else
					{
						defName = item.Equals(sbs[sbs.Count - 1]) ? "minst recent" : "minder recent";
					}
				}
				else
				{
					defName = firstChar.ToUpper() + (splitted.Length > 2 ? " - " + lastChar.ToUpper() : "");
				}
				DEF newDef = new()
				{
					Inline = true,
					Name = defName.AdaptToChat(),
					Value = item.ToString()
				};
				deflist.Add(newDef);
			}
		}
		return deflist;
	}

	public async Task<WotbAccountInfo?> SearchPlayer(IDiscordChannel channel, IDiscordMember member, IDiscordUser user, string guildName, string naam)
	{
		IReadOnlyList<WotbAccountListItem> searchResults = await _accountRepository.SearchByNameAsync(SearchType.StartsWith, naam);
		StringBuilder sb = new();
		int index = 0;

		if (searchResults != null)
		{
			if (searchResults.Count > 1)
			{
				int counter = 0;
				foreach (WotbAccountListItem account in searchResults)
				{
					counter++;
					sb.AppendLine(counter + ". " + account.Nickname.AdaptToChat());
				}
				index = await _messageService.WaitForReply(channel, user, sb.ToString(), searchResults.Count);
			}

			if (index >= 0 && searchResults.Count >= 1)
			{
				WotbAccountInfo? account = await _accountRepository.GetByIdAsync(searchResults[index].AccountId);
				await ShowMemberInfo(channel, account);
				return account;
			}
			else
			{
				await _messageService.SendMessage(channel, member, guildName, "**Gebruiker (**`" + naam + "`**) kon niet gevonden worden!**");
			}
		}
		else
		{
			await _messageService.SendMessage(channel, member, guildName, "**Gebruiker (**`" + naam.AdaptToChat() + "`**) kon niet gevonden worden!**");
		}

		return null;
	}

	private static double CalculateWinRate(int wins, int battles)
	{
		return battles == 0 ? 0 : (double) wins / battles * 100;
	}

	private bool IsClanRole(IDiscordRole role)
	{
		return role.Id == _options.RoleIds.Nlbe || role.Id == _options.RoleIds.Nlbe2;
	}
}
