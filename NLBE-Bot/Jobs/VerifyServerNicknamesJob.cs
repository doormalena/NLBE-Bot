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

	/// <summary>In the report, instead of the action: a deputy refused the clan role of this member.</summary>
	private const string RefusedAction = "geweigerd door deputy";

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

			if (Guard.ReturnIfNull(guild.GetChannel(_options.ChannelIds.BotNotifications), _logger, "Bot Notifications channel", out IDiscordChannel botNotificationsChannel) ||
				Guard.ReturnIfNull(guild.GetRole(_options.RoleIds.Members), _logger, "Members role", out IDiscordRole memberRole))
			{
				_logger.LogError("Daily nickname check skipped until tomorrow: the Bot Notifications channel {ChannelId} or the Members role {RoleId} is missing.", _options.ChannelIds.BotNotifications, _options.RoleIds.Members);
				return false;
			}

			IReadOnlyCollection<IDiscordMember> members = await guild.GetAllMembersAsync();
			NicknameCheckResults results = new();

			_logger.LogInformation("Checking the nicknames of {MemberCount} server members.", members.Count);

			foreach (IDiscordMember member in members)
			{
				if (!await TryEvaluateMember(memberRole, results, member))
				{
					results.SkippedIds.Add(member.Id);
				}
			}

			ForgetSolvedNicknameProblems(results);
			string footer = $"Dagelijkse bijnaamcontrole · {now:dd-MM-yyyy HH:mm}";
			await ReportClanRoleMismatches(botNotificationsChannel, results.ClanRoleMismatches, footer);
			await NotifyNicknameIssues(botNotificationsChannel, guild, results, now, footer);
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
		bool isRefused = IsClanRoleRefused(member, inGameNickname, expectedDisplayName);

		if (!expectedDisplayName.Equals(inGameNickname, StringComparison.Ordinal))
		{
			_logger.LogDebug("Clan of {Username} in the game ({InGameNickname}) does not match their clan role ({ExpectedNickname}).", member.Username, inGameNickname, expectedDisplayName);
			results.ClanRoleMismatches.Add(new ClanRoleMismatch(member, inGameNickname, expectedDisplayName, isRefused));
		}

		if (!member.DisplayName.Equals(expectedDisplayName, StringComparison.Ordinal))
		{
			_logger.LogDebug("Nickname {Nickname} of {Username} should be {ExpectedNickname}.", member.DisplayName, member.Username, expectedDisplayName);
			results.InvalidPlayerClanMatches.TryAdd(member, expectedDisplayName); // An exact match has been found using the player name, however, the clan tag does not match.
		}
	}

	/// <summary>
	/// Whether a deputy refused the member the role of the clan the player is in now. The refusal is forgotten when the member has a
	/// clan role or the player is in another clan.
	/// </summary>
	private bool IsClanRoleRefused(IDiscordMember member, string inGameNickname, string expectedNickname)
	{
		string? refusedTag = _botState.GetRefusedClanRole(member.Id);

		if (refusedTag == null)
		{
			return false;
		}

		if (UserService.SplitClanTag(inGameNickname).ClanTag == refusedTag && string.IsNullOrEmpty(UserService.SplitClanTag(expectedNickname).ClanTag))
		{
			return true;
		}

		_logger.LogDebug("The refused clan role {ClanTag} of {Username} is forgotten: they have a clan role, or the player changed clans.", refusedTag, member.Username);
		_botState.SetRefusedClanRole(member.Id, null);
		return false;
	}

	/// <summary>
	/// Tells the moderators in Bot Notifications about members whose clan in the game differs from their clan role, so they can
	/// give or take the role. The bot does not change roles itself.
	/// </summary>
	private async Task ReportClanRoleMismatches(IDiscordChannel botNotificationsChannel, List<ClanRoleMismatch> mismatches, string footer)
	{
		MemberReport report = new("Clanrol wijkt af",
			"De clan in het spel komt niet overeen met de clanrol op Discord. Pas de clanrol aan zoals in de kolom Actie, of voeg " +
			"de speler in het spel toe aan de clan van de rol. Tot die tijd volgt de bijnaam de clanrol." +
			(mismatches.Any(mismatch => mismatch.IsRefused) ? $" Bij \u201C{RefusedAction}\u201D is niets te doen." : string.Empty),
			["Lid", "Clan: spel / rol", "Actie"])
		{
			Footer = footer
		};

		foreach (ClanRoleMismatch mismatch in mismatches)
		{
			_logger.LogInformation("Clan of {Username} in the game ({InGameNickname}) does not match their clan role; the nickname follows the clan role ({ExpectedNickname}).",
				mismatch.Member.Username, mismatch.InGameNickname, mismatch.ExpectedNickname);

			string? gameTag = UserService.SplitClanTag(mismatch.InGameNickname).ClanTag;
			string? roleTag = UserService.SplitClanTag(mismatch.ExpectedNickname).ClanTag;
			report.AddRow(mismatch.Member.Mention, $"{MemberReport.Text(NoClanIfEmpty(gameTag))} / {MemberReport.Text(NoClanIfEmpty(roleTag))}", mismatch.IsRefused ? RefusedAction : DescribeClanRoleAction(gameTag, roleTag));
		}

		await report.PostAsync(_messageService, botNotificationsChannel);
	}

	private static string NoClanIfEmpty(string? clanTag)
	{
		return string.IsNullOrEmpty(clanTag) ? "geen" : clanTag;
	}

	/// <summary>
	/// What a moderator does with the clan role. The clan role decides the tag of the expected nickname, so
	/// <paramref name="roleTag"/> is the member's clan role; an empty <paramref name="gameTag"/> means no clan in the game.
	/// </summary>
	internal static string DescribeClanRoleAction(string? gameTag, string? roleTag)
	{
		if (string.IsNullOrEmpty(roleTag))
		{
			return $"rol {gameTag} geven".EscapeUserText();
		}

		return !string.IsNullOrEmpty(gameTag) && UserService.NlbeClanTags.Contains(gameTag)
			? $"rol {roleTag} vervangen door {gameTag}".EscapeUserText()
			: $"rol {roleTag} afnemen".EscapeUserText();
	}

	private async Task NotifyNicknameIssues(IDiscordChannel botNotificationsChannel, IDiscordGuild guild, NicknameCheckResults results, DateTime now, string footer)
	{
		List<IDiscordMember> invalidPlayerMatches = results.InvalidPlayerMatches;
		Dictionary<IDiscordMember, string> invalidPlayerClanMatches = results.InvalidPlayerClanMatches;
		int skipped = results.SkippedIds.Count;

		if (invalidPlayerClanMatches.Count + invalidPlayerMatches.Count == 0)
		{
			// Only logged: a daily "nothing to do" in Bot Notifications is noise.
			_logger.LogInformation("All nicknames have been reviewed; no changes were necessary ({Skipped} skipped, {ClanRoleMismatches} clan role mismatches).", skipped, results.ClanRoleMismatches.Count);
			return;
		}

		int failed = 0, privateMessagesSent = 0;
		MemberReport changedReport = new("Bijnamen aangepast",
			"De bot heeft deze bijnamen aangepast aan de WoTB-spelersnaam en de clanrol. Er is niets te doen.",
			["Lid", "Oude bijnaam", "Nieuwe bijnaam"])
		{
			Severity = MessageSeverity.Information,
			Footer = footer
		};
		MemberReport notAllowedReport = new("Bijnamen niet aan te passen",
			"De bot mag deze bijnamen niet aanpassen: de rol van het lid staat boven die van de bot, of het lid is eigenaar van de " +
			"server. De leden kregen een privébericht met het verzoek hun bijnaam aan te passen; doe het anders zelf.",
			["Lid", "Huidige bijnaam", "Verwachte bijnaam"])
		{
			Footer = footer
		};

		// Apply changes and notify users
		foreach (KeyValuePair<IDiscordMember, string> memberChange in invalidPlayerClanMatches)
		{
			string oldNickname = memberChange.Key.DisplayName;

			try
			{
				if (await _userService.ChangeMemberNickname(memberChange.Key, memberChange.Value))
				{
					changedReport.AddRow(memberChange.Key.Mention, MemberReport.Text(oldNickname), MemberReport.Text(memberChange.Value));
				}
				else
				{
					failed++; // UserService logged the error.
				}
			}
			catch (UnauthorizedAccessException ex)
			{
				_logger.LogWarning(ex, "Not allowed to change the nickname of {Username} (role above the bot's role, or server owner); asking them by private message.", memberChange.Key.Username);
				notAllowedReport.AddRow(memberChange.Key.Mention, MemberReport.Text(oldNickname), MemberReport.Text(memberChange.Value));

				if (await SendPrivateMessageToUpdateNickname(memberChange.Key, guild))
				{
					privateMessagesSent++;
				}
			}
		}

		await changedReport.PostAsync(_messageService, botNotificationsChannel);
		await notAllowedReport.PostAsync(_messageService, botNotificationsChannel);
		privateMessagesSent += await ReportMembersWithoutPlayerAsync(botNotificationsChannel, guild, invalidPlayerMatches, now, footer);

		_logger.LogInformation("Nickname check summary: {Changed} changed, {Failed} failed, {NotAllowed} not allowed, {NotFound} without matching WoTB player, {Skipped} skipped, {ClanRoleMismatches} clan role mismatches, {PrivateMessagesSent} private messages sent.",
			changedReport.Count, failed, notAllowedReport.Count, invalidPlayerMatches.Count, skipped, results.ClanRoleMismatches.Count, privateMessagesSent);
	}

	/// <summary>
	/// Asks the members whose nickname matches no WoTB player by private message, and reports them with the number of daily
	/// checks in a row, when they were last online and since when they are a member. From
	/// <see cref="NicknameCheckOptions.DaysBeforeRemovalProposal"/> checks on, the report proposes to remove them, every day, and
	/// the bot no longer asks them, until their nickname matches again.
	/// </summary>
	/// <returns>The number of private messages sent.</returns>
	private async Task<int> ReportMembersWithoutPlayerAsync(IDiscordChannel botNotificationsChannel, IDiscordGuild guild, List<IDiscordMember> members, DateTime now, string footer)
	{
		int removalDays = _options.NicknameCheck.DaysBeforeRemovalProposal;
		DateTimeOffset? recordedSince = _botState.LastOnlineRecordedSince;
		string lastOnlineNote = recordedSince.HasValue
			? $" Laatst online wordt bijgehouden sinds {recordedSince.Value.ToLocalTime():dd-MM-yyyy}."
			: " Laatst online wordt nog niet bijgehouden.";
		string[] columns = ["Lid", "Bijnaam", "Dag · laatst online · lid sinds"];

		MemberReport sentReport = new("Bijnamen zonder WoTB-speler",
			"Deze bijnamen komen niet overeen met een WoTB-spelersnaam. De leden kregen een privébericht met het verzoek hun " +
			$"bijnaam aan te passen. Na {removalDays} dagen op rij stelt de bot voor ze te verwijderen.{lastOnlineNote}", columns)
		{
			Footer = footer
		};
		MemberReport notSentReport = new("Bijnamen zonder WoTB-speler, privébericht niet verstuurd",
			"Deze bijnamen komen niet overeen met een WoTB-spelersnaam, en het privébericht met het verzoek de bijnaam aan te " +
			$"passen kon niet verstuurd worden. Vraag het ze zelf. Na {removalDays} dagen op rij stelt de bot voor ze te verwijderen.{lastOnlineNote}", columns)
		{
			Footer = footer
		};
		MemberReport removalReport = new("Voorstel: leden verwijderen",
			$"De bijnaam van deze leden komt al {removalDays} of meer dagelijkse controles op rij niet overeen met een WoTB-spelersnaam. " +
			"Verwijder ze van de server. De bot stuurt ze geen privébericht meer, en meldt ze hier elke dag tot hun bijnaam " +
			$"weer klopt.{lastOnlineNote}", columns)
		{
			Footer = footer
		};

		foreach (IDiscordMember member in members)
		{
			NicknameProblem problem = CountNicknameProblem(member.Id, now);
			string activity = $"{DescribeLastOnline(member)} · {member.JoinedAt.ToLocalTime():dd-MM-yyyy}";

			if (problem.Days >= removalDays)
			{
				_logger.LogInformation("Nickname {Nickname} of {Username} has matched no WoTB player for {Days} checks in a row since {Since:yyyy-MM-dd}; proposed to remove the member, without a private message.", member.DisplayName, member.Username, problem.Days, problem.Since);
				removalReport.AddRow(member.Mention, MemberReport.Text(member.DisplayName), $"{problem.Days} · {activity}");
			}
			else if (await SendPrivateMessageToUpdateNickname(member, guild))
			{
				_logger.LogInformation("Nickname {Nickname} of {Username} does not match any WoTB player name (day {Days} of {RemovalDays}); a private message asked them to correct it.", member.DisplayName, member.Username, problem.Days, removalDays);
				sentReport.AddRow(member.Mention, MemberReport.Text(member.DisplayName), $"{problem.Days}/{removalDays} · {activity}");
			}
			else
			{
				_logger.LogWarning("Nickname {Nickname} of {Username} does not match any WoTB player name (day {Days} of {RemovalDays}), and the private message asking them to correct it could not be sent.", member.DisplayName, member.Username, problem.Days, removalDays);
				notSentReport.AddRow(member.Mention, MemberReport.Text(member.DisplayName), $"{problem.Days}/{removalDays} · {activity}");
			}
		}

		await sentReport.PostAsync(_messageService, botNotificationsChannel);
		await notSentReport.PostAsync(_messageService, botNotificationsChannel);
		await removalReport.PostAsync(_messageService, botNotificationsChannel);
		return sentReport.Count;
	}

	/// <summary>
	/// Counts today's check for the member: one day more than the previous check, or the first day. A check that runs again
	/// on the same day (after a failure) does not count twice.
	/// </summary>
	private NicknameProblem CountNicknameProblem(ulong memberId, DateTime now)
	{
		NicknameProblem? previous = _botState.GetNicknameProblem(memberId);

		if (previous != null && previous.LastCounted == now.Date)
		{
			return previous;
		}

		NicknameProblem problem = new()
		{
			Since = previous?.Since ?? now.Date,
			Days = (previous?.Days ?? 0) + 1,
			LastCounted = now.Date
		};
		_botState.SetNicknameProblem(memberId, problem);
		return problem;
	}

	private string DescribeLastOnline(IDiscordMember member)
	{
		if (member.IsOnline)
		{
			return "nu";
		}

		DateTimeOffset? lastOnline = _botState.GetLastOnline(member.Id);
		return lastOnline.HasValue ? $"{lastOnline.Value.ToLocalTime():dd-MM-yyyy}" : "niet gezien";
	}

	/// <summary>
	/// Forgets the day count of members whose nickname matches a WoTB player again, or who are no longer checked (they left, or
	/// lost the Members role). A member the check skipped after an API error keeps their count.
	/// </summary>
	private void ForgetSolvedNicknameProblems(NicknameCheckResults results)
	{
		HashSet<ulong> stillOpen = [.. results.InvalidPlayerMatches.Select(member => member.Id), .. results.SkippedIds];

		foreach (ulong memberId in _botState.GetMembersWithNicknameProblem().Where(memberId => !stillOpen.Contains(memberId)))
		{
			_logger.LogDebug("Nickname of member {MemberId} matches a WoTB player again, or the member is no longer checked; the day count is reset.", memberId);
			_botState.SetNicknameProblem(memberId, null);
		}
	}

	private async Task<bool> SendPrivateMessageToUpdateNickname(IDiscordMember member, IDiscordGuild guild)
	{
		string message = $"Hallo {InGameName.Format(member)},\n\nVoor iedere gebruiker in de NLBE discord server wordt gecontroleerd of de ingestelde bijnaam overeenkomt met je WoTB spelersnaam.\nHelaas is dit voor jou niet het geval.\nWil je dit aanpassen?\nVoor meer informatie, zie het #regels kanaal.\n\nAlvast bedankt!";
		return await _messageService.SendPrivateMessage(member, guild.Name, message) != null;
	}

	/// <summary>A member whose clan in the game differs from their clan role.</summary>
	private sealed record ClanRoleMismatch(IDiscordMember Member, string InGameNickname, string ExpectedNickname, bool IsRefused);

	private sealed class NicknameCheckResults
	{
		/// <summary>Members whose nickname matches no WoTB player.</summary>
		public List<IDiscordMember> InvalidPlayerMatches { get; } = [];

		/// <summary>Members whose nickname must change, with the nickname they must get.</summary>
		public Dictionary<IDiscordMember, string> InvalidPlayerClanMatches { get; } = [];

		public List<ClanRoleMismatch> ClanRoleMismatches { get; } = [];

		/// <summary>Members that could not be checked.</summary>
		public HashSet<ulong> SkippedIds { get; } = [];
	}
}
