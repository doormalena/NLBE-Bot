namespace NLBE_Bot.Tests.Commands;

using DSharpPlus.CommandsNext.Attributes;
using NLBE_Bot.Services;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

[TestClass]
public class CommandAliasesTests
{
	[TestMethod]
	public void Aliases_HaveAtLeastTwoCharacters_ForEveryCommand()
	{
		// Arrange.
		List<string> aliases = [.. GetAliases().SelectMany(entry => entry.Value)];

		// Act.
		List<string> tooShort = [.. aliases.Where(alias => alias.Length < 2)];

		// Assert.
		Assert.IsNotEmpty(aliases, "No aliases found in BotCommands.");
		Assert.IsEmpty(tooShort, "Single-letter aliases are easy to trigger by accident: " + string.Join(", ", tooShort));
	}

	[TestMethod]
	[DataRow("ResetHOF")]
	[DataRow("MigrateHOF")]
	[DataRow("UpdateHOF")]
	[DataRow("RestoreHOF")]
	[DataRow("RemovePlayerHOF")]
	[DataRow("RenamePlayerHOF")]
	[DataRow("RemoveReaction")]
	[DataRow("Ignore")]
	public void Aliases_HaveNoShortAlias_ForDestructiveCommands(string command)
	{
		// Arrange.
		Dictionary<string, string[]> aliases = GetAliases();

		// Act.
		string[] commandAliases = aliases.TryGetValue(command, out string[]? found) ? found : [];

		// Assert.
		Assert.IsEmpty(commandAliases.Where(alias => alias.Length <= 3), "Short aliases for " + command + ": " + string.Join(", ", commandAliases));
	}

	private static Dictionary<string, string[]> GetAliases()
	{
		return typeof(BotCommands).GetMethods(BindingFlags.Public | BindingFlags.Instance)
			.Where(method => method.GetCustomAttribute<CommandAttribute>() != null)
			.ToDictionary(method => method.GetCustomAttribute<CommandAttribute>()!.Name!, method => method.GetCustomAttribute<AliasesAttribute>()?.Aliases.ToArray() ?? []);
	}
}
