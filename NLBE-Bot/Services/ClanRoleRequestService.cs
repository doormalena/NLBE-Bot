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
using System.Threading;
using System.Threading.Tasks;
using WorldOfTanksBlitzApi;
using WorldOfTanksBlitzApi.Interfaces;
using WorldOfTanksBlitzApi.Models;

internal class ClanRoleRequestService(IOptions<BotOptions> options,
									  ILogger<ClanRoleRequestService> logger,
									  IAccountsRepository accountsRepository,
									  IClansRepository clansRepository,
									  IBotState botState,
									  TimeProvider timeProvider) : IClanRoleRequestService
{
	private const string RequestTitle = "Clanrol controleren";
	private const string NotGivenTitle = "Clanrol niet gegeven";
	private const string YesEmoji = "\u2705";
	private const string NoEmoji = "\u274C";

	private readonly BotOptions _options = options?.Value ?? throw new ArgumentNullException(nameof(options));
	private readonly ILogger<ClanRoleRequestService> _logger = logger ?? throw new ArgumentNullException(nameof(logger));
	private readonly IAccountsRepository _accountsRepository = accountsRepository ?? throw new ArgumentNullException(nameof(accountsRepository));
	private readonly IClansRepository _clansRepository = clansRepository ?? throw new ArgumentNullException(nameof(clansRepository));
	private readonly IBotState _botState = botState ?? throw new ArgumentNullException(nameof(botState));
	private readonly TimeProvider _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));

	/// <summary>
	/// Answers are handled one at a time, so two deputies who answer at once don't both decide.
	/// </summary>
	private readonly SemaphoreSlim _answerLock = new(1, 1);

	#region Request

	public async Task<bool> RequestClanRoleAsync(IDiscordGuild guild, IDiscordMember member)
	{
		if (HasClanRole(member))
		{
			_logger.LogDebug("{Username} already has a clan role; the deputies are not asked.", member.Username);
			return false;
		}

		string playerName = InGameName.PlayerNameOf(member.DisplayName);
		ClanRoleRequest? request = await CreateRequestAsync(member, playerName);

		if (request == null ||
			Guard.ReturnIfNull(guild.GetChannel(_options.ChannelIds.Deputies), _logger, "Deputies channel", out IDiscordChannel deputiesChannel))
		{
			return false;
		}

		ulong deputyRoleId = GetDeputyRoleId(request.ClanTag);
		IDiscordRole? clanDeputyRole = deputyRoleId == 0 ? null : guild.GetRole(deputyRoleId);

		try
		{
			if (clanDeputyRole == null)
			{
				await PostRequestForAdminAsync(guild, deputiesChannel, member, request);
			}
			else
			{
				await PostRequestAsync(deputiesChannel, clanDeputyRole, member, request);
			}

			return true;
		}
		catch (Exception ex)
		{
			_logger.LogError(ex, "Could not ask the deputies to confirm {Username} (WoTB player {PlayerName}) for the clan role {ClanTag}. Give the bot's role View Channel, Send Messages and Embed Links in the Deputies channel.", member.Username, playerName, request.ClanTag);
			return false;
		}
	}

	/// <summary>
	/// The request when the player is in one of the NLBE clans; <c>null</c> for another clan, no clan, an unknown player or a failed
	/// lookup. The daily nickname check then still reports a missing clan role.
	/// </summary>
	private async Task<ClanRoleRequest?> CreateRequestAsync(IDiscordMember member, string playerName)
	{
		try
		{
			IReadOnlyList<WotbAccountListItem> accounts = await _accountsRepository.SearchByNameAsync(SearchType.Exact, playerName, 1);
			WotbAccountClanInfo? clanInfo = accounts.Count == 0 ? null : await _clansRepository.GetAccountClanInfoAsync(accounts[0].AccountId);

			if (clanInfo?.ClanId is long clanId && _options.ClanIds.Contains(clanId))
			{
				return new ClanRoleRequest
				{
					MemberId = member.Id,
					PlayerName = playerName,
					AccountId = accounts[0].AccountId,
					ClanId = clanId,
					ClanTag = clanInfo.Clan.Tag
				};
			}

			_logger.LogDebug("WoTB player {PlayerName} of {Username} is not in an NLBE clan; the deputies are not asked.", playerName, member.Username);
		}
		catch (Exception ex)
		{
			_logger.LogWarning(ex, "Could not look up the clan of {Username} (WoTB player {PlayerName}); the deputies are not asked to check the clan role.", member.Username, playerName);
		}

		return null;
	}

	private async Task PostRequestAsync(IDiscordChannel deputiesChannel, IDiscordRole clanDeputyRole, IDiscordMember member, ClanRoleRequest request)
	{
		string clan = InGameName.Format(request.ClanTag);
		IDiscordEmbed embed = MessageStyle.CreateEmbed(MessageSeverity.Warning, RequestTitle, DescribeRequest(member, request) +
			"Controleer of het account echt van dit lid is en reageer op dit bericht:\n" +
			$"{YesEmoji} het klopt: de bot geeft de rol **{clan}**\n" +
			$"{NoEmoji} het klopt niet: het lid krijgt de rol niet");

		// The mention goes next to the embed: a mention in an embed notifies nobody.
		IDiscordMessage message = await deputiesChannel.SendMessageAsync(clanDeputyRole.Mention, embed);
		_botState.SetClanRoleRequest(request with
		{
			MessageId = message.Id
		});
		_logger.LogInformation("Asked the deputies to confirm {Username} (WoTB player {PlayerName}) for the clan role {ClanTag}.", member.Username, request.PlayerName, request.ClanTag);

		try
		{
			await message.CreateReactionAsync(CreateEmoji(YesEmoji));
			await message.CreateReactionAsync(CreateEmoji(NoEmoji));
		}
		catch (Exception ex)
		{
			_logger.LogError(ex, "Could not add the reactions to the clan role request for {Username}; the deputies can add them. Give the bot's role Add Reactions and Read Message History in the Deputies channel.", member.Username);
		}

		await CloseEarlierRequestsAsync(deputiesChannel, member.Id, message.Id);
	}

	/// <summary>
	/// Asks a Discord admin to give the role, because the clan has no deputy role and so nobody can confirm with a reaction. The
	/// request is not stored: the bot does nothing with the reactions on it.
	/// </summary>
	private async Task PostRequestForAdminAsync(IDiscordGuild guild, IDiscordChannel deputiesChannel, IDiscordMember member, ClanRoleRequest request)
	{
		string clan = InGameName.Format(request.ClanTag);
		IDiscordEmbed embed = MessageStyle.CreateEmbed(MessageSeverity.Warning, RequestTitle, DescribeRequest(member, request) +
			"**Deputies:** controleer of het account echt van dit lid is en meld dat hier.\n" +
			$"**Discord-admins:** geef na die bevestiging de rol **{clan}**. De bot zet de clantag er daarna zelf bij.");
		IDiscordRole? deputyRole = Guard.ReturnIfNull(guild.GetRole(_options.RoleIds.Deputy), _logger, "Deputy role", out IDiscordRole role) ? null : role;
		string mentions = string.Join(' ', new[] { deputyRole, GetAdminRole(guild) }.OfType<IDiscordRole>().Select(mentionedRole => mentionedRole.Mention));

		await (mentions.Length == 0 ? deputiesChannel.SendMessageAsync(embed) : deputiesChannel.SendMessageAsync(mentions, embed));
		_logger.LogInformation("Asked the deputies to check {Username} (WoTB player {PlayerName}) and the Discord admins to give them the clan role {ClanTag}: the clan has no deputy role.", member.Username, request.PlayerName, request.ClanTag);
	}

	private static string DescribeRequest(IDiscordMember member, ClanRoleRequest request)
	{
		return $"{member.Mention} gaf bij de registratie de spelersnaam **{InGameName.Format(request.PlayerName)}** op. Die speler zit in het spel bij **{InGameName.Format(request.ClanTag)}**, maar het lid heeft de clanrol nog niet.\n\n";
	}

	/// <summary>
	/// A member who joined again has a new request, so the earlier one can't be answered differently.
	/// </summary>
	private async Task CloseEarlierRequestsAsync(IDiscordChannel deputiesChannel, ulong memberId, ulong newMessageId)
	{
		foreach (ulong earlierMessageId in _botState.GetClanRoleRequests().Where(request => request.MemberId == memberId && request.MessageId != newMessageId).Select(request => request.MessageId))
		{
			await HandleOpenRequestAsync(deputiesChannel, earlierMessageId, (message, request) =>
				CloseAsync(message, request, MessageSeverity.Information, RequestTitle, "Dit verzoek is vervangen door een nieuwer verzoek."));
			_botState.RemoveClanRoleRequest(earlierMessageId); // Also when its message could not be updated.
		}
	}

	#endregion

	#region Answers

	public async Task HandleReactionAddedAsync(IDiscordGuild guild, ulong messageId, IDiscordUser user, IDiscordEmoji emoji)
	{
		if (user.Id == _options.BotUserId)
		{
			return;
		}

		await HandleOpenRequestAsync(guild, messageId, async (message, request) =>
			await HandleAnswersAsync(guild, message, request, request.HasConflict ? await ReadReactionsAsync(message) : [(emoji, user)]));
	}

	public async Task HandleReactionRemovedAsync(IDiscordGuild guild, ulong messageId)
	{
		if (_botState.GetClanRoleRequest(messageId)?.HasConflict != true)
		{
			return;
		}

		await HandleOpenRequestAsync(guild, messageId, async (message, request) => await HandleAnswersAsync(guild, message, request, await ReadReactionsAsync(message)));
	}

	public async Task CatchUpAnswersAsync(IDiscordGuild guild)
	{
		IReadOnlyCollection<ClanRoleRequest> requests = _botState.GetClanRoleRequests();

		foreach (ClanRoleRequest open in requests)
		{
			await HandleOpenRequestAsync(guild, open.MessageId, async (message, request) => await HandleAnswersAsync(guild, message, request, await ReadReactionsAsync(message)));
		}

		_logger.LogInformation("Checked {RequestCount} open clan role request(s) for missed answers; {OpenCount} still open.", requests.Count, _botState.GetClanRoleRequests().Count);
	}

	private async Task HandleOpenRequestAsync(IDiscordGuild guild, ulong messageId, Func<IDiscordMessage, ClanRoleRequest, Task> handle)
	{
		if (_botState.GetClanRoleRequest(messageId) == null ||
			Guard.ReturnIfNull(guild.GetChannel(_options.ChannelIds.Deputies), _logger, "Deputies channel", out IDiscordChannel deputiesChannel))
		{
			return;
		}

		await HandleOpenRequestAsync(deputiesChannel, messageId, handle);
	}

	/// <summary>
	/// Handles a request that is still open, one at a time, with the message as it is now. An error is logged; the request stays open
	/// and is checked again on the next start or reconnect.
	/// </summary>
	private async Task HandleOpenRequestAsync(IDiscordChannel deputiesChannel, ulong messageId, Func<IDiscordMessage, ClanRoleRequest, Task> handle)
	{
		await _answerLock.WaitAsync();

		try
		{
			ClanRoleRequest? request = _botState.GetClanRoleRequest(messageId);

			if (request == null)
			{
				return; // Another answer was first.
			}

			IDiscordMessage? message = await deputiesChannel.GetMessageFromDiscordAsync(messageId);

			if (message == null)
			{
				_botState.RemoveClanRoleRequest(messageId);
				_logger.LogInformation("Clan role request {RequestMessageId} for member {MemberId} is forgotten: its message is deleted.", messageId, request.MemberId);
				return;
			}

			if (message.Author.Id != _options.BotUserId)
			{
				_logger.LogWarning("Clan role request {RequestMessageId} ignored: the bot did not write the message.", messageId);
				return;
			}

			await handle(message, request);
		}
		catch (Exception ex)
		{
			_logger.LogError(ex, "Could not check the answers on the clan role request {RequestMessageId}; they are checked again on the next start or reconnect.", messageId);
		}
		finally
		{
			_answerLock.Release();
		}
	}

	private static async Task<IReadOnlyList<(IDiscordEmoji Emoji, IDiscordUser User)>> ReadReactionsAsync(IDiscordMessage message)
	{
		List<(IDiscordEmoji, IDiscordUser)> reactions = [];

		foreach (IDiscordEmoji emoji in message.Reactions.Select(reaction => reaction.Emoji))
		{
			reactions.AddRange((await message.GetReactionsAsync(emoji)).Select(user => (emoji, user)));
		}

		return reactions;
	}

	/// <summary>
	/// Decides on the reactions: removes the ones that do not count, and acts when the deputies gave one and the same answer.
	/// </summary>
	private async Task HandleAnswersAsync(IDiscordGuild guild, IDiscordMessage message, ClanRoleRequest request, IReadOnlyList<(IDiscordEmoji Emoji, IDiscordUser User)> reactions)
	{
		List<(IDiscordMember Deputy, bool IsYes)> answers = [];
		bool couldNotCheck = false;

		foreach ((IDiscordEmoji emoji, IDiscordUser user) in reactions.Where(reaction => reaction.User.Id != _options.BotUserId))
		{
			bool? isYes = emoji.Name switch
			{
				YesEmoji => true,
				NoEmoji => false,
				_ => null
			};

			try
			{
				IDiscordMember? deputy = isYes == null ? null : await GetDeputyAsync(guild, request, user);

				if (deputy == null)
				{
					await RemoveReactionAsync(message, emoji, user);
				}
				else
				{
					answers.Add((deputy, isYes == true));
				}
			}
			catch (Exception ex)
			{
				couldNotCheck = true;
				_logger.LogWarning(ex, "Could not read the roles of {Username}; their answer on the clan role request {RequestMessageId} does not count.", user.Username, request.MessageId);
			}
		}

		if (couldNotCheck)
		{
			await ReplyAsync(message, MessageSeverity.Warning, null, "Clanrol nog niet gegeven", "De bot kon niet controleren wie er op dit verzoek antwoordde, dus er is niets veranderd. Haal je reactie weg en reageer later opnieuw.");
			return;
		}

		if (answers.Count == 0)
		{
			return;
		}

		(IDiscordMember firstDeputy, bool isConfirmed) = answers[0];

		if (answers.Exists(answer => answer.IsYes != isConfirmed))
		{
			await AskForOneAnswerAsync(guild, message, request);
		}
		else if (isConfirmed)
		{
			await ConfirmAsync(guild, message, request, firstDeputy);
		}
		else
		{
			await RefuseAsync(guild, message, request, firstDeputy);
		}
	}

	/// <summary>
	/// Only someone with the deputy role of the clan of the request may answer, never the member themselves and never a bot. The roles
	/// come straight from Discord: the cache can miss that someone just lost the role.
	/// </summary>
	/// <returns>The deputy; <c>null</c> when the answer does not count. Throws when Discord can't tell.</returns>
	private async Task<IDiscordMember?> GetDeputyAsync(IDiscordGuild guild, ClanRoleRequest request, IDiscordUser user)
	{
		ulong deputyRoleId = GetDeputyRoleId(request.ClanTag);

		if (deputyRoleId == 0 || user.IsBot || user.Id == request.MemberId)
		{
			return null;
		}

		IDiscordMember? member = await guild.GetMemberFromDiscordAsync(user.Id);
		return member is { IsBot: false } && member.Roles.Any(role => role.Id == deputyRoleId) ? member : null;
	}

	private async Task RemoveReactionAsync(IDiscordMessage message, IDiscordEmoji emoji, IDiscordUser user)
	{
		_logger.LogInformation("Reaction {Emoji} of {Username} on the clan role request {RequestMessageId} does not count; removing it.", emoji.Name, user.Username, message.Id);

		try
		{
			await message.DeleteReactionAsync(emoji, user);
		}
		catch (Exception ex)
		{
			_logger.LogError(ex, "Could not remove the reaction {Emoji} of {Username}, which does not count. Give the bot's role Manage Messages in the Deputies channel.", emoji.Name, user.Username);
		}
	}

	private async Task AskForOneAnswerAsync(IDiscordGuild guild, IDiscordMessage message, ClanRoleRequest request)
	{
		if (request.HasConflict)
		{
			return; // Asked before.
		}

		_botState.SetClanRoleRequest(request with
		{
			HasConflict = true
		});
		_logger.LogInformation("Clan role request {RequestMessageId} has both answers; the deputies are asked to agree.", request.MessageId);
		await ReplyAsync(message, MessageSeverity.Warning, guild.GetRole(GetDeputyRoleId(request.ClanTag))?.Mention, "Clanrol nog niet gegeven",
			$"Op dit verzoek staan zowel {YesEmoji} als {NoEmoji} van deputies, dus er is niets veranderd. Overleg samen en laat één antwoord staan.");
	}

	private async Task ConfirmAsync(IDiscordGuild guild, IDiscordMessage message, ClanRoleRequest request, IDiscordMember deputy)
	{
		string clan = InGameName.Format(request.ClanTag);
		IDiscordMember? member;
		string? reason;

		try
		{
			member = await guild.GetMemberFromDiscordAsync(request.MemberId);
			reason = GetReasonAgainst(member) ?? (await IsStillInClanAsync(request) ? null : $"de speler zit in het spel niet meer bij **{clan}**.");
		}
		catch (Exception ex)
		{
			_logger.LogWarning(ex, "Could not check member {MemberId} and WoTB player {PlayerName}; the clan role {ClanTag} is not given yet.", request.MemberId, request.PlayerName, request.ClanTag);
			await ReplyAsync(message, MessageSeverity.Warning, deputy.Mention, "Clanrol nog niet gegeven", "De bot kon het lid of de clan van de speler nu niet controleren, dus er is niets veranderd. Haal je reactie weg en reageer later opnieuw.");
			return;
		}

		if (member == null || reason != null)
		{
			await CloseUnchangedAsync(message, request, deputy, reason);
			return;
		}

		try
		{
			IDiscordRole clanRole = guild.GetRole(GetClanRoleId(request.ClanTag)) ?? throw new InvalidOperationException($"The clan role {request.ClanTag} does not exist on the server.");
			await member.GrantRoleAsync(clanRole);
		}
		catch (Exception ex)
		{
			_logger.LogError(ex, "Could not give the clan role {ClanTag} to {Username}, confirmed by {DeputyUsername}. A Discord admin has to give it; give the bot's role Manage Roles and a place above the clan roles.", request.ClanTag, member.Username, deputy.Username);
			string failure = $"Bevestigd door {DescribeAnswer(deputy)}. De bot kon de rol **{clan}** niet geven. Discord-admins: geef de rol met de hand.";
			await CloseAsync(message, request, MessageSeverity.Error, NotGivenTitle, failure);
			await ReplyAsync(message, MessageSeverity.Error, GetAdminRole(guild)?.Mention, NotGivenTitle, DescribeClosed(request) + failure);
			return;
		}

		_logger.LogInformation("Gave the clan role {ClanTag} to {Username} (WoTB player {PlayerName}), confirmed by {DeputyUsername}.", request.ClanTag, member.Username, request.PlayerName, deputy.Username);
		await CloseAsync(message, request, MessageSeverity.Information, "Clanrol gegeven", $"{YesEmoji} Bevestigd door {DescribeAnswer(deputy)}. De bot heeft de rol **{clan}** gegeven.");
	}

	private async Task RefuseAsync(IDiscordGuild guild, IDiscordMessage message, ClanRoleRequest request, IDiscordMember deputy)
	{
		string? reason = null;

		try
		{
			reason = GetReasonAgainst(await guild.GetMemberFromDiscordAsync(request.MemberId));
		}
		catch (Exception ex)
		{
			_logger.LogWarning(ex, "Could not check member {MemberId}; the clan role {ClanTag} is refused anyway.", request.MemberId, request.ClanTag);
		}

		if (reason != null)
		{
			await CloseUnchangedAsync(message, request, deputy, reason);
			return;
		}

		_botState.SetRefusedClanRole(request.MemberId, request.ClanTag);
		_logger.LogInformation("Clan role {ClanTag} for member {MemberId} (WoTB player {PlayerName}) refused by {DeputyUsername}.", request.ClanTag, request.MemberId, request.PlayerName, deputy.Username);
		await CloseAsync(message, request, MessageSeverity.Information, "Clanrol geweigerd",
			$"{NoEmoji} Geweigerd door {DescribeAnswer(deputy)}. Het lid krijgt de rol **{InGameName.Format(request.ClanTag)}** niet. Een Discord-admin kan de rol nog wel met de hand geven.");
	}

	/// <returns>Why there is nothing to give or refuse (any more); <c>null</c> when there is.</returns>
	private string? GetReasonAgainst(IDiscordMember? member)
	{
		if (member == null)
		{
			return "het lid is niet meer op de server.";
		}

		return HasClanRole(member) ? "het lid heeft al een clanrol." : null;
	}

	private async Task<bool> IsStillInClanAsync(ClanRoleRequest request)
	{
		WotbAccountClanInfo? clanInfo = await _clansRepository.GetAccountClanInfoAsync(request.AccountId);
		return clanInfo?.ClanId == request.ClanId && _options.ClanIds.Contains(request.ClanId) && clanInfo.Clan.Tag == request.ClanTag;
	}

	private async Task CloseUnchangedAsync(IDiscordMessage message, ClanRoleRequest request, IDiscordMember deputy, string? reason)
	{
		_logger.LogInformation("Clan role request {RequestMessageId} for member {MemberId} closed after the answer of {DeputyUsername}, without a change: {Reason}", request.MessageId, request.MemberId, deputy.Username, reason);
		await CloseAsync(message, request, MessageSeverity.Information, NotGivenTitle, $"Beantwoord door {DescribeAnswer(deputy)}. De bot heeft niets veranderd: {reason}");
	}

	/// <summary>
	/// Forgets the request before the message is updated, so a failed update never leads to a second decision.
	/// </summary>
	private async Task CloseAsync(IDiscordMessage message, ClanRoleRequest request, MessageSeverity severity, string title, string result)
	{
		_botState.RemoveClanRoleRequest(request.MessageId);

		try
		{
			await message.ModifyAsync(MessageStyle.CreateEmbed(severity, title, DescribeClosed(request) + result));
		}
		catch (Exception ex)
		{
			_logger.LogError(ex, "Could not update the clan role request {RequestMessageId}, but it is closed: later reactions do nothing.", request.MessageId);
		}
	}

	private async Task ReplyAsync(IDiscordMessage message, MessageSeverity severity, string? mention, string title, string text)
	{
		try
		{
			IDiscordEmbed embed = MessageStyle.CreateEmbed(severity, title, text);
			await (mention == null ? message.RespondAsync(embed) : message.RespondAsync(mention, embed));
		}
		catch (Exception ex)
		{
			_logger.LogError(ex, "Could not post a message about the clan role request {RequestMessageId} in the Deputies channel: {Title}", message.Id, title);
		}
	}

	private static string DescribeClosed(ClanRoleRequest request)
	{
		return $"<@{request.MemberId}> gaf bij de registratie de spelersnaam **{InGameName.Format(request.PlayerName)}** op, van een speler van **{InGameName.Format(request.ClanTag)}**.\n\n";
	}

	private string DescribeAnswer(IDiscordMember deputy)
	{
		DateTimeOffset now = _timeProvider.GetLocalNow();
		return $"{InGameName.Format(deputy)} op {now:dd-MM-yyyy} om {now:HH:mm}";
	}

	#endregion

	private bool HasClanRole(IDiscordMember member)
	{
		return member.Roles?.Any(role => role.Id == _options.RoleIds.Nlbe || role.Id == _options.RoleIds.Nlbe2) == true;
	}

	/// <summary>
	/// The role the bot may give for a clan. The tag comes from Wargaming, for a clan in <see cref="BotOptions.ClanIds"/>.
	/// </summary>
	private ulong GetClanRoleId(string clanTag)
	{
		return clanTag switch
		{
			"NLBE" => _options.RoleIds.Nlbe,
			"NLBE2" => _options.RoleIds.Nlbe2,
			_ => 0
		};
	}

	/// <summary>
	/// The role whose members may confirm for a clan; 0 when there is none, and then nobody may.
	/// </summary>
	private ulong GetDeputyRoleId(string clanTag)
	{
		return clanTag switch
		{
			"NLBE" => _options.RoleIds.DeputyNlbe,
			"NLBE2" => _options.RoleIds.DeputyNlbe2,
			_ => 0
		};
	}

	private IDiscordRole? GetAdminRole(IDiscordGuild guild)
	{
		return Guard.ReturnIfNull(guild.GetRole(_options.RoleIds.DiscordAdmin), _logger, "Discord admin role", out IDiscordRole adminRole) ? null : adminRole;
	}

	private static DiscordEmojiWrapper CreateEmoji(string unicode)
	{
		return new DiscordEmojiWrapper(DiscordEmoji.FromUnicode(unicode));
	}
}
