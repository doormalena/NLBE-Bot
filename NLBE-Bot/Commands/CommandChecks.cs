namespace NLBE_Bot.Commands;

using DSharpPlus.CommandsNext;
using DSharpPlus.CommandsNext.Attributes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NLBE_Bot.Configuration;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Models;
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading.Tasks;

// CommandsNext runs these checks before a command, and reports the ones that failed to CommandEventHandler as a
// ChecksFailedException. The checks on the class apply to every command in it.

/// <summary>
/// Allows a command only in the configured server (<see cref="BotOptions.ServerId"/>).
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
internal sealed class RequireConfiguredServerAttribute : CheckBaseAttribute
{
	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	public override Task<bool> ExecuteCheckAsync(CommandContext ctx, bool help)
	{
		BotOptions options = ctx.Services.GetRequiredService<IOptions<BotOptions>>().Value;
		return Task.FromResult(IsAllowed(ctx.Guild?.Id, options.ServerId));
	}

	internal static bool IsAllowed(ulong? guildId, ulong serverId)
	{
		return guildId == serverId;
	}
}

/// <summary>
/// Allows a command only while commands are not ignored (<see cref="IBotState.IgnoreCommands"/>). The ignore command
/// itself stays allowed, or ignoring commands (which is saved in the bot state) could never be undone.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
internal sealed class RequireCommandsEnabledAttribute : CheckBaseAttribute
{
	internal const string IgnoreCommandName = "Ignore";

	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	public override Task<bool> ExecuteCheckAsync(CommandContext ctx, bool help)
	{
		IBotState botState = ctx.Services.GetRequiredService<IBotState>();
		return Task.FromResult(IsAllowed(botState.IgnoreCommands, ctx.Command?.Name));
	}

	internal static bool IsAllowed(bool ignoreCommands, string? commandName)
	{
		return !ignoreCommands || string.Equals(commandName, IgnoreCommandName, StringComparison.OrdinalIgnoreCase);
	}
}

/// <summary>
/// Allows a command only for a member with at least one of the given roles. A role that is not configured (0) never matches.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
internal sealed class RequireBotRolesAttribute(params BotRole[] roles) : CheckBaseAttribute
{
	public IReadOnlyList<BotRole> Roles { get; } = roles;

	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	public override Task<bool> ExecuteCheckAsync(CommandContext ctx, bool help)
	{
		BotOptions options = ctx.Services.GetRequiredService<IOptions<BotOptions>>().Value;
		IDiscordMember? member = ctx.Member != null ? new DiscordMemberWrapper(ctx.Member) : null;
		return Task.FromResult(IsAllowed(member, options.RoleIds));
	}

	internal bool IsAllowed([NotNullWhen(true)] IDiscordMember? member, RoleIdsOptions roleIds)
	{
		if (member == null)
		{
			return false;
		}

		ulong[] allowedIds = [.. Roles.Select(role => role.GetId(roleIds)).Where(id => id != 0)];
		return member.Roles.Any(role => allowedIds.Contains(role.Id));
	}

	/// <summary>
	/// Whether the member passes the role checks of the command; a command without one is allowed for everyone.
	/// </summary>
	internal static bool IsAllowed(IDiscordMember member, IDiscordCommand command, RoleIdsOptions roleIds)
	{
		return command.ExecutionChecks.OfType<RequireBotRolesAttribute>().All(check => check.IsAllowed(member, roleIds));
	}
}

/// <summary>
/// Marks a command that every member may use. It checks nothing: it makes the choice explicit, so that a command
/// without <see cref="RequireBotRolesAttribute"/> is never open by accident (a test checks every command has one of both).
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
internal sealed class AllowEveryoneAttribute : Attribute;
