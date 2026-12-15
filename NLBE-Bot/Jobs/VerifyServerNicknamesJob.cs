namespace NLBE_Bot.Jobs;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NLBE_Bot.Configuration;
using NLBE_Bot.Helpers;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Models;
using NLBE_Bot.Services;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

internal class VerifyServerNicknamesJob(IUserService userService,
								 IMessageService messageService,
								 IOptions<BotOptions> options,
								 IBotState botState,
								 ILogger<VerifyServerNicknamesJob> logger) : IVerifyServerNicknamesJob
{
	/// <summary>
	/// Signs the private message when the bot's own member is not known in the guild.
	/// </summary>
	internal const string DefaultBotName = "NLBE-Bot";

	/// <summary>
	/// How long a failed check waits before it runs again, so a lasting failure is not repeated on every heartbeat.
	/// </summary>
	internal static readonly TimeSpan RetryDelay = TimeSpan.FromHours(1);

	private DateTime? _retryNotBefore;

	private readonly IUserService _userService = userService ?? throw new ArgumentNullException(nameof(userService));
	private readonly IMessageService _messageService = messageService ?? throw new ArgumentNullException(nameof(messageService));
	private readonly IBotState _botState = botState ?? throw new ArgumentNullException(nameof(botState));
	private readonly ILogger<VerifyServerNicknamesJob> _logger = logger ?? throw new ArgumentNullException(nameof(logger));
	private readonly BotOptions _options = options?.Value ?? throw new ArgumentNullException(nameof(options));

	public async Task Execute(IDiscordGuild guild, DateTime now)
	{
		if (!ShouldVerifyServerNicknames(now, _botState.LasTimeServerNicknamesWereVerified))
		{
			return;
		}

		if (now < _retryNotBefore)
		{
			_logger.LogDebug("Daily nickname check waits until {RetryAt} after a failure.", _retryNotBefore);
			return;
		}

		_logger.LogInformation("Daily nickname check started.");
		long started = System.Diagnostics.Stopwatch.GetTimestamp();

		if (await VerifyServerNicknames(guild, now))
		{
			_logger.LogInformation("Daily nickname check finished in {ElapsedSeconds:F1} s.", System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalSeconds);
		}
	}

	private static bool ShouldVerifyServerNicknames(DateTime now, DateTime? lastUpdate)
	{
		// Run once per day, at or after 00:00, but only if not already run today.
		return !lastUpdate.HasValue || lastUpdate.Value.Date != now.Date;
	}

	/// <returns>Whether the check ran to the end.</returns>
	private async Task<bool> VerifyServerNicknames(IDiscordGuild guild, DateTime now)
	{
		DateTime? lastSuccessfull = _botState.LasTimeServerNicknamesWereVerified; // Temporary store the last successful verification time.

		try
		{
			_botState.LasTimeServerNicknamesWereVerified = now; // Update the last successful verification time to now to prevent multiple executions in parallel.

			if (Guard.ReturnIfNull(guild.GetChannel(_options.ChannelIds.Deputies), _logger, "Deputies channel", out IDiscordChannel deputiesChannel) ||
				Guard.ReturnIfNull(guild.GetRole(_options.RoleIds.Members), _logger, "Members role", out IDiscordRole memberRole))
			{
				_logger.LogWarning("Daily nickname check skipped until tomorrow: the Deputies channel {ChannelId} or the Members role {RoleId} is missing.", _options.ChannelIds.Deputies, _options.RoleIds.Members);
				return false;
			}

			IReadOnlyCollection<IDiscordMember> members = await guild.GetAllMembersAsync();
			NicknameCheckResults results = new();

			_logger.LogInformation("Checking the nicknames of {MemberCount} server members.", members.Count);

			foreach (IDiscordMember member in members)
			{
				if (!await TryEvaluateMember(memberRole, results, member))
				{
					results.Skipped++;
				}
			}

			await ReportClanRoleMismatches(deputiesChannel, guild, results.ClanRoleMismatches);
			await NotifyNicknameIssues(deputiesChannel, guild, results);
			_retryNotBefore = null;
			return true;
		}
		catch (Exception ex)
		{
			_botState.LasTimeServerNicknamesWereVerified = lastSuccessfull; // Reset the last successful verification time to the last known good state.
			_retryNotBefore = now + RetryDelay;
			_logger.LogError(ex, "An error occurred while verifying all server nicknames; the check will be retried at {RetryAt}.", _retryNotBefore);
			return false;
		}
	}

	/// <returns>Whether the member could be checked; an API error for one member (such as a source the API can't reach) skips only that member.</returns>
	private async Task<bool> TryEvaluateMember(IDiscordRole memberRole, NicknameCheckResults results, IDiscordMember member)
	{
		try
		{
			await EvaluateMember(memberRole, results, member);
			return true;
		}
		catch (InvalidOperationException ex)
		{
			_logger.LogWarning(ex, "Nickname {Nickname} of {Username} could not be checked and is skipped.", member.DisplayName, member.Username);
			return false;
		}
	}

	private async Task EvaluateMember(IDiscordRole memberRole, NicknameCheckResults results, IDiscordMember member)
	{
		if (member.IsBot || member.Roles == null || !member.Roles.Any(r => r.Id == memberRole.Id))
		{
			return;
		}

		WotbPlayerNameInfo playerNameInfo = _userService.GetWotbPlayerNameFromDisplayName(member.DisplayName);
		string? inGameNickname = await _userService.GetExpectedNicknameAsync(playerNameInfo.PlayerName);

		if (inGameNickname == null)
		{
			_logger.LogDebug("Nickname {Nickname} of {Username}: no WoTB player named {PlayerName}.", member.DisplayName, member.Username, playerNameInfo.PlayerName);
			results.InvalidPlayerMatches.Add(member); // No match has been found using the player name.
			return;
		}

		// The clan role decides the NLBE tags (see IUserService.GetNicknameMatchingClanRole), so the check never sets a nickname that
		// the clan role check in GuildMemberEventHandler would undo. A deputy decides whether the role should change.
		string expectedDisplayName = _userService.ApplyClanRole(member, inGameNickname);

		if (!expectedDisplayName.Equals(inGameNickname, StringComparison.Ordinal))
		{
			_logger.LogDebug("Clan of {Username} in the game ({InGameNickname}) does not match their clan role ({ExpectedNickname}).", member.Username, inGameNickname, expectedDisplayName);
			results.ClanRoleMismatches.Add(new ClanRoleMismatch(member, inGameNickname, expectedDisplayName));
		}

		if (!member.DisplayName.Equals(expectedDisplayName, StringComparison.Ordinal))
		{
			_logger.LogDebug("Nickname {Nickname} of {Username} should be {ExpectedNickname}.", member.DisplayName, member.Username, expectedDisplayName);
			results.InvalidPlayerClanMatches.TryAdd(member, expectedDisplayName); // An exact match has been found using the player name, however, the clan tag does not match.
		}
	}

	/// <summary>
	/// Tells the deputies in their channel about members whose clan in the game differs from their clan role, so they can
	/// give or take the role. The bot does not change roles itself.
	/// </summary>
	private async Task ReportClanRoleMismatches(IDiscordChannel deputiesChannel, IDiscordGuild guild, List<ClanRoleMismatch> mismatches)
	{
		foreach (ClanRoleMismatch mismatch in mismatches)
		{
			_logger.LogInformation("Clan of {Username} in the game ({InGameNickname}) does not match their clan role; the nickname follows the clan role ({ExpectedNickname}).",
				mismatch.Member.Username, mismatch.InGameNickname, mismatch.ExpectedNickname);
			await _messageService.SendMessage(deputiesChannel, null, guild.Name,
				DescribeClanRoleMismatch(mismatch.Member.Username, mismatch.InGameNickname, mismatch.ExpectedNickname));
		}
	}

	/// <summary>
	/// Tells a deputy what is wrong and what to do. The clan role decides the tag in <paramref name="expectedNickname"/>, so a
	/// tag there means the member has a clan role; an empty tag in <paramref name="inGameNickname"/> means no clan in the game.
	/// </summary>
	internal static string DescribeClanRoleMismatch(string username, string inGameNickname, string expectedNickname)
	{
		string? roleTag = UserService.SplitClanTag(expectedNickname).ClanTag;
		string? gameTag = UserService.SplitClanTag(inGameNickname).ClanTag;

		if (string.IsNullOrEmpty(roleTag))
		{
			return $"**{username}** zit in het spel in clan **{gameTag}** (**{inGameNickname}**), maar heeft op Discord geen clanrol. " +
				   $"Geef de clanrol **{gameTag}**. Tot die tijd heeft de bijnaam geen clantag (**{expectedNickname}**).";
		}

		string situation;
		string action;

		if (string.IsNullOrEmpty(gameTag))
		{
			situation = $"**{username}** heeft op Discord de clanrol **{roleTag}**, maar zit in het spel niet (meer) in een clan (**{inGameNickname}**).";
			action = $"Neem de clanrol **{roleTag}** af, of voeg de speler in het spel toe aan clan **{roleTag}**.";
		}
		else
		{
			situation = $"**{username}** heeft op Discord de clanrol **{roleTag}**, maar zit in het spel in clan **{gameTag}** (**{inGameNickname}**).";
			action = UserService.NlbeClanTags.Contains(gameTag)
				? $"Vervang de clanrol **{roleTag}** door **{gameTag}**, of voeg de speler in het spel toe aan clan **{roleTag}**."
				: $"Neem de clanrol **{roleTag}** af, of voeg de speler in het spel toe aan clan **{roleTag}**.";
		}

		return $"{situation} {action} Tot die tijd houdt de bijnaam de clantag van de rol (**{expectedNickname}**).";
	}

	private async Task NotifyNicknameIssues(IDiscordChannel deputiesChannel, IDiscordGuild guild, NicknameCheckResults results)
	{
		List<IDiscordMember> invalidPlayerMatches = results.InvalidPlayerMatches;
		Dictionary<IDiscordMember, string> invalidPlayerClanMatches = results.InvalidPlayerClanMatches;
		int skipped = results.Skipped;

		if (invalidPlayerClanMatches.Count + invalidPlayerMatches.Count == 0)
		{
			// Only logged: a daily "nothing to do" in the deputies channel is noise.
			_logger.LogInformation("All nicknames have been reviewed; no changes were necessary ({Skipped} skipped, {ClanRoleMismatches} clan role mismatches).", skipped, results.ClanRoleMismatches.Count);
			return;
		}

		int changed = 0, failed = 0, notAllowed = 0, privateMessagesSent = 0;

		// Apply changes and notify users
		foreach (KeyValuePair<IDiscordMember, string> memberChange in invalidPlayerClanMatches)
		{
			string oldNickname = memberChange.Key.DisplayName;

			try
			{
				if (await _userService.ChangeMemberNickname(memberChange.Key, memberChange.Value))
				{
					changed++;
					await _messageService.SendMessage(deputiesChannel, null, guild.Name, $"De gebruikersbijnaam van **{memberChange.Key.Username}** is aangepast van **{oldNickname}** naar **{memberChange.Value}**");
				}
				else
				{
					failed++; // UserService logged the error.
				}
			}
			catch (UnauthorizedAccessException ex)
			{
				notAllowed++;
				_logger.LogWarning(ex, "Not allowed to change the nickname of {Username} (role above the bot's role, or server owner); asking them by private message.", memberChange.Key.Username);

				if (await SendPrivateMessageToUpdateNickname(memberChange.Key, guild))
				{
					privateMessagesSent++;
				}
			}
		}

		foreach (IDiscordMember memberNotFound in invalidPlayerMatches)
		{
			bool sent = await SendPrivateMessageToUpdateNickname(memberNotFound, guild);

			if (sent)
			{
				privateMessagesSent++;
				_logger.LogInformation("Nickname {Nickname} of {Username} does not match any WoTB player name; a private message asked them to correct it.", memberNotFound.DisplayName, memberNotFound.Username);
				await _messageService.SendMessage(deputiesChannel, null, guild.Name, $"De gebruikersbijnaam **{memberNotFound.DisplayName}** van **{memberNotFound.Username}** komt niet overeen met een WoTB-spelersnaam. Er is een privébericht verstuurd met het verzoek tot correctie.");
			}
			else
			{
				_logger.LogWarning("Nickname {Nickname} of {Username} does not match any WoTB player name, and the private message asking them to correct it could not be sent.", memberNotFound.DisplayName, memberNotFound.Username);
				await _messageService.SendMessage(deputiesChannel, null, guild.Name, $"De gebruikersbijnaam **{memberNotFound.DisplayName}** van **{memberNotFound.Username}** komt niet overeen met een WoTB-spelersnaam. Het privébericht met het verzoek tot correctie kon niet verstuurd worden.");
			}
		}

		_logger.LogInformation("Nickname check summary: {Changed} changed, {Failed} failed, {NotAllowed} not allowed, {NotFound} without matching WoTB player, {Skipped} skipped, {ClanRoleMismatches} clan role mismatches, {PrivateMessagesSent} private messages sent.",
			changed, failed, notAllowed, invalidPlayerMatches.Count, skipped, results.ClanRoleMismatches.Count, privateMessagesSent);
	}

	private async Task<bool> SendPrivateMessageToUpdateNickname(IDiscordMember member, IDiscordGuild guild)
	{
		string botName = guild.CurrentMember?.DisplayName ?? DefaultBotName;
		string message = $"Hallo,\n\nVoor iedere gebruiker in de NLBE discord server wordt gecontroleerd of de ingestelde bijnaam overeenkomt met je WoTB spelersnaam.\nHelaas is dit voor jou niet het geval.\nWil je dit aanpassen?\nVoor meer informatie, zie het #regels kanaal.\n\nAlvast bedankt!\n- {botName}";
		return await _messageService.SendPrivateMessage(member, guild.Name, message) != null;
	}

	/// <summary>A member whose clan in the game differs from their clan role.</summary>
	private sealed record ClanRoleMismatch(IDiscordMember Member, string InGameNickname, string ExpectedNickname);

	private sealed class NicknameCheckResults
	{
		/// <summary>Members whose nickname matches no WoTB player.</summary>
		public List<IDiscordMember> InvalidPlayerMatches { get; } = [];

		/// <summary>Members whose nickname must change, with the nickname they must get.</summary>
		public Dictionary<IDiscordMember, string> InvalidPlayerClanMatches { get; } = [];

		public List<ClanRoleMismatch> ClanRoleMismatches { get; } = [];

		/// <summary>Members that could not be checked.</summary>
		public int Skipped { get; set; }
	}
}
