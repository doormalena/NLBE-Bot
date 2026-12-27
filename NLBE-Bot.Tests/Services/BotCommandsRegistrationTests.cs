namespace NLBE_Bot.Tests.Services;

using DSharpPlus;
using DSharpPlus.CommandsNext;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NLBE_Bot.Configuration;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Models;
using NLBE_Bot.Services;
using NSubstitute;
using WorldOfTanksBlitzApi.Interfaces;

[TestClass]
public class BotCommandsRegistrationTests
{
	private DiscordClient? _client;
	private ServiceProvider? _services;
	private CommandsNextExtensionWrapper? _commands;

	[TestInitialize]
	public void Setup()
	{
		_services = new ServiceCollection()
			.AddSingleton(Substitute.For<IDiscordClient>())
			.AddSingleton(Substitute.For<ILogger<BotCommands>>())
			.AddSingleton(Options.Create(new BotOptions()))
			.AddSingleton(Substitute.For<IClanService>())
			.AddSingleton(Substitute.For<IBlitzstarsService>())
			.AddSingleton(Substitute.For<IDiscordMessageUtils>())
			.AddSingleton(Substitute.For<IBotState>())
			.AddSingleton(Substitute.For<IAccountsRepository>())
			.AddSingleton(Substitute.For<IClansRepository>())
			.AddSingleton(Substitute.For<IVehiclesRepository>())
			.AddSingleton(Substitute.For<IUserService>())
			.AddSingleton(Substitute.For<IMessageService>())
			.AddSingleton(Substitute.For<IMapService>())
			.AddSingleton(Substitute.For<ITournamentService>())
			.AddSingleton(Substitute.For<IHallOfFameService>())
			.AddSingleton(Substitute.For<IWeeklyEventService>())
			.AddSingleton(Substitute.For<ICatchUpService>())
			.AddSingleton(TimeProvider.System)
			.AddSingleton<BotServices>()
			.AddSingleton<BotRuntime>()
			.AddSingleton<WotbLookups>()
			.BuildServiceProvider();

		_client = new(new DiscordConfiguration { Token = "dummy", TokenType = TokenType.Bot }); // Never connects.
		_commands = new(_client.UseCommandsNext(new CommandsNextConfiguration
		{
			StringPrefixes = [Constants.Prefix],
			EnableDefaultHelp = false,
			Services = _services
		}));

		// Registration throws when a command name or alias is used twice.
		_commands.RegisterCommands<BotCommands>();
	}

	[TestCleanup]
	public void Cleanup()
	{
		_client?.Dispose();
		_services?.Dispose();
	}

	[TestMethod]
	[DataRow("toernooi", "Tournament")]
	[DataRow("toernooien", "Tournaments")]
	[DataRow("reageer", "React")]
	[DataRow("verwijderreactie", "RemoveReaction")]
	[DataRow("gebruiker", "User")]
	[DataRow("gebruikerslijst", "UserList")]
	[DataRow("spelerinfo", "PlayerInfo")]
	[DataRow("verwijderspelerhof", "RemovePlayerHOF")]
	[DataRow("hernoemspelerhof", "RenamePlayerHOF")]
	public void RegisterCommands_KeepsDutchNameAsAlias_WhenCommandHasEnglishName(string dutchName, string englishName)
	{
		// Act.
		bool found = _commands!.RegisteredCommands.TryGetValue(dutchName, out IDiscordCommand? command);

		// Assert.
		Assert.IsTrue(found, $"'{dutchName}' should still be registered.");
		Assert.AreEqual(englishName, command!.Name, ignoreCase: true); // CommandsNext stores names in lower case.
	}

	[TestMethod]
	public void UnregisterCommands_RemovesDutchAliases_WhenFeatureCommandsAreDisabled()
	{
		// Act.
		_commands!.UnregisterCommands([.. Bot.ReactionToolCommands, .. Bot.TournamentCommands]);

		// Assert.
		Assert.IsFalse(_commands.RegisteredCommands.ContainsKey("toernooi"));
		Assert.IsFalse(_commands.RegisteredCommands.ContainsKey("toernooien"));
		Assert.IsFalse(_commands.RegisteredCommands.ContainsKey("reageer"));
		Assert.IsFalse(_commands.RegisteredCommands.ContainsKey("verwijderreactie"));
		Assert.IsTrue(_commands.RegisteredCommands.ContainsKey("gebruiker"));
	}
}
