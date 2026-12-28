namespace NLBE_Bot.Tests.Models;

using DSharpPlus;
using DSharpPlus.CommandsNext;
using DSharpPlus.CommandsNext.Attributes;
using NLBE_Bot.Models;
using System.Diagnostics.CodeAnalysis;

[TestClass]
public class CommandsNextExtensionWrapperTests
{
	[TestMethod]
	public void UnregisterCommands_RemovesCommandsAndAliases_IgnoringCase()
	{
		// Arrange.
		using DiscordClient client = new(new DiscordConfiguration { Token = "dummy", TokenType = TokenType.Bot }); // Never connects.
		CommandsNextExtensionWrapper wrapper = new(client.UseCommandsNext(new CommandsNextConfiguration
		{
			StringPrefixes = ["nlbe "],
			EnableDefaultHelp = false
		}));
		wrapper.RegisterCommands<TestCommands>();

		// Act.
		wrapper.UnregisterCommands("TOURNAMENT", "Weekly", "DoesNotExist");

		// Assert.
		string[] expectedCommands = ["help", "h"];
		CollectionAssert.AreEquivalent(expectedCommands, wrapper.RegisteredCommands.Keys.ToArray());
	}

	[SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "CommandsNext only registers instance methods as commands.")]
	[SuppressMessage("Style", "IDE0060:Remove unused parameter", Justification = "CommandsNext requires the context as the first parameter of a command.")]
	public class TestCommands : BaseCommandModule
	{
		[Command("Tournament")]
		[Aliases("toernooi", "t")]
		public Task Tournament(CommandContext ctx)
		{
			return Task.CompletedTask;
		}

		[Command("Weekly")]
		public Task Weekly(CommandContext ctx)
		{
			return Task.CompletedTask;
		}

		[Command("Help")]
		[Aliases("h")]
		public Task Help(CommandContext ctx)
		{
			return Task.CompletedTask;
		}
	}
}
