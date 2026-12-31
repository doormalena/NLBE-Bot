namespace NLBE_Bot.Tests.Commands;

using DSharpPlus.CommandsNext.Attributes;
using NLBE_Bot.Commands;
using NLBE_Bot.Configuration;
using NLBE_Bot.Interfaces;
using NSubstitute;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

[TestClass]
public class CommandChecksTests
{
	private const ulong ServerId = 1000UL;

	private static readonly RoleIdsOptions RoleIds = new()
	{
		Administrator = 101,
		Deputy = 102,
		DeputyNlbe = 103,
		DeputyNlbe2 = 104,
		DiscordAdmin = 105,
		Nlbe = 106,
		Nlbe2 = 107,
		TournamentDirectors = 108,
	};

	#region Permissions of the commands

	[TestMethod]
	public void CommandClasses_CheckTheServerAndWhetherCommandsAreIgnored_ForEveryCommand()
	{
		// Arrange.
		string[] expected = [nameof(RequireCommandsEnabledAttribute), nameof(RequireConfiguredServerAttribute)];
		IReadOnlyList<Type> modules = CommandModules.GetAll();

		// Act.
		string[] wrong = [.. modules
			.Where(type => !type.GetCustomAttributes<CheckBaseAttribute>(false).Select(check => check.GetType().Name).Order().SequenceEqual(expected))
			.Select(type => type.Name)];

		// Assert.
		Assert.IsNotEmpty(modules, "No command classes found.");
		Assert.IsEmpty(wrong, "Give each command class [RequireConfiguredServer] and [RequireCommandsEnabled]: " + string.Join(", ", wrong));
	}

	[TestMethod]
	public void EveryCommand_ChoosesWhoMayUseIt_WithExactlyOnePermissionAttribute()
	{
		// Act.
		string[] wrong = [.. CommandModules.GetCommandMethods()
			.Where(method => (method.GetCustomAttribute<RequireBotRolesAttribute>() != null) == (method.GetCustomAttribute<AllowEveryoneAttribute>() != null))
			.Select(method => method.Name)];

		// Assert.
		Assert.IsEmpty(wrong, "Give each command [RequireBotRoles(...)] or [AllowEveryone]: " + string.Join(", ", wrong));
	}

	[TestMethod]
	[DataRow("Help", "")]
	[DataRow("Map", "")]
	[DataRow("User", "")]
	[DataRow("UserList", "")]
	[DataRow("Clan", "")]
	[DataRow("Clanmembers", "")]
	[DataRow("PlayerInfo", "")]
	[DataRow("Bonuscode", "")]
	[DataRow("Tournament", "TournamentDirectors")]
	[DataRow("Tournaments", "TournamentDirectors")]
	[DataRow("Teams", "Nlbe, Nlbe2, DiscordAdmin, Deputy, Administrator, TournamentDirectors")]
	[DataRow("Tagteams", "DiscordAdmin, Administrator, TournamentDirectors")]
	[DataRow("hof", "Nlbe, Nlbe2")]
	[DataRow("hofplayer", "Nlbe, Nlbe2")]
	[DataRow("ResetHOF", "Administrator, DiscordAdmin")]
	[DataRow("MigrateHOF", "Administrator, DiscordAdmin")]
	[DataRow("UpdateHOF", "Administrator, DiscordAdmin")]
	[DataRow("RestoreHOF", "Administrator, DiscordAdmin")]
	[DataRow("HofRules", "Administrator, DiscordAdmin")]
	[DataRow("Weekly", "Administrator, DiscordAdmin")]
	[DataRow("RemovePlayerHOF", "DiscordAdmin, Deputy")]
	[DataRow("RenamePlayerHOF", "DiscordAdmin, Deputy")]
	[DataRow("Deputypoll", "Deputy, DeputyNlbe, DeputyNlbe2, DiscordAdmin")]
	[DataRow("React", "DiscordAdmin, Deputy, Administrator, TournamentDirectors")]
	[DataRow("RemoveReaction", "DiscordAdmin, Deputy, Administrator, TournamentDirectors")]
	[DataRow("Ignore", "DiscordAdmin, Deputy, Administrator, TournamentDirectors")]
	public void Command_IsAllowedForTheExpectedRoles(string command, string roles)
	{
		// Arrange.
		MethodInfo method = CommandModules.GetCommandMethods().Single(method => method.GetCustomAttribute<CommandAttribute>()!.Name == command);

		// Act.
		RequireBotRolesAttribute? check = method.GetCustomAttribute<RequireBotRolesAttribute>();

		// Assert.
		Assert.AreEqual(roles, check != null ? string.Join(", ", check.Roles) : "");
	}

	[TestMethod]
	public void Commands_AreAllCoveredByThePermissionTable()
	{
		// Arrange.
		int rows = typeof(CommandChecksTests).GetMethod(nameof(Command_IsAllowedForTheExpectedRoles))!.GetCustomAttributes<DataRowAttribute>().Count();

		// Act.
		int commands = CommandModules.GetCommandMethods().Count;

		// Assert.
		Assert.AreEqual(commands, rows, "Add the new command to the permission table above.");
	}

	#endregion

	#region RequireConfiguredServer

	[TestMethod]
	[DataRow(ServerId, true)]
	[DataRow(2000UL, false)]
	[DataRow(null, false)]
	public void RequireConfiguredServer_IsAllowed_OnlyInTheConfiguredServer(ulong? guildId, bool expected)
	{
		// Act.
		bool allowed = RequireConfiguredServerAttribute.IsAllowed(guildId, ServerId);

		// Assert.
		Assert.AreEqual(expected, allowed);
	}

	#endregion

	#region RequireCommandsEnabled

	[TestMethod]
	[DataRow(false, "Help", true, DisplayName = "Commands handled")]
	[DataRow(true, "Help", false, DisplayName = "Commands ignored")]
	[DataRow(true, "Ignore", true, DisplayName = "The ignore command itself")]
	[DataRow(true, "ignore", true, DisplayName = "The ignore command, other case")]
	[DataRow(true, null, false, DisplayName = "No command")]
	public void RequireCommandsEnabled_IsAllowed_UnlessCommandsAreIgnored(bool ignoreCommands, string? commandName, bool expected)
	{
		// Act.
		bool allowed = RequireCommandsEnabledAttribute.IsAllowed(ignoreCommands, commandName);

		// Assert.
		Assert.AreEqual(expected, allowed);
	}

	#endregion

	#region RequireBotRoles

	[TestMethod]
	public void RequireBotRoles_IsAllowed_WhenTheMemberHasOneOfTheRoles()
	{
		// Arrange.
		RequireBotRolesAttribute check = new(BotRole.Deputy, BotRole.DiscordAdmin);

		// Act.
		bool allowed = check.IsAllowed(CreateMember(RoleIds.Nlbe, RoleIds.DiscordAdmin), RoleIds);

		// Assert.
		Assert.IsTrue(allowed);
	}

	[TestMethod]
	public void RequireBotRoles_IsNotAllowed_WhenTheMemberHasNoneOfTheRoles()
	{
		// Arrange.
		RequireBotRolesAttribute check = new(BotRole.Deputy, BotRole.DiscordAdmin);

		// Act.
		bool allowed = check.IsAllowed(CreateMember(RoleIds.Nlbe), RoleIds);

		// Assert.
		Assert.IsFalse(allowed);
	}

	[TestMethod]
	public void RequireBotRoles_IsNotAllowed_WhenThereIsNoMember()
	{
		// Arrange.
		RequireBotRolesAttribute check = new(BotRole.Deputy);

		// Act.
		bool allowed = check.IsAllowed(null, RoleIds);

		// Assert.
		Assert.IsFalse(allowed);
	}

	[TestMethod]
	public void RequireBotRoles_IsNotAllowed_WhenTheRoleIsNotConfigured()
	{
		// Arrange.
		RequireBotRolesAttribute check = new(BotRole.DeputyNlbe2);
		RoleIdsOptions roleIds = new()
		{
			DeputyNlbe2 = 0
		};

		// Act.
		bool allowed = check.IsAllowed(CreateMember(0), roleIds);

		// Assert.
		Assert.IsFalse(allowed);
	}

	[TestMethod]
	public void RequireBotRoles_AllowsACommandWithoutRoleCheck_ForEveryMember()
	{
		// Arrange.
		IDiscordCommand command = Substitute.For<IDiscordCommand>();
		command.ExecutionChecks.Returns([new RequireConfiguredServerAttribute(), new RequireCommandsEnabledAttribute()]);

		// Act.
		bool allowed = RequireBotRolesAttribute.IsAllowed(CreateMember(), command, RoleIds);

		// Assert.
		Assert.IsTrue(allowed);
	}

	[TestMethod]
	[DataRow(102UL, true)]
	[DataRow(106UL, false)]
	public void RequireBotRoles_AllowsACommand_OnlyForTheRolesOfItsCheck(ulong roleId, bool expected)
	{
		// Arrange.
		IDiscordCommand command = Substitute.For<IDiscordCommand>();
		command.ExecutionChecks.Returns([new RequireConfiguredServerAttribute(), new RequireBotRolesAttribute(BotRole.Deputy)]);

		// Act.
		bool allowed = RequireBotRolesAttribute.IsAllowed(CreateMember(roleId), command, RoleIds);

		// Assert.
		Assert.AreEqual(expected, allowed);
	}

	#endregion

	#region BotRole

	[TestMethod]
	[DataRow("Administrator", 101UL)]
	[DataRow("Deputy", 102UL)]
	[DataRow("DeputyNlbe", 103UL)]
	[DataRow("DeputyNlbe2", 104UL)]
	[DataRow("DiscordAdmin", 105UL)]
	[DataRow("Nlbe", 106UL)]
	[DataRow("Nlbe2", 107UL)]
	[DataRow("TournamentDirectors", 108UL)]
	public void GetId_ReturnsTheConfiguredId_ForEachRole(string role, ulong expected)
	{
		// Act.
		ulong id = Enum.Parse<BotRole>(role).GetId(RoleIds);

		// Assert.
		Assert.AreEqual(expected, id);
	}

	[TestMethod]
	public void GetId_Throws_WhenTheRoleIsUnknown()
	{
		// Act.
		ArgumentOutOfRangeException exception = Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => ((BotRole) 99).GetId(RoleIds));

		// Assert.
		Assert.AreEqual("role", exception.ParamName);
	}

	#endregion

	private static IDiscordMember CreateMember(params ulong[] roleIds)
	{
		List<IDiscordRole> roles = [];

		foreach (ulong roleId in roleIds)
		{
			IDiscordRole role = Substitute.For<IDiscordRole>();
			role.Id.Returns(roleId);
			roles.Add(role);
		}

		IDiscordMember member = Substitute.For<IDiscordMember>();
		member.Roles.Returns(roles);
		return member;
	}
}
