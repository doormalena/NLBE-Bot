namespace NLBE_Bot.Services;

using DSharpPlus;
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
						   IOptions<BotOptions> options,
						   TimeProvider timeProvider) : IUserService
{
	/// <summary>
	/// The tags of the NLBE clans. Only members with the matching clan role may show them.
	/// </summary>
	internal static readonly HashSet<string> NlbeClanTags = new(["NLBE", "NLBE2"], StringComparer.Ordinal);

	/// <summary>
	/// The most characters Discord accepts in the value of an embed field.
	/// </summary>
	private const int MaxEmbedFieldLength = 1024;

	private readonly BotOptions _options = options?.Value ?? throw new ArgumentNullException(nameof(options));
	private readonly ILogger<UserService> _logger = logger ?? throw new ArgumentNullException(nameof(logger));
	private readonly IMessageService _messageService = messageService ?? throw new ArgumentNullException(nameof(messageService));
	private readonly IAccountsRepository _accountRepository = accountRepository ?? throw new ArgumentNullException(nameof(accountRepository));
	private readonly IClansRepository _clanRepository = clanRepository ?? throw new ArgumentNullException(nameof(clanRepository));
	private readonly TimeProvider _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));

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

	public string GetNicknameMatchingClanRole(IDiscordMember member)
	{
		return ApplyClanRole(member, member.DisplayName);
	}

	public string ApplyClanRole(IDiscordMember member, string nickname)
	{
		nickname = nickname.TrimEnd();
		IDiscordRole? clanRole = member.Roles.FirstOrDefault(IsClanRole);
		(string? clanTag, string playerName) = SplitClanTag(nickname);

		if (clanRole != null)
		{
			return FormatNickname(clanRole.Name, playerName).TrimEnd();
		}

		if (clanTag != null && NlbeClanTags.Contains(clanTag))
		{
			return FormatNickname(string.Empty, playerName).TrimEnd();
		}

		return nickname;
	}

	/// <summary>
	/// Splits a nickname into its clan tag and player name. Also reads a tag that misses a bracket (<c>[TAG Player</c>,
	/// <c>TAG] Player</c>); the tag is <c>null</c> when the nickname has none.
	/// </summary>
	internal static (string? ClanTag, string PlayerName) SplitClanTag(string nickname)
	{
		string trimmed = nickname.Trim();
		int close = trimmed.IndexOf(']');
		int space = trimmed.IndexOf(' ');

		if (trimmed.StartsWith('['))
		{
			if (close > 0)
			{
				return (trimmed[1..close].Trim(), trimmed[(close + 1)..].Trim());
			}

			// "[TAG Player": the closing bracket is missing, so the first word is the tag.
			return space < 0 ? (trimmed[1..], string.Empty) : (trimmed[1..space], trimmed[(space + 1)..].Trim());
		}

		// "TAG] Player": the opening bracket is missing.
		if (close > 0 && (space < 0 || close < space))
		{
			return (trimmed[..close], trimmed[(close + 1)..].Trim());
		}

		return (null, trimmed);
	}

	public WotbPlayerNameInfo GetWotbPlayerNameFromDisplayName(string displayName)
	{
		return ParseDisplayName(displayName);
	}

	/// <inheritdoc cref="GetWotbPlayerNameFromDisplayName"/>
	internal static WotbPlayerNameInfo ParseDisplayName(string displayName)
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
			IDiscordUser discordUser => CreateUserInfo(discordUser),
			_ => null
		};

		if (embedOptions == null)
		{
			_logger.LogWarning("Cannot show info about a {Type}.", gebruiker?.GetType().Name ?? "null");
			return;
		}

		await _messageService.CreateEmbed(channel, embedOptions);
	}

	private static EmbedField InlineField(string name, string value)
	{
		return new EmbedField { Name = name, Value = value, Inline = true };
	}

	/// <summary>
	/// The card of a Discord account: the same for everyone, followed by the fields that only a member or another user has.
	/// </summary>
	private EmbedOptions CreateAccountCard(IDiscordAccount account, string name, List<EmbedField> extraFields)
	{
		return new EmbedOptions
		{
			Title = "Info over " + name.AdaptToChat() + (account.IsBot ? " [BOT]" : ""),
			Fields =
			[
				InlineField("Gebruikersnaam", FormatUsername(account).AdaptToChat()),
				InlineField("GebruikersID", account.Id.ToString()),
				InlineField("Gecreëerd op", account.CreationTimestamp.ToLocalTime(_timeProvider).ConvertToDate()),
				.. extraFields
			],
			Author = new DiscordEmbedBuilder.EmbedAuthor
			{
				Name = account.Username, // Not escaped: Discord shows no markdown in the author of an embed.
				IconUrl = account.AvatarUrl
			}
		};
	}

	/// <summary>
	/// The username, with the discriminator only when it is a real one: bots still have one, people have a placeholder of zeros.
	/// </summary>
	private static string FormatUsername(IDiscordAccount account)
	{
		bool hasDiscriminator = !string.IsNullOrEmpty(account.Discriminator?.Trim('0'));
		return hasDiscriminator ? account.Username + "#" + account.Discriminator : account.Username;
	}

	private EmbedOptions CreateMemberInfo(IDiscordMember discordMember)
	{
		string roles = string.Join(", ", discordMember.Roles.Select(role => role.Name.Replace('_', '▁')));
		List<EmbedField> memberFields =
		[
			InlineField("Bijnaam", discordMember.DisplayName.AdaptToChat()),
			InlineField("Rol" + (discordMember.Roles.Count() > 1 ? "len" : string.Empty), (roles.Length > 0 ? roles : "`Had geen rol`").AdaptToChat()),
			InlineField("Gejoined op", discordMember.JoinedAt.ToLocalTime(_timeProvider).ConvertToDate())
		];

		if (discordMember.Presence != null)
		{
			memberFields.Add(InlineField("Status", FormatStatus(discordMember.Presence)));
		}

		if (discordMember.Verified == false)
		{
			memberFields.Add(InlineField("Niet bevestigd!", "Dit account is niet bevestigd!"));
		}

		return CreateAccountCard(discordMember, discordMember.DisplayName, memberFields);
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

		List<EmbedField> embedFields = [];
		try
		{
			embedFields.Add(InlineField("Gebruikersnaam", account.Nickname.AdaptToChat()));
			AddClanFields(embedFields, accountClanInfo);
		}
		catch (Exception ex)
		{
			_logger.LogWarning(ex, "Could not add all account details of {PlayerName} ({AccountId}) to the info message.", account.Nickname, account.AccountId);
		}

		embedFields.Add(InlineField("SpelerID", account.AccountId.ToString()));
		if (account.CreatedAt.HasValue)
		{
			embedFields.Add(InlineField("Gestart op", account.CreatedAt.Value.ToLocalTime(_timeProvider).ConvertToDate()));
		}
		if (account.LastBattleTime.HasValue)
		{
			embedFields.Add(InlineField("Laatst actief", account.LastBattleTime.Value.ToLocalTime(_timeProvider).ConvertToDate()));
		}
		AddStatisticsFields(embedFields, account.Statistics);
		embedFields.Add(InlineField("BlitzStars", BlitzstarsLink.OfPlayer(account.Nickname))); // Without a name there is no link, and an empty field is not shown.

		return new EmbedOptions
		{
			Title = "Info over " + account.Nickname.AdaptToChat(),
			Fields = embedFields,
			ImageUrl = account.BlitzStars
		};
	}

	private void AddClanFields(List<EmbedField> embedFields, WotbAccountClanInfo? accountClanInfo)
	{
		if (accountClanInfo == null || accountClanInfo.Clan.Tag == null)
		{
			return;
		}

		embedFields.Add(InlineField("Clan", accountClanInfo.Clan.Tag.AdaptToChat()));
		embedFields.Add(InlineField("Rol", accountClanInfo.Role.ToString().AdaptToChat()));
		if (accountClanInfo.JoinedAt.HasValue)
		{
			embedFields.Add(InlineField("Clan gejoined op", accountClanInfo.JoinedAt.Value.ToLocalTime(_timeProvider).ConvertToDate()));
		}
	}

	private static void AddStatisticsFields(List<EmbedField> embedFields, WotbAccountStatistics? statistics)
	{
		if (statistics?.Rating != null)
		{
			embedFields.Add(InlineField("Rating (WR)", statistics.Rating.Battles > 0 ? FormatWinRate(statistics.Rating.Wins, statistics.Rating.Battles) : "Nog geen rating gespeeld"));
		}
		if (statistics?.All != null)
		{
			bool hasBattles = statistics.All.Battles > 0;
			embedFields.Add(InlineField("Winrate", hasBattles ? FormatWinRate(statistics.All.Wins, statistics.All.Battles) : "Nog geen battles gespeeld"));
			embedFields.Add(InlineField("Gem. damage", hasBattles ? (statistics.All.DamageDealt / statistics.All.Battles).ToString() : "0"));
			embedFields.Add(InlineField("Battles", statistics.All.Battles.ToString()));
		}
	}

	/// <summary>
	/// Formats a win rate as a percentage with at most two decimals, always with a leading digit ("0", "0.5", "52.25"): Discord
	/// rejects an embed field with an empty value.
	/// </summary>
	private static string FormatWinRate(int wins, int battles)
	{
		return CalculateWinRate(wins, battles).ToString("0.##");
	}

	/// <summary>
	/// Info about a Discord user who need not be a member of the server (<c>nlbe user -i &lt;id&gt;</c>). Email, language, premium
	/// type and verification are left out: Discord only shares them with the user's own OAuth login, never with a bot.
	/// </summary>
	private EmbedOptions CreateUserInfo(IDiscordUser discordUser)
	{
		List<EmbedField> userFields = [];
		if (discordUser.Flags is { } flags && flags != UserFlags.None)
		{
			userFields.Add(InlineField("Discord Medailles", flags.ToString()));
		}
		if (discordUser.Presence != null)
		{
			AddPresenceFields(userFields, discordUser.Presence);
		}

		return CreateAccountCard(discordUser, FormatUsername(discordUser), userFields);
	}

	[ExcludeFromCodeCoverage(Justification = "DiscordPresence cannot be created in tests.")]
	private static void AddPresenceFields(List<EmbedField> embedFields, DiscordPresence presence)
	{
		DiscordActivity? activity = presence.Activity;
		if (activity?.CustomStatus?.Name != null)
		{
			embedFields.Add(InlineField("Custom status", activity.CustomStatus.Emoji?.Name + activity.CustomStatus.Name.AdaptToChat()));
		}
		if (presence.Activities != null && presence.Activities.Count > 0)
		{
			embedFields.Add(InlineField("Recente activiteiten", string.Concat(presence.Activities.Select(item => LinkStream(item, ActivityName(item, item.CustomStatus?.Name.Length > 0)) + Environment.NewLine)).AdaptToChat()));
		}
		if (activity?.Name != null)
		{
			bool useCustomStatus = !string.IsNullOrEmpty(activity.CustomStatus?.Name);
			embedFields.Add(InlineField("Activiteit", useCustomStatus ? ActivityName(activity, true) : LinkStream(activity, activity.Name)));
		}

		string clients = FormatClients(presence.ClientStatus);
		if (clients.Length > 0)
		{
			embedFields.Add(InlineField("Op discord via", clients));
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

	public List<EmbedField> ListInMemberEmbed(int columns, List<IDiscordMember> memberList, string searchTerm)
	{
		bool byNickname = searchTerm.Contains('b', StringComparison.OrdinalIgnoreCase);
		bool byRecency = searchTerm.Contains('o') || searchTerm.Contains('c');
		List<string> lines = [.. memberList.Select(member => (byNickname ? member.DisplayName : member.Username + "#" + member.Discriminator).AdaptToChat())];

		// Discord rejects an embed field over 1024 characters, so spread long lists over more columns.
		int columnCount = columns;
		List<EmbedField> fields = ToColumnFields(SplitIntoColumns(lines, columnCount), byRecency);

		while (columnCount < lines.Count && fields.Any(field => field.Value.Length > MaxEmbedFieldLength))
		{
			columnCount++;
			fields = ToColumnFields(SplitIntoColumns(lines, columnCount), byRecency);
		}

		return fields;
	}

	public async Task<List<EmbedField>> ListInPlayerEmbed(int columns, List<WotbClanMember> memberList, string searchTerm, IDiscordGuild guild)
	{
		if (memberList.Count == 0)
		{
			return [];
		}

		bool byLastBattle = searchTerm.Contains('d');
		List<string> names;

		if (byLastBattle)
		{
			IReadOnlyList<WotbAccountInfo> accounts = await _accountRepository.GetByIdsAsync(memberList.Select(member => member.AccountId));
			names = [.. accounts.OrderByDescending(account => account.LastBattleTime).Select(account => account.Nickname)];
		}
		else
		{
			names = [.. memberList.Select(member => member.AccountName)];
		}

		List<string> lines;

		if (searchTerm.Contains('s'))
		{
			// Clan members on the server are shown as code, the others in bold.
			IReadOnlyCollection<IDiscordMember> members = await guild.GetAllMembersAsync();
			HashSet<string> playersOnServer = new(members.Select(member => SplitClanTag(member.DisplayName).PlayerName), StringComparer.OrdinalIgnoreCase);
			lines = [.. names.Select(name => playersOnServer.Contains(name) ? "`" + name + "`" : "**" + name.AdaptToChat() + "**")];
		}
		else
		{
			lines = [.. names.Select(name => name.AdaptToChat())];
		}

		return ToColumnFields(SplitIntoColumns(lines, columns), byLastBattle);
	}

	/// <summary>
	/// Splits the lines over at most <paramref name="columns"/> columns, keeping their order. The columns differ by at most one line;
	/// the first ones get the extra lines.
	/// </summary>
	internal static List<List<string>> SplitIntoColumns(IReadOnlyList<string> lines, int columns)
	{
		int columnCount = Math.Min(columns, lines.Count);
		List<List<string>> result = [];
		int start = 0;

		for (int i = 0; i < columnCount; i++)
		{
			int size = (lines.Count / columnCount) + (i < lines.Count % columnCount ? 1 : 0);
			result.Add([.. lines.Skip(start).Take(size)]);
			start += size;
		}

		return result;
	}

	/// <summary>
	/// Turns columns into inline embed fields. Their names show the first and last letter of the column ("A - F"), or, for a list
	/// sorted by date, how recent it is ("Recentst", "minder recent", "minst recent").
	/// </summary>
	private static List<EmbedField> ToColumnFields(List<List<string>> columns, bool byRecency)
	{
		List<EmbedField> fields = [];

		for (int i = 0; i < columns.Count; i++)
		{
			List<string> column = columns[i];
			string name = byRecency ? GetRecencyLabel(i, columns.Count) : GetAlphabetLabel(column);
			fields.Add(new EmbedField
			{
				Inline = true,
				Name = name.AdaptToChat(),
				Value = string.Concat(column.Select(line => line + Environment.NewLine))
			});
		}

		return fields;
	}

	private static string GetRecencyLabel(int index, int columnCount)
	{
		if (index == 0)
		{
			return "Recentst";
		}

		return index == columnCount - 1 ? "minst recent" : "minder recent";
	}

	private static string GetAlphabetLabel(List<string> column)
	{
		string first = GetFirstLetter(column[0]);
		return column.Count > 1 ? first + " - " + GetFirstLetter(column[^1]) : first;
	}

	private static string GetFirstLetter(string line)
	{
		string text = line.RemoveSyntax();
		return text.Length == 0 ? string.Empty : text[..1].ToUpperInvariant();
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
				index = await _messageService.WaitForReply(channel, user, sb.ToString(), [.. searchResults.Select(account => account.Nickname)]);
			}

			if (index >= 0 && searchResults.Count >= 1)
			{
				WotbAccountInfo? account = await _accountRepository.GetByIdAsync(searchResults[index].AccountId);

				if (account == null)
				{
					_logger.LogWarning("Player {PlayerName} ({AccountId}) was found by name, but their account details could not be loaded.", searchResults[index].Nickname, searchResults[index].AccountId);
				}

				await ShowMemberInfo(channel, account);
				return account;
			}
			else
			{
				// With more than one result, WaitForReply already logged that no valid choice was made.
				_logger.LogInformation("Player search for {SearchTerm} ended without a player: {Count} result(s), chosen index {Choice}.", naam, searchResults.Count, index);
				await _messageService.SendMessage(channel, member, guildName, "**Gebruiker (**`" + naam + "`**) kon niet gevonden worden!**", MessageSeverity.Warning);
			}
		}
		else
		{
			_logger.LogInformation("Player search for {SearchTerm} ended without a player: the search returned nothing.", naam);
			await _messageService.SendMessage(channel, member, guildName, "**Gebruiker (**`" + naam.AdaptToChat() + "`**) kon niet gevonden worden!**", MessageSeverity.Warning);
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
