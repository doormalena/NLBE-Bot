namespace NLBE_Bot.EventHandlers;

using DSharpPlus;
using DSharpPlus.Entities;
using DSharpPlus.EventArgs;
using DSharpPlus.Exceptions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NLBE_Bot.Configuration;
using NLBE_Bot.Helpers;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Models;
using NLBE_Bot.Services;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Data;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using WorldOfTanksBlitzApi;
using WorldOfTanksBlitzApi.Interfaces;
using WorldOfTanksBlitzApi.Models;

internal class GuildMemberEventHandler(ILogger<GuildMemberEventHandler> logger,
									   IOptions<BotOptions> options,
									   IChannelService channelService,
									   IUserService userService,
									   IMessageService messageService,
									   IAccountsRepository accountRepository,
									   IClansRepository clanRepository,
									   TimeProvider timeProvider) : EventHandlerBase(options, logger), IGuildMemberEventHandler
{
	/// <summary>
	/// How often a new member is asked for their player name, or to choose an account, before registration stops.
	/// </summary>
	internal const int MaxRegistrationAttempts = 5;

	private readonly TimeProvider _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));

	private readonly ILogger<GuildMemberEventHandler> _logger = logger ?? throw new ArgumentNullException(nameof(logger));
	private readonly IChannelService _channelService = channelService ?? throw new ArgumentNullException(nameof(channelService));
	private readonly IUserService _userService = userService ?? throw new ArgumentNullException(nameof(userService));
	private readonly IMessageService _messageService = messageService ?? throw new ArgumentNullException(nameof(messageService));
	private readonly IAccountsRepository _accountRepository = accountRepository ?? throw new ArgumentNullException(nameof(accountRepository));
	private readonly IClansRepository _clanRepository = clanRepository ?? throw new ArgumentNullException(nameof(clanRepository));

	/// <summary>
	/// The members whose registration is running, by member ID.
	/// </summary>
	private readonly ConcurrentDictionary<ulong, byte> _registrationsInProgress = new();

	/// <summary>
	/// The members whose NLBE clan tag is being removed, by member ID, so two updates in a row are explained once.
	/// </summary>
	private readonly ConcurrentDictionary<ulong, byte> _clanTagRemovalsInProgress = new();

	public override void Register(IDiscordClient client, IBotState botState)
	{
		_ = client ?? throw new ArgumentNullException(nameof(client));
		_botState = botState ?? throw new ArgumentNullException(nameof(botState));

		client.GuildMemberAdded += OnMemberAdded;
		client.GuildMemberUpdated += OnMemberUpdated;
		client.GuildMemberRemoved += OnMemberRemoved;
		client.PresenceUpdated += OnPresenceUpdated;
	}

	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	private async Task OnMemberAdded(DiscordClient sender, GuildMemberAddEventArgs e)
	{
		await HandleMemberAdded(new DiscordClientWrapper(sender), new DiscordGuildWrapper(e.Guild), new DiscordMemberWrapper(e.Member));
	}

	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	private async Task OnMemberUpdated(DiscordClient _, GuildMemberUpdateEventArgs e)
	{
		// e.Member is the member after the update, so its roles are e.RolesAfter.
		await HandleMemberUpdated(new DiscordGuildWrapper(e.Guild), new DiscordMemberWrapper(e.Member), e.NicknameAfter);
	}

	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	private async Task OnMemberRemoved(DiscordClient _, GuildMemberRemoveEventArgs e)
	{
		await HandleMemberRemoved(new DiscordGuildWrapper(e.Guild), new DiscordMemberWrapper(e.Member));
	}

	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	private async Task OnPresenceUpdated(DiscordClient _, PresenceUpdateEventArgs e)
	{
		DiscordGuild? guild = e.PresenceAfter?.Guild;

		if (guild == null || e.User == null)
		{
			return;
		}

		await HandlePresenceUpdated(new DiscordGuildWrapper(guild), e.User.Id, e.User.IsBot,
			e.PresenceBefore is { Status: not UserStatus.Offline }, e.PresenceAfter is { Status: not UserStatus.Offline });
	}

	/// <summary>
	/// Records when a member was last online (online, idle or do not disturb), for the daily nickname check: Discord keeps no
	/// "last seen" time that a bot can read. Going offline also counts, because the member was online until then.
	/// </summary>
	internal async Task HandlePresenceUpdated(IDiscordGuild guild, ulong userId, bool isBot, bool wasOnline, bool isOnline)
	{
		if (isBot || !(wasOnline || isOnline))
		{
			return;
		}

		await ExecuteIfAllowedAsync("PresenceUpdated", guild, () =>
		{
			_botState!.SetLastOnline(userId, _timeProvider.GetUtcNow());
			return Task.CompletedTask;
		}, userId: userId);
	}

	internal async Task HandleMemberAdded(IDiscordClient sender, IDiscordGuild guild, IDiscordMember member)
	{
		await ExecuteIfAllowedAsync("GuildMemberAdded", guild, () => RegisterAsync(sender, guild, member, started: null), userId: member.Id, username: member.Username);
	}

	/// <summary>
	/// The registrations resumed by the last <see cref="CatchUpRegistrations"/>; they can take days, so it does not wait for them.
	/// </summary>
	internal Task ResumedRegistrations
	{
		get; private set;
	} = Task.CompletedTask;

	/// <summary>
	/// How long a new member has to answer before they are removed from the server.
	/// </summary>
	private TimeSpan WaitTime => TimeSpan.FromDays(_options.NewPlayerWaitTimeInDays);

	/// <summary>
	/// Mentions the Discord admin role, so the members who can act on a request in the BotNotifications channel are notified. The role is
	/// only notified when it is mentionable or the bot has Mention Everyone.
	/// </summary>
	private string DiscordAdminMention => $"<@&{_options.RoleIds.DiscordAdmin}>";

	/// <summary>
	/// Catches up on registrations the bot missed or that were interrupted while it was offline, hung or restarted, without asking
	/// anyone twice:
	/// <list type="bullet">
	/// <item>A registration the bot started (see <see cref="IBotState.GetRegistrationStarted"/>) resumes silently: the bot waits for
	/// the answer until the original deadline, and only asks again when the member posted while it was offline.</item>
	/// <item>A member without any role who joined within the deadline joined while the bot was offline, and is welcomed.</item>
	/// <item>Any other unregistered member (for example from before these registrations were stored) waited too long to be asked:
	/// the bot lists them once in the deputies channel, with when they joined, so a moderator can remove them.</item>
	/// </list>
	/// Members waiting for a moderator are not asked again.
	/// </summary>
	public async Task CatchUpRegistrations(IDiscordClient client, IDiscordGuild guild)
	{
		await ExecuteIfAllowedAsync("Startup:MissedRegistrations", guild, async () =>
		{
			IReadOnlyCollection<IDiscordMember> members = await guild.GetAllMembersAsync();
			DateTimeOffset now = _timeProvider.GetUtcNow();
			HashSet<ulong> unregistered = [.. members.Where(IsUnregistered).Select(member => member.Id)];

			ForgetRegisteredMembers(unregistered);

			HashSet<ulong> waitingForModerator = [.. _botState!.GetMembersWaitingForModerator()];
			List<IDiscordMember> toRegister = [];
			List<IDiscordMember> tooLate = [];

			foreach (IDiscordMember member in members.Where(member => unregistered.Contains(member.Id) &&
																	  !waitingForModerator.Contains(member.Id) &&
																	  !_registrationsInProgress.ContainsKey(member.Id)))
			{
				if (_botState.GetRegistrationStarted(member.Id).HasValue || now - member.JoinedAt < WaitTime)
				{
					toRegister.Add(member);
				}
				else
				{
					tooLate.Add(member);
				}
			}

			_logger.LogInformation("Checked {MemberCount} members for missed registrations: {RegisterCount} to register or resume, {TooLateCount} waited too long, {WaitingCount} waiting for a moderator.",
				members.Count, toRegister.Count, tooLate.Count, waitingForModerator.Count);

			await ReportMembersWaitingTooLongAsync(guild, tooLate, now);

			// Started side by side: a registration waits days for an answer.
			ResumedRegistrations = Task.WhenAll(toRegister.Select(member =>
				ExecuteIfAllowedAsync("Startup:ResumeRegistration", guild, () => RegisterAsync(client, guild, member, _botState.GetRegistrationStarted(member.Id)), userId: member.Id, username: member.Username)));
		});
	}

	/// <summary>
	/// Whether the member has not finished a registration: they have no roles at all, or still have the Noob role.
	/// </summary>
	private bool IsUnregistered(IDiscordMember member)
	{
		return !member.IsBot && (!member.Roles.Any() || HasRole(member, _options.RoleIds.Noob));
	}

	/// <summary>
	/// Forgets the members a moderator helped or who left the server: they are registered now, or no longer here.
	/// </summary>
	private void ForgetRegisteredMembers(HashSet<ulong> unregistered)
	{
		foreach (ulong memberId in _botState!.GetMembersWaitingForModerator().Where(memberId => !unregistered.Contains(memberId)))
		{
			_botState.SetWaitingForModerator(memberId, false);
		}

		foreach (ulong memberId in _botState.GetMembersRegistering().Where(memberId => !unregistered.Contains(memberId)))
		{
			_botState.SetRegistrationStarted(memberId, null);
		}
	}

	/// <summary>
	/// Lists the members who waited longer than the deadline without a registration in Bot Notifications, once: they are put on
	/// the list of members waiting for a moderator, so the next start neither asks nor lists them again.
	/// </summary>
	private async Task ReportMembersWaitingTooLongAsync(IDiscordGuild guild, List<IDiscordMember> members, DateTimeOffset now)
	{
		if (members.Count == 0 ||
			Guard.ReturnIfNull(guild.GetChannel(_options.ChannelIds.BotNotifications), _logger, "Bot Notifications channel", out IDiscordChannel botNotificationsChannel))
		{
			return;
		}

		MemberReport report = new("Registratie niet afgerond",
			$"Deze leden hebben de registratie niet afgerond en wachten al langer dan {_options.NewPlayerWaitTimeInDays} dag(en). " +
			"De bot vraagt ze niet opnieuw; overweeg ze van de server te verwijderen.",
			["Lid", "Lid sinds", "Dagen"])
		{
			Footer = $"Inhaalcontrole · {now.ToLocalTime():dd-MM-yyyy HH:mm}"
		};

		foreach (IDiscordMember member in members.OrderBy(member => member.JoinedAt))
		{
			report.AddRow(member.Mention, $"{member.JoinedAt:dd-MM-yyyy}", $"{(int) (now - member.JoinedAt).TotalDays}");
		}

		await report.PostAsync(_messageService, botNotificationsChannel);

		foreach (IDiscordMember member in members)
		{
			_botState!.SetWaitingForModerator(member.Id, true);
		}

		_logger.LogInformation("Listed {Count} members who waited longer than {WaitDays} day(s) without a registration in the Bot Notifications channel for a moderator: {Usernames}.",
			members.Count, _options.NewPlayerWaitTimeInDays, string.Join(", ", members.Select(member => member.Username)));

		// Their registration questions are no longer answered, so they only clutter the welcome channel.
		IDiscordChannel? welcomeChannel = guild.GetChannel(_options.ChannelIds.Welcome);

		if (welcomeChannel != null)
		{
			await _channelService.CleanChannelAsync(welcomeChannel, [.. members.Select(member => member.Id)]);
		}
	}

	/// <param name="started">When the bot started the member's registration earlier, if it did; <c>null</c> for a new registration.</param>
	private async Task RegisterAsync(IDiscordClient sender, IDiscordGuild guild, IDiscordMember member, DateTimeOffset? started)
	{
		if (!_registrationsInProgress.TryAdd(member.Id, 0))
		{
			_logger.LogDebug("The registration of {Username} is already running.", member.Username);
			return;
		}

		try
		{
			await RegisterNewMemberAsync(sender, guild, member, started);
		}
		finally
		{
			_registrationsInProgress.TryRemove(member.Id, out _);
		}
	}

	private async Task RegisterNewMemberAsync(IDiscordClient sender, IDiscordGuild guild, IDiscordMember member, DateTimeOffset? started)
	{
		if (Guard.ReturnIfNull(guild.GetChannel(_options.ChannelIds.Welcome), _logger, "Welcome channel", out IDiscordChannel welcomeChannel) ||
			Guard.ReturnIfNull(guild.GetChannel(_options.ChannelIds.Rules), _logger, "Rules channel", out IDiscordChannel rulesChannel) ||
			Guard.ReturnIfNull(guild.GetRole(_options.RoleIds.Noob), _logger, "Noob role", out IDiscordRole noobRole) ||
			Guard.ReturnIfNull(guild.GetRole(_options.RoleIds.MustReadRules), _logger, "MustReadRules role", out IDiscordRole rulesNotReadRole) ||
			Guard.ReturnIfNull(await sender.GetUserAsync(member.Id), _logger, "User", out IDiscordUser user))
		{
			_logger.LogError("Registration of {Username} not started: a required channel, role or the Discord user is missing. A moderator must register them by hand.", member.Username);
			return;
		}

		DateTimeOffset now = _timeProvider.GetUtcNow();
		TimeSpan firstTimeout = WaitTime;
		bool askFirstQuestion = true;

		if (started.HasValue)
		{
			DateTimeOffset deadline = started.Value + WaitTime;

			if (await PostedSinceAsync(welcomeChannel, member, started.Value))
			{
				// Their answer may have come in while the bot was offline, and was then never read.
				_logger.LogInformation("Resuming the registration of {Username}: they posted in the welcome channel while it was interrupted, so the question is asked again.", member.Username);
				await welcomeChannel.SendMessageAsync(member.Mention, MessageStyle.CreateEmbed(MessageSeverity.Warning, "Door een storing van de bot is je antwoord niet verwerkt. We proberen het opnieuw."));
			}
			else
			{
				_logger.LogInformation("Resuming the registration of {Username}: waiting for their answer until {Deadline}.", member.Username, deadline);
				firstTimeout = deadline - now;
				askFirstQuestion = false;
			}
		}
		else
		{
			_logger.LogInformation("Member {Username} joined the server; starting registration.", member.Username);
			await member.GrantRoleAsync(noobRole);
			_logger.LogDebug("Gave {Username} the Noob role.", member.Username);
			_botState!.SetRegistrationStarted(member.Id, now);
			await welcomeChannel.SendMessageAsync(member.Mention, MessageStyle.CreateEmbed(MessageSeverity.Information, $"Welkom op de NLBE Discord-server! 👋\nBeantwoord eerst de vraag over je WoTB-spelersnaam en neem daarna even de tijd om de regels in {rulesChannel.Mention} goed door te lezen. Veel plezier!"));
		}

		IReadOnlyList<WotbAccountListItem>? searchResults = await FindMatchingAccountsAsync(welcomeChannel, user, guild, firstTimeout, askFirstQuestion);
		WotbAccountListItem? selectedAccount = searchResults == null ? null : await SelectAccountAsync(searchResults, welcomeChannel, user);

		if (selectedAccount == null)
		{
			return; // The reason was logged; the member keeps the Noob role (or was removed for not answering).
		}

		_logger.LogDebug("Member {Username} identified as WoTB player {PlayerName} ({AccountId}).", member.Username, selectedAccount.Nickname, selectedAccount.AccountId);
		await ProcessAccountInfoAsync(selectedAccount, member);

		await TrySendPrivateMessageAsync(member, "We zijn er bijna!\nNeem nog even een moment om de regels in **#regels** door te nemen, dan ben je helemaal klaar ✅.");
		await member.RevokeRoleAsync(noobRole);
		await member.GrantRoleAsync(rulesNotReadRole);
		_botState!.SetRegistrationStarted(member.Id, null);
		_logger.LogInformation("Registration of {Username} finished as WoTB player {PlayerName} ({AccountId}): Noob role replaced by MustReadRules; waiting for the rules to be accepted.",
			member.Username, selectedAccount.Nickname, selectedAccount.AccountId);

		// Note: we do not remove the MustReadRules role here. When the user reacts on the rules message (see MessageEventHandler.HandleMessageReactionAdded):
		// - The MustReadRules role will be removed.
		// - The member will get the Members role.
		// - The username will be updated (if needed).
		// - The user will be welcomed in the general channel.

		await _channelService.CleanChannelAsync(welcomeChannel, member);
	}

	/// <summary>
	/// Sends a private message that nothing else depends on. Members can block private messages from server members, so a failure
	/// is logged and the caller continues.
	/// </summary>
	/// <returns>Whether the message was sent.</returns>
	private async Task<bool> TrySendPrivateMessageAsync(IDiscordMember member, string message)
	{
		try
		{
			await member.SendMessageAsync(message);
			return true;
		}
		catch (Exception ex)
		{
			_logger.LogWarning(ex, "Could not send a private message to {Username} (they may block private messages from server members); continuing without it.", member.Username);
			return false;
		}
	}

	/// <summary>
	/// Whether the member posted in the channel since <paramref name="since"/>, among its latest messages.
	/// </summary>
	private static async Task<bool> PostedSinceAsync(IDiscordChannel channel, IDiscordMember member, DateTimeOffset since)
	{
		IReadOnlyList<IDiscordMessage> messages = await channel.GetMessagesAsync();
		return messages.Any(message => message.Author?.Id == member.Id && message.CreationTimestamp > since);
	}

	private static bool HasRole(IDiscordMember member, ulong roleId)
	{
		// Compare IDs: the wrappers are created on every access, so two wrappers of the same role are different objects.
		return member.Roles.Any(role => role.Id == roleId);
	}

	/// <summary>
	/// Keeps the clan tag in a member's nickname in line with their clan role, for example when an admin gives or takes the
	/// <c>Nlbe</c>/<c>Nlbe2</c> role or the member changes their nickname (see <see cref="IUserService.GetNicknameMatchingClanRole"/>).
	/// Discord raises this event for any change to a member (roles, nickname, avatar, timeout), and again after the bot changes the
	/// nickname; by then the nickname matches, so nothing more happens.
	/// </summary>
	/// <param name="member">The member after the update.</param>
	/// <param name="nickname">The member's server nickname after the update; <c>null</c> or empty when they have none.</param>
	internal async Task HandleMemberUpdated(IDiscordGuild guild, IDiscordMember member, string? nickname)
	{
		await ExecuteIfAllowedAsync("GuildMemberUpdated", guild, async () =>
		{
			IEnumerable<IDiscordRole> roles = member.Roles;

			if (roles.Any(role => role.Id == _options.RoleIds.Nlbe || role.Id == _options.RoleIds.Nlbe2))
			{
				_botState!.SetRefusedClanRole(member.Id, null); // An admin decided otherwise than the deputy who refused it.
			}

			// Members who are still registering (Noob) or never registered (no roles) get their nickname from the registration. A member
			// without a server nickname shows their Discord name, which is not ours to tag; the daily nickname check reports it.
			if (roles.Any(role => role.Id.Equals(_options.RoleIds.Noob)) || !roles.Any() || string.IsNullOrEmpty(nickname))
			{
				_logger.LogDebug("Update of {Username} skipped: still registering, no roles or no server nickname.", member.Username);
				return;
			}

			string editedName = _userService.GetNicknameMatchingClanRole(member);

			if (!string.IsNullOrEmpty(editedName) && !editedName.Equals(member.DisplayName, StringComparison.Ordinal))
			{
				_logger.LogInformation("Nickname {Nickname} of {Username} does not follow the server rules; correcting it.", member.DisplayName, member.Username);
				string? removedClanTag = GetRemovedNlbeClanTag(member.DisplayName, editedName);

				if (removedClanTag != null)
				{
					await RemoveNlbeClanTagAsync(guild, member, removedClanTag, editedName);
				}
				else
				{
					await TryChangeNicknameAsync(member, editedName);
				}
			}
			else
			{
				_logger.LogDebug("Nickname {Nickname} of {Username} already follows the server rules; nothing to change.", member.DisplayName, member.Username);
			}
		}, userId: member.Id, username: member.Username);
	}

	/// <summary>
	/// Changes the nickname; a member the bot is not allowed to rename is logged for a moderator.
	/// </summary>
	/// <returns>Whether the nickname was changed.</returns>
	private async Task<bool> TryChangeNicknameAsync(IDiscordMember member, string nickname)
	{
		try
		{
			return await _userService.ChangeMemberNickname(member, nickname);
		}
		catch (UnauthorizedAccessException ex)
		{
			// Members ranked above the bot, and the server owner, can't be renamed by the bot.
			_logger.LogError(ex, "Not allowed to change the nickname of {Username} to {Nickname}: their role is above the bot's role or they own the server.", member.Username, nickname);
			return false;
		}
	}

	/// <summary>
	/// The NLBE clan tag that the correction takes out of the nickname, or <c>null</c> when it takes none out (for example when it
	/// replaces one NLBE tag by the other for a member with that clan role).
	/// </summary>
	private static string? GetRemovedNlbeClanTag(string nickname, string correctedNickname)
	{
		string? oldTag = UserService.SplitClanTag(nickname).ClanTag;
		string? newTag = UserService.SplitClanTag(correctedNickname).ClanTag;
		return IsNlbeClanTag(oldTag) && !IsNlbeClanTag(newTag) ? oldTag : null;
	}

	private static bool IsNlbeClanTag(string? clanTag)
	{
		return clanTag != null && UserService.NlbeClanTags.Contains(clanTag);
	}

	/// <summary>
	/// Replaces an NLBE clan tag of a member without the clan role by the tag of their clan in the game, and explains it to the
	/// member (private message) and the moderators (Bot Notifications). The same goes for a member whose clan role was taken away.
	/// </summary>
	/// <param name="nicknameWithoutTag">The nickname to use when the clan in the game is not known.</param>
	private async Task RemoveNlbeClanTagAsync(IDiscordGuild guild, IDiscordMember member, string removedClanTag, string nicknameWithoutTag)
	{
		if (!_clanTagRemovalsInProgress.TryAdd(member.Id, 0))
		{
			// Another update of the member (such as a second role change) came in before the nickname was changed.
			_logger.LogDebug("The clan tag of {Username} is already being removed.", member.Username);
			return;
		}

		try
		{
			// Read before the change: the member shows the new nickname after it.
			string oldNickname = member.DisplayName;
			string newNickname = await GetNicknameWithRealClanTagAsync(member, nicknameWithoutTag);

			if (!await TryChangeNicknameAsync(member, newNickname))
			{
				return; // The reason was logged.
			}

			bool explained = await TrySendPrivateMessageAsync(member, CreateClanTagRemovedMessage(removedClanTag, newNickname));
			_logger.LogInformation("Removed clan tag {ClanTag} from the nickname of {Username}, who does not have the clan role; private message sent: {PrivateMessageSent}.", removedClanTag, member.Username, explained);
			await ReportRemovedClanTagAsync(guild, member, removedClanTag, oldNickname, newNickname, explained);
		}
		finally
		{
			_clanTagRemovalsInProgress.TryRemove(member.Id, out _);
		}
	}

	/// <summary>
	/// The nickname with the tag of the member's clan in the game, as the daily nickname check sets it, or
	/// <paramref name="nicknameWithoutTag"/> when the player is not found or the lookup fails.
	/// </summary>
	private async Task<string> GetNicknameWithRealClanTagAsync(IDiscordMember member, string nicknameWithoutTag)
	{
		string playerName = UserService.SplitClanTag(nicknameWithoutTag).PlayerName;

		try
		{
			string? expectedNickname = playerName.Length == 0 ? null : await _userService.GetExpectedNicknameAsync(playerName);

			if (expectedNickname != null)
			{
				return _userService.ApplyClanRole(member, expectedNickname);
			}

			_logger.LogInformation("No WoTB player named {PlayerName}; the nickname of {Username} is set without a clan tag.", playerName, member.Username);
		}
		catch (Exception ex)
		{
			_logger.LogWarning(ex, "Could not look up the clan of WoTB player {PlayerName}; the nickname of {Username} is set without a clan tag.", playerName, member.Username);
		}

		return nicknameWithoutTag;
	}

	private static string CreateClanTagRemovedMessage(string removedClanTag, string newNickname)
	{
		return $"Hallo {InGameName.Format(InGameName.FromDisplayName(newNickname))},\n\n" +
			$"De bot heeft de clantag **[{removedClanTag}]** uit je bijnaam gehaald. Volgens de regels is je bijnaam **\\[CLAN-NAAM\\] WOTB-NAAM**, met de clan waar je in zit, of **\\[\\] WOTB-NAAM** als je niet in een clan zit. " +
			$"De tag [{removedClanTag}] is alleen voor leden met de clanrol, en die heb je op dit moment niet. " +
			$"Je bijnaam is nu **{InGameName.Format(newNickname)}**.\n\n" +
			$"Hoor je bij **[{removedClanTag}]**? Vraag dan een moderator om je in het spel aan de clan toe te voegen en je de clanrol op Discord te geven. Daarna zet de bot de tag er vanzelf bij. Zo niet, dan hoef je niets te doen.\n" +
			"Voor meer informatie, zie het #regels kanaal.";
	}

	/// <summary>
	/// Tells the moderators in Bot Notifications why the nickname changed; a warning when they have to explain it to the member themselves.
	/// </summary>
	private async Task ReportRemovedClanTagAsync(IDiscordGuild guild, IDiscordMember member, string removedClanTag, string oldNickname, string newNickname, bool explained)
	{
		if (Guard.ReturnIfNull(guild.GetChannel(_options.ChannelIds.BotNotifications), _logger, "Bot Notifications channel", out IDiscordChannel botNotificationsChannel))
		{
			return;
		}

		string explanation = explained
			? "Het lid kreeg een privébericht met uitleg."
			: "Het privébericht met uitleg kon niet verstuurd worden; leg het zelf uit.";
		MemberReport report = new("Clantag verwijderd",
			$"Dit lid had de clantag [{removedClanTag}] in de bijnaam, maar niet de bijbehorende clanrol. De bot heeft de tag verwijderd: volgens de regels toont een bijnaam de clan waar iemand in zit. " +
			$"{explanation} Hoort het lid wel bij de clan? Voeg de speler dan in het spel toe aan de clan en geef de clanrol op Discord.",
			["Lid", "Oude bijnaam", "Nieuwe bijnaam"])
		{
			Severity = explained ? MessageSeverity.Information : MessageSeverity.Warning,
			Footer = $"Clantagcontrole · {_timeProvider.GetLocalNow():dd-MM-yyyy HH:mm}"
		};
		report.AddRow(member.Mention, MemberReport.Text(oldNickname), MemberReport.Text(newNickname));
		await report.PostAsync(_messageService, botNotificationsChannel);
	}

	internal async Task HandleMemberRemoved(IDiscordGuild guild, IDiscordMember member)
	{
		await ExecuteIfAllowedAsync("GuildMemberRemoved", guild, async () =>
		{
			IReadOnlyDictionary<ulong, IDiscordRole> serverRoles = guild.Roles;
			IEnumerable<IDiscordRole> roles = member.Roles;
			string roleList = GetCommaSeperatedRoleList(serverRoles, roles);

			// Logged before the channel checks, so a departure is always logged.
			_logger.LogInformation("Member {Username} ({Nickname}) left the server. Roles: {Roles}.", member.Username, member.DisplayName, roleList);
			_botState!.ForgetMember(member.Id);
			_botState!.SetRegistrationStarted(member.Id, null);
			_botState.SetWaitingForModerator(member.Id, false);

			if (member.IsBot)
			{
				_logger.LogDebug("{Username} is a bot; no departure message in the OldMembers channel.", member.Username);
				return;
			}

			if (Guard.ReturnIfNull(guild.GetChannel(_options.ChannelIds.OldMembers), _logger, "Old Members channel", out IDiscordChannel oudLedenChannel) ||
				Guard.ReturnIfNull(guild.GetChannel(_options.ChannelIds.Welcome), _logger, "Welcome channel", out IDiscordChannel welcomeChannel))
			{
				return;
			}

			if (roles.Any(role => role.Id.Equals(_options.RoleIds.Noob)))
			{
				_logger.LogInformation("Member {Username} left during registration; cleaning up the welcome channel.", member.Username);
				await _channelService.CleanChannelAsync(welcomeChannel, member);
			}

			List<EmbedField> fields = [];

			fields.Add(new()
			{
				Inline = true,
				Name = "Bijnaam:",
				Value = member.DisplayName
			});

			fields.Add(new()
			{
				Inline = true,
				Name = "Gebruiker:",
				Value = member.Username + "#" + member.Discriminator
			});

			fields.Add(new()
			{
				Inline = true,
				Name = "GebruikersID:",
				Value = member.Id.ToString()
			});

			fields.Add(new()
			{
				Inline = true,
				Name = "Rollen:",
				Value = roleList
			});

			EmbedOptions embedOptions = new()
			{
				Title = InGameName.Format(member) + " heeft de server verlaten",
				Fields = fields,
			};

			try
			{
				await _messageService.CreateEmbed(oudLedenChannel, embedOptions);
			}
			catch (Exception ex) when (ex is UnauthorizedException or UnauthorizedAccessException)
			{
				_logger.LogError(ex, "Could not post the departure of {Username} in the OldMembers channel ({ChannelId}): the bot has no access. Give the bot's role View Channel, Send Messages and Embed Links there.", member.Username, oudLedenChannel.Id);
			}
		}, userId: member.Id, username: member.Username);
	}

	/// <summary>
	/// Asks for the WoTB player name until it matches at least one account. Returns <c>null</c> when the member did not
	/// answer in time (they are removed from the server), gave an empty answer, or after <see cref="MaxRegistrationAttempts"/> attempts.
	/// </summary>
	/// <param name="firstTimeout">How long to wait for the first answer: less than the full wait time when a registration resumes.</param>
	/// <param name="askFirstQuestion">Whether to ask the first question; not when it was asked before an interruption.</param>
	private async Task<IReadOnlyList<WotbAccountListItem>?> FindMatchingAccountsAsync(IDiscordChannel channel, IDiscordUser user, IDiscordGuild guild, TimeSpan firstTimeout, bool askFirstQuestion)
	{
		for (int attempt = 1; attempt <= MaxRegistrationAttempts; attempt++)
		{
			string question = attempt == 1
				? "Wat is je WoTB-spelersnaam?"
				: "**We konden je opgegeven WoTB-spelersnaam niet vinden. Kun je het nog eens proberen?**\nWat is je WoTB-spelersnaam?";

			string? playerName = attempt == 1 ? await AskOrWaitAsync(channel, user, question, firstTimeout, askFirstQuestion)
											   : await _messageService.AskQuestion(channel, user, question, WaitTime, MessageSeverity.Warning);

			if (playerName == null)
			{
				await RemoveUnresponsiveMemberAsync(channel, user, guild);
				return null;
			}

			if (string.IsNullOrWhiteSpace(playerName))
			{
				_logger.LogInformation("Registration of {Username} stopped: no player name given.", user.Username);
				_botState!.SetWaitingForModerator(user.Id, true);
				_botState.SetRegistrationStarted(user.Id, null);
				return null;
			}

			IReadOnlyList<WotbAccountListItem> searchResults = await _accountRepository.SearchByNameAsync(SearchType.StartsWith, playerName);

			if (searchResults.Count > 0)
			{
				_logger.LogInformation("{Username} answered player name {PlayerName}: {Count} matching WoTB account(s).", user.Username, playerName, searchResults.Count);
				return searchResults;
			}

			_logger.LogInformation("{Username} answered player name {PlayerName}: no matching WoTB account (attempt {Attempt} of {MaxAttempts}).", user.Username, playerName, attempt, MaxRegistrationAttempts);
		}

		await StopRegistrationAsync(channel, user, "no matching WoTB player name");
		return null;
	}

	/// <summary>
	/// Asks the question, or only waits for the answer when it was asked before the registration was interrupted. Returns
	/// <c>null</c> when no answer came in time; when the deadline has already passed, without waiting.
	/// </summary>
	private async Task<string?> AskOrWaitAsync(IDiscordChannel channel, IDiscordUser user, string question, TimeSpan timeout, bool ask)
	{
		if (ask)
		{
			return await _messageService.AskQuestion(channel, user, question, timeout, MessageSeverity.Information);
		}

		return timeout > TimeSpan.Zero ? await _messageService.WaitForAnswer(channel, user, timeout) : null;
	}

	/// <summary>
	/// Removes a new member who did not answer within <see cref="BotOptions.NewPlayerWaitTimeInDays"/> and cleans the channel. When
	/// the bot cannot remove them, a moderator is asked to, and the bot does not ask the member again.
	/// </summary>
	private async Task RemoveUnresponsiveMemberAsync(IDiscordChannel channel, IDiscordUser user, IDiscordGuild guild)
	{
		await _messageService.SayNoResponse(channel);
		_logger.LogInformation("No answer from {Username} within {WaitDays} day(s); removing them from the server.", user.Username, _options.NewPlayerWaitTimeInDays);
		_botState!.SetRegistrationStarted(user.Id, null);
		IDiscordMember? member = await guild.GetMemberAsync(user.Id);

		if (member == null)
		{
			_logger.LogInformation("{Username} already left the server.", user.Username);
		}
		else if (!await TryKickAsync(member))
		{
			_botState.SetWaitingForModerator(user.Id, true);
			await AskModeratorToRemoveAsync(guild, member);
		}

		// Only this member's messages: the questions to other new members stay.
		await _channelService.CleanChannelAsync(channel, [user.Id]);
	}

	/// <summary>
	/// Asks a moderator in the BotNotifications channel to remove a member the bot could not remove itself.
	/// </summary>
	private async Task AskModeratorToRemoveAsync(IDiscordGuild guild, IDiscordMember member)
	{
		if (Guard.ReturnIfNull(guild.GetChannel(_options.ChannelIds.BotNotifications), _logger, "Bot Notifications channel", out IDiscordChannel botNotificationsChannel))
		{
			return;
		}

		await botNotificationsChannel.SendMessageAsync(DiscordAdminMention, MessageStyle.CreateEmbed(MessageSeverity.Warning, $"**{InGameName.Format(member)}** (lid sinds {member.JoinedAt:dd-MM-yyyy}) heeft niet binnen {_options.NewPlayerWaitTimeInDays} dag(en) op de registratievraag geantwoord, maar de bot kon dit lid niet van de server verwijderen (controleer het recht Kick Members en de positie van de rol van de bot). Verwijder dit lid handmatig."));
	}

	/// <summary>
	/// Kicks the member. There is no ban-and-unban fallback: banning follows the same role-position rules as kicking, so it only
	/// helped when Kick Members was missing, and a failed unban would leave the member banned.
	/// </summary>
	/// <returns>Whether the member was removed from the server.</returns>
	private async Task<bool> TryKickAsync(IDiscordMember member)
	{
		try
		{
			await member.RemoveAsync("[New member] No answer");
			_logger.LogInformation("Kicked {Username} for not answering.", member.Username);
			return true;
		}
		catch (Exception ex)
		{
			_logger.LogError(ex, "Could not kick {Username}: check the Kick Members permission and the bot's role position. A moderator is asked to remove them.", member.Username);
			return false;
		}
	}

	private async Task StopRegistrationAsync(IDiscordChannel channel, IDiscordUser user, string reason)
	{
		_logger.LogError("Registration of {Username} stopped after {MaxAttempts} attempts: {Reason}. They keep the Noob role until a moderator helps them.", user.Username, MaxRegistrationAttempts, reason);
		_botState!.SetWaitingForModerator(user.Id, true);
		_botState.SetRegistrationStarted(user.Id, null);
		await channel.SendMessageAsync(user.Mention, MessageStyle.CreateEmbed(MessageSeverity.Warning, "Het is niet gelukt om je WoTB-account te vinden. Een moderator helpt je zo snel mogelijk verder."));
	}
	private async Task<WotbAccountListItem?> SelectAccountAsync(IReadOnlyList<WotbAccountListItem> accounts, IDiscordChannel channel, IDiscordUser user)
	{
		if (accounts.Count == 1)
		{
			return accounts[0];
		}

		StringBuilder sb = new();
		int counter = 0;

		for (int i = 0; i < accounts.Count; i++)
		{
			WotbAccountListItem account = accounts[i];
			WotbAccountInfo? accountInfo = await _accountRepository.GetByIdAsync(account.AccountId);
			WotbAccountClanInfo? clanInfo = null;

			if (accountInfo != null)
			{
				clanInfo = await _clanRepository.GetAccountClanInfoAsync(accountInfo.AccountId);
			}

			string? clanTag = clanInfo?.Clan?.Tag;
			string clan = (!string.IsNullOrEmpty(clanTag) ? $" `{clanTag}`" : string.Empty);
			sb.AppendLine($"{(++counter)}. {accountInfo?.Nickname}{clan}");
		}

		_logger.LogDebug("Asking {Username} to choose one of {Count} matching accounts.", user.Username, counter);

		for (int attempt = 1; attempt <= MaxRegistrationAttempts; attempt++)
		{
			int selected = await _messageService.WaitForReply(channel, user, sb.ToString(), [.. accounts.Select(account => account.Nickname)]);

			if (selected >= 0 && selected < accounts.Count)
			{
				return accounts[selected];
			}

			_logger.LogDebug("{Username} gave no valid choice (attempt {Attempt} of {MaxAttempts}).", user.Username, attempt, MaxRegistrationAttempts);
		}

		await StopRegistrationAsync(channel, user, "no valid account choice");
		return null;
	}

	private async Task ProcessAccountInfoAsync(WotbAccountListItem account, IDiscordMember member)
	{
		string clanTag = string.Empty;
		WotbAccountClanInfo? clanInfo = await _clanRepository.GetAccountClanInfoAsync(account.AccountId);

		if (clanInfo == null)
		{
			_logger.LogDebug("No clan information for WoTB player {PlayerName} ({AccountId}); the nickname of {Username} is set without a clan tag.", account.Nickname, account.AccountId, member.Username);
		}
		else if (clanInfo.ClanId.HasValue && _options.ClanIds.Contains(clanInfo.ClanId.Value))
		{
			// The bot cannot verify that the member owns this WoTB account (anyone can give any player name), so a deputy confirms it
			// before the bot gives the clan role. The bot asks them when the member accepts the rules (see MessageEventHandler).
			_logger.LogInformation("The WoTB player of {Username} is in clan {ClanTag}; the nickname gets no clan tag until a deputy confirms the member.", member.Username, clanInfo.Clan.Tag);
		}
		else if (clanInfo.Clan != null && clanInfo.Clan.Tag != null)
		{
			clanTag = clanInfo.Clan.Tag;
		}

		await _userService.ChangeMemberNickname(member, UserService.FormatNickname(clanTag, account.Nickname));
	}

	private static string GetCommaSeperatedRoleList(IReadOnlyDictionary<ulong, IDiscordRole> serverRoles, IEnumerable<IDiscordRole> memberRoles)
	{
		StringBuilder sbRoles = new();
		bool firstRole = true;

		foreach (IDiscordRole role in memberRoles)
		{
			foreach (var _ in from KeyValuePair<ulong, IDiscordRole> serverRole in serverRoles
							  where serverRole.Key.Equals(role.Id)
							  select new
							  {
							  })
			{
				if (firstRole)
				{
					firstRole = false;
				}
				else
				{
					sbRoles.Append(", ");
				}

				sbRoles.Append(role.Name);
			}
		}

		return sbRoles.ToString();
	}
}
