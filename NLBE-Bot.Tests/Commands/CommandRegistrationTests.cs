namespace NLBE_Bot.Tests.Commands;

using DSharpPlus;
using DSharpPlus.CommandsNext;
using DSharpPlus.CommandsNext.Attributes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NLBE_Bot.Commands;
using NLBE_Bot.Configuration;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Models;
using NLBE_Bot.Services;
using NSubstitute;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

/// <summary>
/// Starts the bot with the real CommandsNext and the real services, without a connection to Discord, and looks at the commands it
/// registers. The tests name no command class, so they stay the same when a command moves to another class.
/// </summary>
[TestClass]
public class CommandRegistrationTests
{
	private const string SnapshotFile = "RegisteredCommands.txt";

	private static readonly string[] AlwaysRegistered =
	[
		"bonuscode", "clan", "clanmembers", "help", "hof", "hofplayer", "hofrules", "ignore", "map", "migratehof", "playerinfo",
		"removeplayerhof", "renameplayerhof", "resethof", "restorehof", "updatehof", "user", "userlist"
	];

	private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

	public TestContext TestContext { get; set; } = null!;

	private readonly ILogger<Bot> _loggerMock = Substitute.For<ILogger<Bot>>();
	private DiscordClient? _client;
	private IHost? _host;

	[TestCleanup]
	public void Cleanup()
	{
		_client?.Dispose();
		_host?.Dispose();
	}

	[TestMethod]
	public async Task RegisteredCommands_AreTheSameAsInTheSnapshot_WhenAllFeaturesAreEnabled()
	{
		// Arrange.
		string expected = (await File.ReadAllTextAsync(FindSnapshot(), TestContext.CancellationToken)).ReplaceLineEndings("\n");

		// Act.
		IReadOnlyDictionary<string, IDiscordCommand> commands = await StartBotAsync(AllFeatures());

		// Assert.
		string actual = Describe(commands);
		string actualFile = Path.Combine(AppContext.BaseDirectory, SnapshotFile);
		await File.WriteAllTextAsync(actualFile, actual, TestContext.CancellationToken);
		Assert.AreEqual(expected, actual, "What members can type or see in the help changed. Is that intended? Then replace " + SnapshotFile + " by " + actualFile);
	}

	[TestMethod]
	public async Task RegisteredCommands_KeepTheirOrder_BecauseTheHelpListsThemInThatOrder()
	{
		// Arrange.
		string[] expected =
		[
			"bonuscode", "map", "help", "ignore",
			"resethof", "migratehof", "updatehof", "restorehof", "hofrules",
			"removeplayerhof", "renameplayerhof", "hof", "hofplayer",
			"user", "userlist", "playerinfo", "clan", "clanmembers",
			"deputypoll", "react", "removereaction", "tournament", "tournaments", "tagteams", "teams", "weekly"
		];

		// Act.
		IReadOnlyDictionary<string, IDiscordCommand> commands = await StartBotAsync(AllFeatures());

		// Assert.
		CollectionAssert.AreEqual(expected, commands.Values.Select(command => command.Name).Distinct().ToArray());
	}

	[TestMethod]
	public async Task RegisteredCommands_HaveEveryCommandOfEveryCommandClass_WhenAllFeaturesAreEnabled()
	{
		// Arrange.
		string[] expected = [.. CommandModules.GetCommandMethods().Select(method => method.GetCustomAttribute<CommandAttribute>()!.Name!.ToLowerInvariant())];

		// Act.
		IReadOnlyDictionary<string, IDiscordCommand> commands = await StartBotAsync(AllFeatures());

		// Assert.
		CollectionAssert.AreEquivalent(expected, commands.Values.Select(command => command.Name).Distinct().ToArray());
	}

	[TestMethod]
	[DataRow(false, false, false, false, "", "Deputypoll, React, RemoveReaction, Tournament, Tournaments, Tagteams, Teams, Weekly", DisplayName = "No features")]
	[DataRow(true, false, false, false, "deputypoll dp", "React, RemoveReaction, Tournament, Tournaments, Tagteams, Teams, Weekly", DisplayName = "Polls")]
	[DataRow(false, true, false, false, "react reageer removereaction verwijderreactie", "Deputypoll, Tournament, Tournaments, Tagteams, Teams, Weekly", DisplayName = "Reaction tools")]
	[DataRow(false, false, true, false, "tournament toernooi tournaments toernooien tagteams teams", "Deputypoll, React, RemoveReaction, Weekly", DisplayName = "Tournaments")]
	[DataRow(false, false, false, true, "weekly", "Deputypoll, React, RemoveReaction, Tournament, Tournaments, Tagteams, Teams", DisplayName = "Weekly event")]
	public async Task RegisteredCommands_HaveOnlyTheCommandsOfTheEnabledFeatures(bool polls, bool reactionTools, bool tournaments, bool weeklyEvent, string featureNames, string loggedAsDisabled)
	{
		// Arrange.
		FeaturesOptions features = new()
		{
			Polls = polls,
			ReactionTools = reactionTools,
			Tournaments = tournaments,
			WeeklyEvent = weeklyEvent
		};
		string[] optionalNames = featureNames.Split(' ', StringSplitOptions.RemoveEmptyEntries);

		// Act.
		IReadOnlyDictionary<string, IDiscordCommand> commands = await StartBotAsync(features);

		// Assert.
		string[] registered = [.. commands.Where(command => !AlwaysRegistered.Contains(command.Value.Name)).Select(command => command.Key)];
		CollectionAssert.AreEquivalent(optionalNames, registered);
		CollectionAssert.IsSubsetOf(AlwaysRegistered, commands.Keys.ToArray());
		_loggerMock.Received(1).Log(LogLevel.Information, Arg.Any<EventId>(), Arg.Is<object>(v => v!.ToString() == "Disabled commands: " + loggedAsDisabled + "."), null, Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	[DataRow("hofrules **Regels**\n\n• Post in <#5>  \n• \"Twee\"", "**Regels**\n\n• Post in <#5>  \n• \"Twee\"")]
	[DataRow("hofregels\n**Regels**", "\n**Regels**")]
	public async Task HofRules_GetsTheTextAsItWasTyped(string message, string expectedArguments)
	{
		// Arrange.
		await StartBotAsync(AllFeatures());

		// Act.
		Command? command = _client!.GetCommandsNext().FindCommand(message, out string? rawArguments);

		// Assert.
		CommandArgument argument = command!.Overloads.Single().Arguments.Single();
		Assert.AreEqual(expectedArguments.Trim(), rawArguments?.Trim());
		Assert.IsTrue(argument.IsCatchAll, "The text is split into words.");
		Assert.AreEqual(typeof(string), argument.Type, "The text is split into words.");
	}

	private static FeaturesOptions AllFeatures()
	{
		return new()
		{
			Polls = true,
			ReactionTools = true,
			Tournaments = true,
			WeeklyEvent = true
		};
	}

	private async Task<IReadOnlyDictionary<string, IDiscordCommand>> StartBotAsync(FeaturesOptions features)
	{
		IOptions<BotOptions> options = Options.Create(new BotOptions
		{
			DiscordToken = "dummy-token",
			Features = features,
			WotbApi = new() { ApplicationId = "dummy-appid", BaseUri = "https://apitest.something.test" },
			WotInspectorApi = new() { BaseUri = "https://api.wotinspector.test" },
			BlitzKitApi = new() { BaseUri = "https://api.blitzkit.test" },
			MapImages = new() { BaseUri = "https://raw.githubusercontent.test/maps" }
		});
		// Only the services of the host are used, for the command classes; the host itself is not started.
		_host = Program.CreateHostBuilder([]).ConfigureServices(services =>
		{
			services.AddSingleton(options);
			services.AddSingleton(Substitute.For<IBotState>());
		}).Build();
		_client = new(new DiscordConfiguration { Token = "dummy", TokenType = TokenType.Bot }); // Never connects.

		CommandsNextExtensionWrapper? commands = null;
		IDiscordClient discordClient = Substitute.For<IDiscordClient>();
		discordClient.UseCommandsNext(Arg.Any<CommandsNextConfiguration>()).Returns(call => commands = new(_client.UseCommandsNext(call.Arg<CommandsNextConfiguration>())));
		using Bot bot = new(discordClient, Substitute.For<IBotEventHandlers>(), _loggerMock, Substitute.For<IPublicIpAddress>(), _host.Services, Substitute.For<IBotState>(), options);
		bot.StartedSignal = new TaskCompletionSource<bool>();

		await bot.StartAsync(CancellationToken.None);
		await bot.StartedSignal.Task.WaitAsync(Timeout, TestContext.CancellationToken);
		await bot.StopAsync(CancellationToken.None).WaitAsync(Timeout, TestContext.CancellationToken); // Waits until the bot has registered the commands and stopped.

		Assert.IsNotNull(commands, "The bot registered no commands.");
		return commands.RegisteredCommands;
	}

	private static string Describe(IReadOnlyDictionary<string, IDiscordCommand> commands)
	{
		StringBuilder sb = new();

		foreach (IGrouping<string, KeyValuePair<string, IDiscordCommand>> registrations in commands.GroupBy(command => command.Value.Name).OrderBy(group => group.Key, StringComparer.Ordinal))
		{
			IDiscordCommand command = registrations.First().Value;
			sb.Append(command.Name).Append('\n');
			sb.Append("  registered as: ").AppendJoin(", ", registrations.Select(registration => registration.Key).Order(StringComparer.Ordinal)).Append('\n');
			sb.Append("  aliases: ").AppendJoin(", ", command.Aliases).Append('\n');

			foreach (CommandOverload overload in command.Overloads)
			{
				sb.Append("  arguments: ").AppendJoin("; ", overload.Arguments.Select(Describe)).Append('\n');
			}

			sb.Append("  checks: ").AppendJoin(", ", command.ExecutionChecks.Select(Describe).Order(StringComparer.Ordinal)).Append('\n');
			sb.Append("  description: ").Append(command.Description?.Replace("\n", "\\n")).Append("\n\n");
		}

		return sb.ToString().Replace(" \n", "\n").TrimEnd() + "\n";
	}

	private static string Describe(CommandArgument argument)
	{
		string optional = argument.IsOptional ? " = " + (argument.DefaultValue ?? "null") : string.Empty;
		return argument.Type.Name + (argument.IsCatchAll ? "... " : " ") + argument.Name + optional;
	}

	private static string Describe(CheckBaseAttribute check)
	{
		string name = check.GetType().Name.Replace("Attribute", string.Empty);
		return check is RequireBotRolesAttribute roles ? name + "(" + string.Join(", ", roles.Roles) + ")" : name;
	}

	private static string FindSnapshot()
	{
		DirectoryInfo? directory = new(AppContext.BaseDirectory);

		while (directory != null && !File.Exists(Path.Combine(directory.FullName, "NLBE-Bot.sln")))
		{
			directory = directory.Parent;
		}

		Assert.IsNotNull(directory, "NLBE-Bot.sln not found above " + AppContext.BaseDirectory);
		return Path.Combine(directory.FullName, "NLBE-Bot.Tests", "Commands", SnapshotFile);
	}
}
