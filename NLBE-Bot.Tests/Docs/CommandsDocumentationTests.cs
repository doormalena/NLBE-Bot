namespace NLBE_Bot.Tests.Docs;

using DSharpPlus.CommandsNext.Attributes;
using NLBE_Bot.Services;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

[TestClass]
public class CommandsDocumentationTests
{
	[TestMethod]
	public void CommandsDocument_HasASectionForEveryCommand_WhenCommandsAreAddedToBotCommands()
	{
		// Arrange.
		string[] headings = [.. ReadCommandsDocument().Split('\n').Where(line => line.StartsWith('#')).Select(line => line.Trim().ToLowerInvariant())];
		List<string> commandNames = [.. GetCommandNames()];

		// Act.
		List<string> missing = [.. commandNames.Where(name => !headings.Any(heading => heading.Contains("`nlbe " + name.ToLowerInvariant() + "`")))];

		// Assert.
		Assert.IsNotEmpty(commandNames, "No commands found in BotCommands.");
		Assert.IsEmpty(missing, "docs/commands.md has no heading (### `nlbe <name>`) for: " + string.Join(", ", missing));
	}

	[TestMethod]
	public void CommandsDocument_MentionsEveryAlias_WhenAnAliasIsAddedToACommand()
	{
		// Arrange.
		string document = ReadCommandsDocument();
		List<string> aliases = [.. typeof(BotCommands).GetMethods(BindingFlags.Public | BindingFlags.Instance)
			.SelectMany(method => method.GetCustomAttributes<AliasesAttribute>())
			.SelectMany(attribute => attribute.Aliases)];

		// Act.
		List<string> missing = [.. aliases.Where(alias => !document.Contains("`" + alias + "`", StringComparison.OrdinalIgnoreCase))];

		// Assert.
		Assert.IsNotEmpty(aliases, "No aliases found in BotCommands.");
		Assert.IsEmpty(missing, "docs/commands.md does not mention the aliases: " + string.Join(", ", missing));
	}

	private static IEnumerable<string> GetCommandNames()
	{
		return typeof(BotCommands).GetMethods(BindingFlags.Public | BindingFlags.Instance)
			.Select(method => method.GetCustomAttribute<CommandAttribute>())
			.OfType<CommandAttribute>()
			.Select(command => command.Name)
			.OfType<string>();
	}

	private static string ReadCommandsDocument()
	{
		DirectoryInfo? directory = new(AppContext.BaseDirectory);

		while (directory != null && !File.Exists(Path.Combine(directory.FullName, "NLBE-Bot.sln")))
		{
			directory = directory.Parent;
		}

		Assert.IsNotNull(directory, "NLBE-Bot.sln not found above " + AppContext.BaseDirectory);
		return File.ReadAllText(Path.Combine(directory.FullName, "docs", "commands.md"));
	}
}
