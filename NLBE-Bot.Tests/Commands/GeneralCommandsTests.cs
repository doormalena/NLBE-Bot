namespace NLBE_Bot.Tests.Commands;

using DSharpPlus;
using Microsoft.Extensions.Logging;
using NLBE_Bot.Commands;
using NLBE_Bot.Helpers;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Models;
using NLBE_Bot.Services;
using NSubstitute;
using WorldOfTanksBlitzApi.Models;

[TestClass]
public class GeneralCommandsTests : CommandTestsBase
{
	private GeneralCommands? _commands;

	[TestInitialize]
	public void Setup()
	{
		ILogger<GeneralCommands> logger = Substitute.For<ILogger<GeneralCommands>>();
		_loggerMock = logger;
		_commands = new GeneralCommands(_discordClientMock!, logger, _options!, CreateRuntime(), CreateServices());
	}

	[TestMethod]
	public async Task HandleBonusCode_ShouldSendBonusCodeMessage()
	{
		// Arrange.
		IDiscordCommand commandMock = Substitute.For<IDiscordCommand>();
		commandMock.Name.Returns("Bonuscode");
		_ctxMock!.Command.Returns(commandMock);

		// Act.
		await _commands!.HandleBonusCode(_ctxMock!);

		// Assert.
		await _messageServiceMock!.Received(1).ConfirmCommandExecuting(_messageMock!);
		await _messageServiceMock!.Received(1).SendMessage(
			_channelMock!,
			_memberMock!,
			"TestGuild",
			Arg.Is<string>(s => s!.Contains("https://eu.wargaming.net/shop/redeem/")), MessageSeverity.Information
		);
		await _messageServiceMock!.Received(1).ConfirmCommandExecuted(_messageMock!);
	}

	[TestMethod]
	public async Task HandleMapLoader_ShouldListMaps_WhenInputIsList()
	{
		// Arrange.
		IDiscordCommand commandMock = Substitute.For<IDiscordCommand>();
		commandMock.Name.Returns("Map");
		_ctxMock!.Command.Returns(commandMock);

		Dictionary<string, MapInfo> maps = new()
		{
			{ "Yamato", new MapInfo { Name = "Yamato" } },
			{ "Canyon", new MapInfo { Name = "Canyon" } }
		};
		_mapServiceMock!.GetAllMaps().Returns(maps);

		// Act.
		await _commands!.HandleMapLoader(_ctxMock, "list");

		// Assert.
		await _messageServiceMock!.Received().CreateEmbed(_channelMock!, Arg.Is<EmbedOptions>(e =>
			e!.Title == "Mappen" &&
			e.Description!.Contains("Yamato") &&
			e.Description!.Contains("Canyon")));
	}

	[TestMethod]
	public async Task HandleMapLoader_ShouldListMaps_WhenInputIsEmpty()
	{
		// Arrange.
		IDiscordCommand commandMock = Substitute.For<IDiscordCommand>();
		commandMock.Name.Returns("Map");
		_ctxMock!.Command.Returns(commandMock);

		Dictionary<string, MapInfo> maps = new()
		{
			{ "Canyon", new MapInfo { Name = "Canyon" } }
		};
		_mapServiceMock!.GetAllMaps().Returns(maps);

		// Act.
		await _commands!.HandleMapLoader(_ctxMock);

		// Assert.
		await _messageServiceMock!.Received().CreateEmbed(_channelMock!, Arg.Is<EmbedOptions>(e =>
			e!.Title == "Mappen" &&
			e.Description!.Contains("Canyon")));
	}

	[TestMethod]
	public async Task HandleMapLoader_ShouldReturnMapEmbed_WhenMapExists()
	{
		// Arrange.
		IDiscordCommand commandMock = Substitute.For<IDiscordCommand>();
		commandMock.Name.Returns("Map");
		_ctxMock!.Command.Returns(commandMock);

		Dictionary<string, MapInfo> maps = new()
		{
			{ "Canyon", new MapInfo { Name = "Canyon", ImageUrl = "https://example.com/canyon.png", PageUrl = "https://maps.example/canyon/" } }
		};
		_mapServiceMock!.GetAllMaps().Returns(maps);

		// Act.
		await _commands!.HandleMapLoader(_ctxMock, "Canyon");

		// Assert.
		await _messageServiceMock!.Received().CreateEmbed(_channelMock!, Arg.Is<EmbedOptions>(e =>
			e!.Title == "Canyon" &&
			e.Url == "https://maps.example/canyon/" &&
			e.Description == "[Bekijk de map in 3D op BlitzInfo](https://maps.example/canyon/)" &&
			e.Thumbnail == "https://example.com/canyon.png"));
		await _messageServiceMock!.Received(1).ConfirmCommandExecuted(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandFailed(default!);
	}

	[TestMethod]
	public async Task HandleMapLoader_ShowsThePictureWithoutALink_WhenTheMapHasNoPage()
	{
		// Arrange.
		IDiscordCommand commandMock = Substitute.For<IDiscordCommand>();
		commandMock.Name.Returns("Map");
		_ctxMock!.Command.Returns(commandMock);
		_mapServiceMock!.GetAllMaps().Returns(new Dictionary<string, MapInfo>
		{
			["Canyon"] = new MapInfo { Name = "Canyon", ImageUrl = "https://example.com/canyon.png" }
		});

		// Act.
		await _commands!.HandleMapLoader(_ctxMock, "Canyon");

		// Assert.
		await _messageServiceMock!.Received(1).CreateEmbed(_channelMock!, Arg.Is<EmbedOptions>(e =>
			e!.Url.Length == 0 && e.Description.Length == 0 && e.Thumbnail == "https://example.com/canyon.png"));
	}

	[TestMethod]
	public async Task HandleMapLoader_ShouldReturnNotFoundEmbed_WhenMapDoesNotExist()
	{
		// Arrange.
		IDiscordCommand commandMock = Substitute.For<IDiscordCommand>();
		commandMock.Name.Returns("Map");
		_ctxMock!.Command.Returns(commandMock);

		Dictionary<string, MapInfo> maps = new()
		{
			{ "Yamato", new MapInfo { Name = "Yamato" } }
		};
		_mapServiceMock!.GetAllMaps().Returns(maps);

		// Act.
		await _commands!.HandleMapLoader(_ctxMock!, "UnknownMap");

		// Assert.
		await _messageServiceMock!.Received().CreateEmbed(_channelMock!, Arg.Is<EmbedOptions>(e =>
			e!.Title!.Contains("kon niet gevonden worden") && e.Severity == MessageSeverity.Warning));
		VerifyLogged(LogLevel.Information, "Map UnknownMap not found.");
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandExecuted(default!);
	}

	[TestMethod]
	public async Task HandleMapLoader_ShouldConfirmExecutionLifecycle()
	{
		// Arrange.
		IDiscordCommand commandMock = Substitute.For<IDiscordCommand>();
		commandMock.Name.Returns("Map");
		_ctxMock!.Command.Returns(commandMock);

		_mapServiceMock!.GetAllMaps().Returns([]);

		// Act.
		await _commands!.HandleMapLoader(_ctxMock!, "list");

		// Assert.
		await _messageServiceMock!.Received().ConfirmCommandExecuting(_messageMock!);
		await _messageServiceMock!.Received().ConfirmCommandExecuted(_messageMock!);
	}

	[TestMethod]
	public async Task RunCommandAsync_DoesNotRun_WhenTheCommandHasNoMember()
	{
		// Arrange.
		IDiscordCommand commandMock = Substitute.For<IDiscordCommand>();
		commandMock.Name.Returns("Bonuscode");
		_ctxMock!.Command.Returns(commandMock);
		_ctxMock.Member.Returns((IDiscordMember?) null);

		// Act.
		await _commands!.HandleBonusCode(_ctxMock);

		// Assert.
		VerifyLogged(LogLevel.Warning, "Command Bonuscode not run: it was not sent by a member of the server.");
		await _messageServiceMock!.DidNotReceive().ConfirmCommandExecuting(Arg.Any<IDiscordMessage>());
	}

	[TestMethod]
	public async Task RunCommandAsync_LogsStartAndFinish_WhenCommandRuns()
	{
		// Arrange.
		IDiscordCommand commandMock = Substitute.For<IDiscordCommand>();
		commandMock.Name.Returns("Bonuscode");
		_ctxMock!.Command.Returns(commandMock);
		_memberMock!.Username.Returns("user");
		_messageMock!.Content.Returns("nlbe bonuscode");

		// Act.
		await _commands!.HandleBonusCode(_ctxMock!);

		// Assert.
		_loggerMock!.Received(1).BeginScope(Arg.Is<Dictionary<string, object>>(s => (string) s![LoggingScopes.EventKey] == "Command" && (string) s[LoggingScopes.CommandKey] == "Bonuscode"));
		VerifyLogged(LogLevel.Information, "Command Bonuscode started by user");
		VerifyLogged(LogLevel.Information, "Command Bonuscode finished in");
	}

	[TestMethod]
	public async Task HandleHelp_LogsAndExplains_WhenTheCommandDoesNotExist()
	{
		// Arrange.
		SetCommand("Help");
		ICommandsNextExtension commandsNext = Substitute.For<ICommandsNextExtension>();
		commandsNext.RegisteredCommands.Returns(new Dictionary<string, IDiscordCommand>());
		_ctxMock!.CommandsNext.Returns(commandsNext);

		// Act.
		await _commands!.HandleHelp(_ctxMock!, "unknown");

		// Assert.
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", "**Kan info voor unknown niet vinden omdat deze commando niet bestaat!**", MessageSeverity.Warning);
		VerifyLogged(LogLevel.Information, "Help not shown: command unknown does not exist.");
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandExecuted(default!);
	}

	[TestMethod]
	public async Task HandleHelp_LogsAndExplains_WhenMoreThanOneValueIsGiven()
	{
		// Arrange.
		SetCommand("Help");

		// Act.
		await _commands!.HandleHelp(_ctxMock!, "map", "list");

		// Assert.
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", "**Te veel parameters! Max 1 parameter!**", MessageSeverity.Warning);
		VerifyLogged(LogLevel.Information, "Help not shown: 2 values given, at most 1 allowed.");
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandExecuted(default!);
	}

	[TestMethod]
	public async Task HandleIgnore_StartsIgnoringCommands_WhenNoOptionIsGiven()
	{
		// Arrange.
		SetCommand("ignore", DeputyRoleId);

		// Act.
		await _commands!.HandleIgnore(_ctxMock!);

		// Assert.
		Assert.IsTrue(_botStateMock!.IgnoreCommands);
		Assert.IsFalse(_botStateMock.IgnoreEvents);
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock, "TestGuild", Arg.Is<string>(s => s.Contains("negeert nu de commando's!")), MessageSeverity.Information);
		await _messageServiceMock!.Received(1).ConfirmCommandExecuted(_messageMock!);
	}

	[TestMethod]
	[DataRow("events")]
	[DataRow("Event")]
	public async Task HandleIgnore_TogglesEvents_WhenEventOptionIsGiven(string option)
	{
		// Arrange.
		SetCommand("ignore", DeputyRoleId);

		// Act.
		await _commands!.HandleIgnore(_ctxMock!, option);
		await _commands.HandleIgnore(_ctxMock!, option);

		// Assert.
		Assert.IsFalse(_botStateMock!.IgnoreEvents);
		Assert.IsFalse(_botStateMock.IgnoreCommands);
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock, "TestGuild", Arg.Is<string>(s => s.Contains("negeert nu de events!")), MessageSeverity.Information);
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock, "TestGuild", Arg.Is<string>(s => s.Contains("negeert nu de events niet meer!")), MessageSeverity.Information);
	}

	[TestMethod]
	public async Task HandleIgnore_CatchesUpOnMissedEvents_WhenEventsAreTurnedBackOn()
	{
		// Arrange.
		SetCommand("ignore", DeputyRoleId);
		_botStateMock!.IgnoreEvents = true;

		// Act.
		await _commands!.HandleIgnore(_ctxMock!, "events");

		// Assert.
		Assert.IsFalse(_botStateMock.IgnoreEvents);
		await _catchUpServiceMock!.Received(1).CatchUpAsync(_discordClientMock!, _guildMock!, Arg.Any<DateTimeOffset>());
	}

	[TestMethod]
	public async Task HandleIgnore_DoesNotCatchUp_WhenEventsAreTurnedOff()
	{
		// Arrange.
		SetCommand("ignore", DeputyRoleId);

		// Act.
		await _commands!.HandleIgnore(_ctxMock!, "events");

		// Assert.
		Assert.IsTrue(_botStateMock!.IgnoreEvents);
		await _catchUpServiceMock!.DidNotReceiveWithAnyArgs().CatchUpAsync(default!, default!, default);
	}

	[TestMethod]
	public async Task HandleIgnore_DoesNotCatchUp_WhenCommandsAreTurnedBackOn()
	{
		// Arrange.
		SetCommand("ignore", DeputyRoleId);
		_botStateMock!.IgnoreCommands = true;

		// Act.
		await _commands!.HandleIgnore(_ctxMock!);

		// Assert.
		await _catchUpServiceMock!.DidNotReceiveWithAnyArgs().CatchUpAsync(default!, default!, default);
	}

	[TestMethod]
	public async Task HandleIgnore_StopsIgnoringCommands_WhenCommandsAreIgnored()
	{
		// Arrange.
		SetCommand("Ignore", DeputyRoleId);
		_botStateMock!.IgnoreCommands = true;

		// Act.
		await _commands!.HandleIgnore(_ctxMock!);

		// Assert.
		Assert.IsFalse(_botStateMock.IgnoreCommands);
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock, "TestGuild", Arg.Is<string>(s => s.Contains("negeert nu de commando's niet meer!")), MessageSeverity.Information);
	}

	[TestMethod]
	public async Task HandleHelp_ListsEachAllowedCommandOnce_WhenNoCommandIsGiven()
	{
		// Arrange.
		SetCommand("Help");
		IDiscordCommand map = Substitute.For<IDiscordCommand>();
		map.Name.Returns("Map");
		map.ExecutionChecks.Returns([new RequireConfiguredServerAttribute()]);
		IDiscordCommand teams = Substitute.For<IDiscordCommand>();
		teams.Name.Returns("Teams");
		teams.ExecutionChecks.Returns([new RequireConfiguredServerAttribute(), new RequireBotRolesAttribute(BotRole.Nlbe, BotRole.Nlbe2)]);
		ICommandsNextExtension commandsNext = Substitute.For<ICommandsNextExtension>();
		commandsNext.RegisteredCommands.Returns(new Dictionary<string, IDiscordCommand> { { "map", map }, { "m", map }, { "teams", teams } });
		_ctxMock!.CommandsNext.Returns(commandsNext);

		// Act.
		await _commands!.HandleHelp(_ctxMock!);

		// Assert.
		await _messageServiceMock!.Received(1).CreateEmbed(_channelMock!, Arg.Is<EmbedOptions>(o =>
			o.Title == "Help" &&
			o.Fields.Count == 1 &&
			o.Fields[0].Name == "Commando's" &&
			o.Fields[0].Value == "Map" + Environment.NewLine));
		await _messageServiceMock!.Received(1).ConfirmCommandExecuted(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandFailed(default!);
	}

	[TestMethod]
	public async Task HandleHelp_ShowsArgumentsAliasesDescriptionAndExample_WhenTheCommandExists()
	{
		// Arrange.
		SetCommand("Help");
		IDiscordCommand command = Substitute.For<IDiscordCommand>();
		command.Name.Returns("Tournament");
		command.Overloads.Returns([CreateOverload("type", "optioneel_hoeveelste__start_vanaf_1")]);
		command.Aliases.Returns(["to", "t"]);
		command.Description.Returns("Maakt een toernooi.Bijvoorbeeld:`nlbe toernooi`");
		ICommandsNextExtension commandsNext = Substitute.For<ICommandsNextExtension>();
		commandsNext.RegisteredCommands.Returns(new Dictionary<string, IDiscordCommand> { { "tournament", command } });
		_ctxMock!.CommandsNext.Returns(commandsNext);

		// Act.
		await _commands!.HandleHelp(_ctxMock!, "TOURNAMENT");

		// Assert.
		await _messageServiceMock!.Received(1).CreateEmbed(_channelMock!, Arg.Is<EmbedOptions>(o =>
			o.Title == "Help voor `tournament`" &&
			o.Fields.Count == 5 &&
			o.Fields[0].Name == "Commando" && o.Fields[0].Value == "Tournament" &&
			o.Fields[1].Name == "Argumenten" && o.Fields[1].Value == "(type) [OPTIONEEL hoeveelste] (start vanaf 1)" &&
			o.Fields[2].Name == "Aliassen" && o.Fields[2].Value == "to, t" &&
			o.Fields[3].Name == "Bijvoorbeeld" && o.Fields[3].Value == "`nlbe toernooi`" &&
			o.Fields[4].Name == "Omschrijving" && o.Fields[4].Value == "Maakt een toernooi."));
	}

	[TestMethod]
	public async Task HandleHelp_ShowsOnlyTheCommandName_WhenTheCommandHasNothingElse()
	{
		// Arrange.
		SetCommand("Help");
		IDiscordCommand command = Substitute.For<IDiscordCommand>();
		command.Name.Returns("Ignore");
		command.Overloads.Returns([CreateOverload()]);
		command.Aliases.Returns(["i"]);
		command.Description.Returns("Negeert commando's.");
		ICommandsNextExtension commandsNext = Substitute.For<ICommandsNextExtension>();
		commandsNext.RegisteredCommands.Returns(new Dictionary<string, IDiscordCommand> { { "ignore", command } });
		_ctxMock!.CommandsNext.Returns(commandsNext);

		// Act.
		await _commands!.HandleHelp(_ctxMock!, "ignore");

		// Assert.
		await _messageServiceMock!.Received(1).CreateEmbed(_channelMock!, Arg.Is<EmbedOptions>(o =>
			o.Fields.Count == 3 &&
			o.Fields[1].Name == "Alias" && o.Fields[1].Value == "i" &&
			o.Fields[2].Name == "Omschrijving" && o.Fields[2].Value == "Negeert commando's."));
	}

	private static DSharpPlus.CommandsNext.CommandOverload CreateOverload(params string[] argumentNames)
	{
		DSharpPlus.CommandsNext.CommandOverload overload = (DSharpPlus.CommandsNext.CommandOverload) System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(DSharpPlus.CommandsNext.CommandOverload));
		List<DSharpPlus.CommandsNext.CommandArgument> arguments = [];

		foreach (string name in argumentNames)
		{
			DSharpPlus.CommandsNext.CommandArgument argument = (DSharpPlus.CommandsNext.CommandArgument) System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(DSharpPlus.CommandsNext.CommandArgument));
			typeof(DSharpPlus.CommandsNext.CommandArgument).GetProperty(nameof(DSharpPlus.CommandsNext.CommandArgument.Name))!.SetValue(argument, name);
			arguments.Add(argument);
		}

		typeof(DSharpPlus.CommandsNext.CommandOverload).GetProperty(nameof(DSharpPlus.CommandsNext.CommandOverload.Arguments))!.SetValue(overload, arguments);
		return overload;
	}

	[TestMethod]
	public async Task HandleHelp_NamesOneArgument_WhenTheCommandHasOne()
	{
		// Arrange.
		SetCommand("Help");
		IDiscordCommand command = Substitute.For<IDiscordCommand>();
		command.Name.Returns("Clan");
		command.Overloads.Returns([CreateOverload("clan_naam")]);
		command.Aliases.Returns([]);
		ICommandsNextExtension commandsNext = Substitute.For<ICommandsNextExtension>();
		commandsNext.RegisteredCommands.Returns(new Dictionary<string, IDiscordCommand> { { "clan", command } });
		_ctxMock!.CommandsNext.Returns(commandsNext);

		// Act.
		await _commands!.HandleHelp(_ctxMock!, "clan");

		// Assert.
		await _messageServiceMock!.Received(1).CreateEmbed(_channelMock!, Arg.Is<EmbedOptions>(o => o.Fields[1].Name == "Argument" && o.Fields[1].Value == "(clan naam)"));
	}

	[TestMethod]
	public void Constructor_ThrowsArgumentNullException_WhenAnyDependencyIsNull()
	{
		// Arrange.
		ILogger<GeneralCommands> logger = Substitute.For<ILogger<GeneralCommands>>();
		BotRuntime runtime = CreateRuntime();

		// Act & Assert.
		Assert.ThrowsExactly<ArgumentNullException>(() => new GeneralCommands(null!, logger, _options!, runtime, CreateServices()));
		Assert.ThrowsExactly<ArgumentNullException>(() => new GeneralCommands(_discordClientMock!, null!, _options!, runtime, CreateServices()));
		Assert.ThrowsExactly<ArgumentNullException>(() => new GeneralCommands(_discordClientMock!, logger, null!, runtime, CreateServices()));
		Assert.ThrowsExactly<ArgumentNullException>(() => new GeneralCommands(_discordClientMock!, logger, _options!, null!, CreateServices()));
		Assert.ThrowsExactly<ArgumentNullException>(() => new GeneralCommands(_discordClientMock!, logger, _options!, runtime, null!));
	}

	private BotRuntime CreateRuntime()
	{
		return new(_botStateMock!, _catchUpServiceMock!, new FixedTimeProvider(DateTimeOffset.UnixEpoch));
	}
}
