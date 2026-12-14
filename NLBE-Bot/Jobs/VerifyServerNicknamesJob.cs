namespace NLBE_Bot.Jobs;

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

internal class VerifyServerNicknamesJob(IUserService userService,
								 IMessageService messageService,
								 IOptions<BotOptions> options,
								 IBotState botState,
								 ILogger<VerifyServerNicknamesJob> logger) : IJob<VerifyServerNicknamesJob>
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

			if (Guard.ReturnIfNull(guild.GetChannel(_options.ChannelIds.BotTest), _logger, "Bot Test channel", out IDiscordChannel bottestChannel) ||
				Guard.ReturnIfNull(guild.GetRole(_options.RoleIds.Members), _logger, "Members role", out IDiscordRole memberRole))
			{
				_logger.LogWarning("Daily nickname check skipped until tomorrow: the Bot Test channel {ChannelId} or the Members role {RoleId} is missing.", _options.ChannelIds.BotTest, _options.RoleIds.Members);
				return false;
			}

			IReadOnlyCollection<IDiscordMember> members = await guild.GetAllMembersAsync();
			List<IDiscordMember> invalidPlayerMatches = [];
			Dictionary<IDiscordMember, string> invalidPlayerClanMatches = [];
			int skipped = 0;

			_logger.LogInformation("Checking the nicknames of {MemberCount} server members.", members.Count);

			foreach (IDiscordMember member in members)
			{
				if (!await TryEvaluateMember(memberRole, invalidPlayerMatches, invalidPlayerClanMatches, member))
				{
					skipped++;
				}
			}

			await NotifyNicknameIssues(bottestChannel, guild, invalidPlayerMatches, invalidPlayerClanMatches, skipped);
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

	/// <returns>Whether the member could be checked; an API error for one member (such as a nickname the API refuses to search for) skips only that member.</returns>
	private async Task<bool> TryEvaluateMember(IDiscordRole memberRole, List<IDiscordMember> invalidPlayerMatches, Dictionary<IDiscordMember, string> invalidPlayerClanMatches, IDiscordMember member)
	{
		try
		{
			await EvaluateMember(memberRole, invalidPlayerMatches, invalidPlayerClanMatches, member);
			return true;
		}
		catch (InvalidOperationException ex)
		{
			_logger.LogWarning(ex, "Nickname {Nickname} of {Username} could not be checked and is skipped.", member.DisplayName, member.Username);
			return false;
		}
	}

	private async Task EvaluateMember(IDiscordRole memberRole, List<IDiscordMember> invalidPlayerMatches, Dictionary<IDiscordMember, string> invalidPlayerClanMatches, IDiscordMember member)
	{
		if (member.IsBot || member.Roles == null || !member.Roles.Any(r => r.Id == memberRole.Id))
		{
			return;
		}

		WotbPlayerNameInfo playerNameInfo = _userService.GetWotbPlayerNameFromDisplayName(member.DisplayName);
		string? expectedDisplayName = await _userService.GetExpectedNicknameAsync(playerNameInfo.PlayerName);

		if (expectedDisplayName == null)
		{
			_logger.LogDebug("Nickname {Nickname} of {Username}: no WoTB player named {PlayerName}.", member.DisplayName, member.Username, playerNameInfo.PlayerName);
			invalidPlayerMatches.Add(member); // No match has been found using the player name.
		}
		else if (!member.DisplayName.Equals(expectedDisplayName))
		{
			_logger.LogDebug("Nickname {Nickname} of {Username} should be {ExpectedNickname}.", member.DisplayName, member.Username, expectedDisplayName);
			invalidPlayerClanMatches.TryAdd(member, expectedDisplayName); // An exact match has been found using the player name, however, the clan tag does not match.
		}
	}

	private async Task NotifyNicknameIssues(IDiscordChannel bottestChannel, IDiscordGuild guild, List<IDiscordMember> invalidPlayerMatches, Dictionary<IDiscordMember, string> invalidPlayerClanMatches, int skipped)
	{
		if (invalidPlayerClanMatches.Count + invalidPlayerMatches.Count == 0)
		{
			await bottestChannel.SendMessageAsync("De gebruikersbijnamen zijn nagekeken; geen wijzigingen waren nodig.");
			_logger.LogInformation("All nicknames have been reviewed; no changes were necessary ({Skipped} skipped).", skipped);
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
					await _messageService.SendMessage(bottestChannel, null, guild.Name, $"De gebruikersbijnaam van **{memberChange.Key.Username}** is aangepast van **{oldNickname}** naar **{memberChange.Value}**");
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
				await _messageService.SendMessage(bottestChannel, null, guild.Name, $"De gebruikersbijnaam **{memberNotFound.DisplayName}** van **{memberNotFound.Username}** komt niet overeen met een WoTB-spelersnaam. Er is een privébericht verstuurd met het verzoek tot correctie.");
			}
			else
			{
				_logger.LogWarning("Nickname {Nickname} of {Username} does not match any WoTB player name, and the private message asking them to correct it could not be sent.", memberNotFound.DisplayName, memberNotFound.Username);
				await _messageService.SendMessage(bottestChannel, null, guild.Name, $"De gebruikersbijnaam **{memberNotFound.DisplayName}** van **{memberNotFound.Username}** komt niet overeen met een WoTB-spelersnaam. Het privébericht met het verzoek tot correctie kon niet verstuurd worden.");
			}
		}

		_logger.LogInformation("Nickname check summary: {Changed} changed, {Failed} failed, {NotAllowed} not allowed, {NotFound} without matching WoTB player, {Skipped} skipped, {PrivateMessagesSent} private messages sent.",
			changed, failed, notAllowed, invalidPlayerMatches.Count, skipped, privateMessagesSent);
	}

	private async Task<bool> SendPrivateMessageToUpdateNickname(IDiscordMember member, IDiscordGuild guild)
	{
		string botName = guild.CurrentMember?.DisplayName ?? DefaultBotName;
		string message = $"Hallo,\n\nVoor iedere gebruiker in de NLBE discord server wordt gecontroleerd of de ingestelde bijnaam overeenkomt met je WoTB spelersnaam.\nHelaas is dit voor jou niet het geval.\nWil je dit aanpassen?\nVoor meer informatie, zie het #regels kanaal.\n\nAlvast bedankt!\n- {botName}";
		return await _messageService.SendPrivateMessage(member, guild.Name, message) != null;
	}
}
