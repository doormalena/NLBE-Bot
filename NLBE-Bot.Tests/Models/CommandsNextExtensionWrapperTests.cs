namespace NLBE_Bot.Tests.Models;

using DSharpPlus;
using DSharpPlus.CommandsNext;
using DSharpPlus.CommandsNext.Attributes;
using NLBE_Bot.Models;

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
		CollectionAssert.AreEquivalent(new[] { "help", "h" }, wrapper.RegisteredCommands.Keys.ToArray());
	}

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
