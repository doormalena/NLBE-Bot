namespace NLBE_Bot.Services;

using DSharpPlus;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NLBE_Bot.Configuration;
using NLBE_Bot.Interfaces;
using System;
using System.Collections.Generic;
using System.Linq;

/// <summary>
/// Verifies at startup that the bot can do its work in the configured server, so missing channels, roles and
/// permissions show up in the log instead of as failures when a member triggers them. The required permissions
/// follow the "Required Discord Permissions" section of docs/discord-application-setup-guide.md.
/// </summary>
internal class PermissionCheckService(IOptions<BotOptions> options, IOptions<AlertsOptions> alertsOptions, ILogger<PermissionCheckService> logger) : IPermissionCheckService
{
	private const Permissions ShowEmbeds = Permissions.AccessChannels | Permissions.SendMessages | Permissions.EmbedLinks;

	/// <summary>
	/// The name Discord gives a channel the bot is not allowed to see.
	/// </summary>
	private const string HiddenChannelName = "___hidden___";
	private const Permissions GuildPermissions = Permissions.ManageRoles | Permissions.ManageNicknames | Permissions.KickMembers;

	private readonly BotOptions _options = options?.Value ?? throw new ArgumentNullException(nameof(options));
	private readonly AlertsOptions _alertsOptions = alertsOptions?.Value ?? throw new ArgumentNullException(nameof(alertsOptions));
	private readonly ILogger<PermissionCheckService> _logger = logger ?? throw new ArgumentNullException(nameof(logger));

	public int Check(IDiscordGuild guild)
	{
		ArgumentNullException.ThrowIfNull(guild);

		IDiscordMember? bot = guild.CurrentMember;

		if (bot == null)
		{
			_logger.LogError("Permission check skipped: the bot is not a member of guild {GuildId}.", guild.Id);
			return 1;
		}

		int problems = CheckGuildPermissions(bot)
			+ GetRequiredChannelPermissions().Sum(channel => CheckChannel(guild, bot, channel.Setting, channel.Id, channel.Required))
			+ GetConfiguredRoles().Sum(role => CheckRole(guild, bot, role.Setting, role.Id, role.MustBeBelowBot));

		if (problems == 0)
		{
			_logger.LogInformation("Permission check passed: all configured channels and roles exist and the bot has the permissions it needs.");
		}
		else
		{
			_logger.LogError("Permission check found {ProblemCount} problem(s); see the errors above in the log file and the Discord application setup guide.", problems);
		}

		return problems;
	}

	private int CheckGuildPermissions(IDiscordMember bot)
	{
		Permissions missing = GetMissing(bot.Permissions, GuildPermissions);

		if (missing == Permissions.None)
		{
			return 0;
		}

		_logger.LogError("The bot is missing the server permission(s) {MissingPermissions}.", missing);
		return 1;
	}

	private int CheckChannel(IDiscordGuild guild, IDiscordMember bot, string setting, ulong channelId, Permissions required)
	{
		IDiscordChannel? channel = guild.GetChannel(channelId);

		if (channel == null)
		{
			_logger.LogError("Channel {ChannelId} of setting {Setting} does not exist in the server.", channelId, setting);
			return 1;
		}

		Permissions missing = GetMissing(channel.PermissionsFor(bot), required);

		if (missing == Permissions.None)
		{
			return 0;
		}

		if (channel.Name == HiddenChannelName)
		{
			_logger.LogError("The bot cannot see channel {ChannelId} of setting {Setting}, so Discord hides its name. Give the bot's role {MissingPermissions} in that channel.", channelId, setting, missing);
		}
		else
		{
			_logger.LogError("The bot is missing the permission(s) {MissingPermissions} in channel {ChannelName} ({ChannelId}) of setting {Setting}.", missing, channel.Name, channelId, setting);
		}

		return 1;
	}

	private int CheckRole(IDiscordGuild guild, IDiscordMember bot, string setting, ulong roleId, bool mustBeBelowBot)
	{
		IDiscordRole? role = guild.GetRole(roleId);

		if (role == null)
		{
			_logger.LogError("Role {RoleId} of setting {Setting} does not exist in the server.", roleId, setting);
			return 1;
		}

		if (!mustBeBelowBot || role.Position < bot.Hierarchy)
		{
			return 0;
		}

		_logger.LogError("Role {RoleName} ({Setting}) is not below the bot's highest role; the bot can't give or take it, or change the nicknames of its members.", role.Name, setting);
		return 1;
	}

	private static Permissions GetMissing(Permissions actual, Permissions required)
	{
		return actual.HasFlag(Permissions.Administrator) ? Permissions.None : required & ~actual;
	}

	private IEnumerable<(string Setting, ulong Id, Permissions Required)> GetRequiredChannelPermissions()
	{
		ChannelIdsOptions channels = _options.ChannelIds;
		FeaturesOptions features = _options.Features;
		const Permissions replays = ShowEmbeds | Permissions.AddReactions | Permissions.ManageMessages;
		const Permissions polls = ShowEmbeds | Permissions.AddReactions | Permissions.MentionEveryone;
		// Read Message History and Manage Messages are needed to read the answers on a clan role request and to remove the reactions that do not count.
		const Permissions deputies = polls | Permissions.ReadMessageHistory | Permissions.ManageMessages;

		List<(string, ulong, Permissions, bool)> all =
		[
			(nameof(channels.BotNotifications), channels.BotNotifications, ShowEmbeds, true),
			(nameof(channels.General), channels.General, ShowEmbeds, true),
			(nameof(channels.OldMembers), channels.OldMembers, ShowEmbeds, true),
			(nameof(channels.Welcome), channels.Welcome, ShowEmbeds | Permissions.ReadMessageHistory | Permissions.ManageMessages, true),
			(nameof(channels.Rules), channels.Rules, Permissions.AccessChannels | Permissions.ReadMessageHistory | Permissions.ManageMessages, true),
			(nameof(channels.ReplayResults), channels.ReplayResults, replays, true),
			// Read Message History is needed to restore the Hall of Fame from the channel in MigrateHOF.
			(nameof(channels.MasteryReplays), channels.MasteryReplays, replays | Permissions.ReadMessageHistory, true),
			// Manage Messages is needed to delete the messages of a previous bot in MigrateHOF.
			(nameof(channels.HallOfFame), channels.HallOfFame, ShowEmbeds | Permissions.ReadMessageHistory | Permissions.ManageMessages, true),
			// Without Polls the channel is optional; when it is configured, the bot asks the deputies there to confirm new members for their clan role.
			(nameof(channels.Deputies), channels.Deputies, deputies, features.Polls || channels.Deputies != 0),
			(nameof(channels.DeputiesPolls), channels.DeputiesPolls, polls, features.Polls),
			(nameof(channels.TournamentLog), channels.TournamentLog, Permissions.AccessChannels | Permissions.SendMessages | Permissions.ReadMessageHistory, features.Tournaments || features.ReactionTools),
			(nameof(channels.TournamentSignUp), channels.TournamentSignUp, replays | Permissions.ReadMessageHistory | Permissions.MentionEveryone, features.Tournaments),
			(nameof(channels.WeeklyEvent), channels.WeeklyEvent, ShowEmbeds | Permissions.ReadMessageHistory, features.WeeklyEvent),
		];

		IEnumerable<(string, ulong, Permissions)> required = all.Where(channel => channel.Item4).Select(channel => ($"ChannelIds:{channel.Item1}", channel.Item2, channel.Item3));

		// Alerts are posted as embeds. Without a channel of their own they go to the Bot Notifications channel, which is checked above.
		return _alertsOptions.Enabled && _alertsOptions.ChannelId != 0
			? required.Append(("Alerts:ChannelId", _alertsOptions.ChannelId, ShowEmbeds))
			: required;
	}

	private IEnumerable<(string Setting, ulong Id, bool MustBeBelowBot)> GetConfiguredRoles()
	{
		RoleIdsOptions roles = _options.RoleIds;

		List<(string, ulong, bool)> all =
		[
			(nameof(roles.Administrator), roles.Administrator, false),
			(nameof(roles.Deputy), roles.Deputy, false),
			(nameof(roles.DeputyNlbe), roles.DeputyNlbe, false),
			(nameof(roles.DeputyNlbe2), roles.DeputyNlbe2, false),
			(nameof(roles.DiscordAdmin), roles.DiscordAdmin, false),
			(nameof(roles.TournamentDirectors), roles.TournamentDirectors, false),
			// The bot gives and takes these roles, and corrects the nicknames of their members.
			(nameof(roles.Noob), roles.Noob, true),
			(nameof(roles.MustReadRules), roles.MustReadRules, true),
			(nameof(roles.Members), roles.Members, true),
			(nameof(roles.Nlbe), roles.Nlbe, true),
			(nameof(roles.Nlbe2), roles.Nlbe2, true),
		];

		// Optional roles of disabled features are 0.
		return all.Where(role => role.Item2 != 0).Select(role => ($"RoleIds:{role.Item1}", role.Item2, role.Item3));
	}
}
