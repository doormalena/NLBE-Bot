namespace NLBE_Bot.Commands;

using NLBE_Bot.Configuration;
using System;

/// <summary>
/// A server role that can give access to a command; the ID of each role comes from <see cref="RoleIdsOptions"/>.
/// </summary>
internal enum BotRole
{
	Administrator,
	Deputy,
	DeputyNlbe,
	DeputyNlbe2,
	DiscordAdmin,
	Nlbe,
	Nlbe2,
	TournamentDirectors,
}

internal static class BotRoleExtensions
{
	/// <summary>
	/// Gets the configured ID of the role; 0 when an optional role is not configured.
	/// </summary>
	public static ulong GetId(this BotRole role, RoleIdsOptions roleIds)
	{
		return role switch
		{
			BotRole.Administrator => roleIds.Administrator,
			BotRole.Deputy => roleIds.Deputy,
			BotRole.DeputyNlbe => roleIds.DeputyNlbe,
			BotRole.DeputyNlbe2 => roleIds.DeputyNlbe2,
			BotRole.DiscordAdmin => roleIds.DiscordAdmin,
			BotRole.Nlbe => roleIds.Nlbe,
			BotRole.Nlbe2 => roleIds.Nlbe2,
			BotRole.TournamentDirectors => roleIds.TournamentDirectors,
			_ => throw new ArgumentOutOfRangeException(nameof(role), role, "Unknown role."),
		};
	}
}
