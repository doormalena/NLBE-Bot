namespace NLBE_Bot.Tests.Services;

using DSharpPlus;
using Microsoft.Extensions.Logging;
using NLBE_Bot.Commands;
using NLBE_Bot.Helpers;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Models;
using NLBE_Bot.Services;
using NLBE_Bot.Tests.Commands;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using WorldOfTanksBlitzApi.Models;

[TestClass]
public class BotCommandsTests : CommandTestsBase
{
	private BotCommands? _commands;

	[TestInitialize]
	public void Setup()
	{
		ILogger<BotCommands> logger = Substitute.For<ILogger<BotCommands>>();
		_loggerMock = logger;
		_commands = new BotCommands(
			_discordClientMock!,
			logger,
			_options!,
			new BotRuntime(_botStateMock!, _catchUpServiceMock!, new FixedTimeProvider(DateTimeOffset.UnixEpoch)),
			CreateServices()
		);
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
	public async Task HandleHof_ShouldListPlayersByNumberOfPlacesDescending()
	{
		// Arrange.
		SetCommand("hof", NlbeRoleId);
		_hallOfFameServiceMock!.GetTankHofsPerPlayer(_guildMock!).Returns(
		[
			new("one_place", [Hof("one_place", "Tiger", 1000, 7)]),
			new("two" + Constants.UNDERSCORE_REPLACEMENT_CHAR + "places", [Hof("x", "Tiger", 2000, 7), Hof("x", "IS-7", 3000, 10)]),
		]);

		// Act.
		await _commands!.HandleHof(_ctxMock!);

		// Assert.
		await _messageServiceMock!.Received(1).CreateEmbed(_channelMock!, Arg.Is<EmbedOptions>(e =>
			e!.Title == "Hall Of Fame plekken per speler" &&
			e.Description!.StartsWith("```two_places") &&
			e.Description.IndexOf("two_places") < e.Description.IndexOf("one_place") &&
			e.Description.EndsWith("1```")));
		await _messageServiceMock!.Received(1).ConfirmCommandExecuted(_messageMock!);
	}

	[TestMethod]
	public async Task HandleHof_ShouldListPlayersWithEqualCountsByName()
	{
		// Arrange.
		SetCommand("hof", NlbeRoleId);
		_hallOfFameServiceMock!.GetTankHofsPerPlayer(_guildMock!).Returns(
		[
			new("Zed", [Hof("Zed", "Tiger", 1000, 7)]),
			new("Bob", [Hof("Bob", "Tiger", 1000, 7)]),
			new("Anna", [Hof("Anna", "Tiger", 1000, 7)]),
			new("Top", [Hof("Top", "Tiger", 1000, 7), Hof("Top", "IS-7", 3000, 10)]),
		]);

		// Act.
		await _commands!.HandleHof(_ctxMock!);

		// Assert.
		await _messageServiceMock!.Received(1).CreateEmbed(_channelMock!, Arg.Is<EmbedOptions>(e =>
			e!.Description!.IndexOf("Top") < e.Description.IndexOf("Anna") &&
			e.Description.IndexOf("Anna") < e.Description.IndexOf("Bob") &&
			e.Description.IndexOf("Bob") < e.Description.IndexOf("Zed")));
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
	public async Task HandleRemovePlayerFromHOF_FailsWithoutStarting_WhenTheHallOfFameChannelIsMissing()
	{
		// Arrange.
		SetCommand("RemovePlayerHOF", DiscordAdminRoleId);
		_guildMock!.GetChannel(_options!.Value.ChannelIds.HallOfFame).Returns((IDiscordChannel?) null);

		// Act.
		await _commands!.HandleRemovePlayerFromHOF(_ctxMock!, "Tiger");

		// Assert.
		await _messageServiceMock!.DidNotReceive().ConfirmCommandExecuting(Arg.Any<IDiscordMessage>());
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandExecuted(default!);
	}

	[TestMethod]
	public async Task HandleRenamePlayerHOF_FailsWithoutStarting_WhenTheHallOfFameChannelIsMissing()
	{
		// Arrange.
		SetCommand("RenamePlayerHOF", DiscordAdminRoleId);
		_guildMock!.GetChannel(_options!.Value.ChannelIds.HallOfFame).Returns((IDiscordChannel?) null);

		// Act.
		await _commands!.HandleRenamePlayerHOF(_ctxMock!, "Tiger", "Panther");

		// Assert.
		await _messageServiceMock!.DidNotReceive().ConfirmCommandExecuting(Arg.Any<IDiscordMessage>());
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandExecuted(default!);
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
	public async Task HandleHofPlayer_ShouldListPlacesPerTier_WhenPlayerIsFound()
	{
		// Arrange.
		SetCommand("hofplayer", Nlbe2RoleId);
		string storedName = "Some" + Constants.UNDERSCORE_REPLACEMENT_CHAR + "Player";
		TankHof tier10 = Hof(storedName, "IS-7", 3000, 10);
		tier10.Place = 2;
		_hallOfFameServiceMock!.GetTankHofsPerPlayer(_guildMock!).Returns(
		[
			new(storedName, [Hof(storedName, "Tiger", 2000, 7), tier10]),
			new("Other", [Hof("Other", "Tiger", 1000, 7)]),
		]);

		// Act.
		await _commands!.HandleHofPlayer(_ctxMock!, "some_player"); // Case-insensitive, with a regular underscore.

		// Assert.
		await _messageServiceMock!.Received(1).CreateEmbed(_channelMock!, Arg.Is<EmbedOptions>(e =>
			e!.Title == "Hall Of Fame plekken van some_player" &&
			e.Description == string.Empty &&
			e.Fields.Count == 2 &&
			e.Fields[0].Name == "Tier VII" && e.Fields[0].Value.Contains("Tiger") && e.Fields[0].Value.Contains("nr.1") && e.Fields[0].Value.Contains("2000 dmg") &&
			e.Fields[1].Name == "Tier X" && e.Fields[1].Value.Contains("IS-7") && e.Fields[1].Value.Contains("nr.2") && e.Fields[1].Value.Contains("3000 dmg")));
	}

	[TestMethod]
	public async Task HandleHofPlayer_ShouldSayPlayerHasNoPlaces_WhenPlayerIsNotFound()
	{
		// Arrange.
		SetCommand("hofplayer", NlbeRoleId);
		_hallOfFameServiceMock!.GetTankHofsPerPlayer(_guildMock!).Returns([new("Other", [Hof("Other", "Tiger", 1000, 7)])]);

		// Act.
		await _commands!.HandleHofPlayer(_ctxMock!, "Unknown");

		// Assert.
		await _messageServiceMock!.Received(1).CreateEmbed(_channelMock!, Arg.Is<EmbedOptions>(e =>
			e!.Description == "Deze speler heeft nog geen plekken in de Hall Of Fame gehaald." &&
			e.Fields.Count == 0));
		VerifyLogged(LogLevel.Information, "Hall of Fame places not shown: Unknown has no places.");
	}

	[TestMethod]
	[DataRow(3, "**3 Hall Of Fame bericht(en) opnieuw geplaatst!**")]
	[DataRow(0, "**Alle Hall Of Fame berichten zijn al van deze bot.**")]
	public async Task HandleMigrateHof_ReportsTheResult_WhenConfirmed(int reposted, string expectedMessage)
	{
		// Arrange.
		SetCommand("MigrateHOF", DiscordAdminRoleId);
		ArrangeHofMigrationPreview(foreignMessages: 4, restored: 1, uploads: 0);
		ArrangeConfirmation("ja");
		_hallOfFameServiceMock!.MigrateHOFMessages(_guildMock!).Returns(reposted);
		_hallOfFameServiceMock!.RestoreMissingEntries(_guildMock!, false).Returns(new HofRestoreResult());

		// Act.
		await _commands!.HandleMigrateHof(_ctxMock!);

		// Assert.
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", expectedMessage, MessageSeverity.Information);
		await _messageServiceMock!.Received(1).ConfirmCommandExecuted(_messageMock!);
		await _messageServiceMock!.Received(1).ConfirmCommandExecuted(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandFailed(default!);
	}

	[TestMethod]
	public async Task HandleMigrateHof_SaysSomethingWentWrong_WhenTheChannelIsMissing()
	{
		// Arrange.
		SetCommand("MigrateHOF", AdministratorRoleId);
		_hallOfFameServiceMock!.PreviewMigration(_guildMock!).Returns((HofMigrationPreview?) null);

		// Act.
		await _commands!.HandleMigrateHof(_ctxMock!);

		// Assert.
		await _messageServiceMock!.Received(1).SaySomethingWentWrong(_channelMock!, _memberMock!, "TestGuild", "**Hall Of Fame kanaal kon niet gevonden worden!**", MessageSeverity.Warning);
		await _hallOfFameServiceMock!.DidNotReceiveWithAnyArgs().MigrateHOFMessages(default!);
		await _hallOfFameServiceMock!.DidNotReceiveWithAnyArgs().RestoreMissingEntries(default!, default);
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandExecuted(default!);
	}

	[TestMethod]
	public async Task HandleMigrateHof_PostsAPreview_AndRestoresAfterTheMigration_WhenConfirmed()
	{
		// Arrange.
		SetCommand("MigrateHOF", DiscordAdminRoleId);
		ArrangeHofMigrationPreview(foreignMessages: 4, restored: 2, uploads: 5);
		ArrangeConfirmation(" JA ");
		_hallOfFameServiceMock!.MigrateHOFMessages(_guildMock!).Returns(3);
		_hallOfFameServiceMock!.RestoreMissingEntries(_guildMock!, false).Returns(new HofRestoreResult
		{
			Restored = 2,
			AlreadyPresent = 4,
			NotGoodEnough = 1,
			Failed = 0,
			UploadsProcessed = 5,
			UploadsSkipped = 6
		});

		// Act.
		await _commands!.HandleMigrateHof(_ctxMock!);

		// Assert.
		Received.InOrder(() =>
		{
			_hallOfFameServiceMock!.PreviewMigration(_guildMock!);
			_hallOfFameServiceMock!.RestoreMissingEntries(_guildMock!, true);
			_channelMock!.GetNextMessageAsync(_ctxMock!.User, TimeSpan.FromMinutes(5));
			_hallOfFameServiceMock!.MigrateHOFMessages(_guildMock!);
			_hallOfFameServiceMock!.RestoreMissingEntries(_guildMock!, false);
		});
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", Arg.Is<string>(s =>
			s!.Contains("Voorbeeld") && s.Contains("Typ **ja** binnen 5 minuten")), MessageSeverity.Information);
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", Arg.Is<string>(s =>
			s!.Contains("2 toegevoegd, 4 stonden er al in, 1 niet meer goed genoeg") &&
			s.Contains("5 gecontroleerd, 6 overgeslagen") &&
			s.Contains("Mislukt: 0")), MessageSeverity.Information);
	}

	[TestMethod]
	[DataRow("nee", false)]
	[DataRow(null, false)]
	[DataRow("ja", true)]
	public async Task HandleMigrateHof_ChangesNothing_WhenNotConfirmedInTime(string? reply, bool timedOut)
	{
		// Arrange.
		SetCommand("MigrateHOF", DiscordAdminRoleId);
		ArrangeHofMigrationPreview(foreignMessages: 4, restored: 1, uploads: 1);
		ArrangeConfirmation(reply, timedOut);

		// Act.
		await _commands!.HandleMigrateHof(_ctxMock!);

		// Assert.
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", "**Geannuleerd: er is niets aangepast.**", MessageSeverity.Information);
		await _hallOfFameServiceMock!.DidNotReceiveWithAnyArgs().MigrateHOFMessages(default!);
		await _hallOfFameServiceMock!.DidNotReceive().RestoreMissingEntries(_guildMock!, false);
		await _messageServiceMock!.Received(1).ConfirmCommandExecuted(_messageMock!);
		await _messageServiceMock!.Received(1).ConfirmCommandExecuted(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandFailed(default!);
	}

	[TestMethod]
	public async Task HandleMigrateHof_DoesNotAskForConfirmation_WhenThereIsNothingToDo()
	{
		// Arrange.
		SetCommand("MigrateHOF", DiscordAdminRoleId);
		ArrangeHofMigrationPreview(foreignMessages: 0, restored: 0, uploads: 0);

		// Act.
		await _commands!.HandleMigrateHof(_ctxMock!);

		// Assert.
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", Arg.Is<string>(s => s!.Contains("niets te migreren of te herstellen")), MessageSeverity.Information);
		await _channelMock!.DidNotReceiveWithAnyArgs().GetNextMessageAsync(default!, default);
		await _hallOfFameServiceMock!.DidNotReceiveWithAnyArgs().MigrateHOFMessages(default!);
		await _messageServiceMock!.Received(1).ConfirmCommandExecuted(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandFailed(default!);
	}

	[TestMethod]
	[DataRow(true)]
	[DataRow(false)]
	public async Task HandleMigrateHof_SaysSomethingWentWrong_WhenTheRestoreCannotStart(bool inThePreview)
	{
		// Arrange.
		SetCommand("MigrateHOF", DiscordAdminRoleId);
		ArrangeHofMigrationPreview(foreignMessages: 4, restored: 0, uploads: 0);
		ArrangeConfirmation("ja");
		_hallOfFameServiceMock!.MigrateHOFMessages(_guildMock!).Returns(4);
		_hallOfFameServiceMock!.RestoreMissingEntries(_guildMock!, inThePreview).Returns((HofRestoreResult?) null);

		// Act.
		await _commands!.HandleMigrateHof(_ctxMock!);

		// Assert.
		await _messageServiceMock!.Received(1).SaySomethingWentWrong(_channelMock!, _memberMock!, "TestGuild", Arg.Is<string>(s => s!.Contains("niet hersteld worden")), MessageSeverity.Warning);
		await _hallOfFameServiceMock!.Received(inThePreview ? 0 : 1).MigrateHOFMessages(_guildMock!);
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandExecuted(default!);
	}

	[TestMethod]
	public async Task HandleMigrateHof_SaysSomethingWentWrong_WhenTheChannelDisappearsBeforeTheMigration()
	{
		// Arrange.
		SetCommand("MigrateHOF", DiscordAdminRoleId);
		ArrangeHofMigrationPreview(foreignMessages: 4, restored: 0, uploads: 0);
		ArrangeConfirmation("ja");
		_hallOfFameServiceMock!.MigrateHOFMessages(_guildMock!).Returns((int?) null);

		// Act.
		await _commands!.HandleMigrateHof(_ctxMock!);

		// Assert.
		await _messageServiceMock!.Received(1).SaySomethingWentWrong(_channelMock!, _memberMock!, "TestGuild", "**Hall Of Fame kanaal kon niet gevonden worden!**", MessageSeverity.Warning);
		await _hallOfFameServiceMock!.DidNotReceive().RestoreMissingEntries(_guildMock!, false);
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandExecuted(default!);
	}

	[TestMethod]
	public async Task HandleMigrateHof_DoesNotRestore_WhenTheMigrationFails()
	{
		// Arrange.
		SetCommand("MigrateHOF", DiscordAdminRoleId);
		ArrangeHofMigrationPreview(foreignMessages: 4, restored: 0, uploads: 0);
		ArrangeConfirmation("ja");
		_hallOfFameServiceMock!.MigrateHOFMessages(_guildMock!).ThrowsAsync(new InvalidOperationException("boom"));

		// Act.
		Task Act()
		{
			return _commands!.HandleMigrateHof(_ctxMock!);
		}

		// Assert.
		await Assert.ThrowsExactlyAsync<InvalidOperationException>(Act);
		await _hallOfFameServiceMock!.DidNotReceive().RestoreMissingEntries(_guildMock!, false);
	}

	[TestMethod]
	[DataRow(0)]
	[DataRow(1)]
	public async Task HandleUpdateHof_ShowsThePreview_AndUpdatesAfterTheConfirmation(int failed)
	{
		// Arrange.
		MessageSeverity severity = failed == 0 ? MessageSeverity.Information : MessageSeverity.Warning;
		SetCommand("UpdateHOF", DiscordAdminRoleId);
		_hallOfFameServiceMock!.UpdateTanksAndTitles(_guildMock!, true).Returns(new HofUpdateResult { Messages = 2 });
		_hallOfFameServiceMock!.UpdateTanksAndTitles(_guildMock!, false).Returns(new HofUpdateResult { Messages = 2, Failed = failed });
		ArrangeConfirmation("ja");

		// Act.
		await _commands!.HandleUpdateHof(_ctxMock!);

		// Assert.
		Received.InOrder(() =>
		{
			_hallOfFameServiceMock!.UpdateTanksAndTitles(_guildMock!, true);
			_messageServiceMock!.SendMessage(_channelMock!, _memberMock!, "TestGuild", Arg.Is<string>(s => s!.Contains("Voorbeeld van `nlbe updatehof`")), MessageSeverity.Information);
			_channelMock!.GetNextMessageAsync(_ctxMock!.User, TimeSpan.FromMinutes(5));
			_hallOfFameServiceMock!.UpdateTanksAndTitles(_guildMock!, false);
			_messageServiceMock!.SendMessage(_channelMock!, _memberMock!, "TestGuild", Arg.Is<string>(s => s!.Contains("Hall Of Fame bijgewerkt!")), severity);
		});
		await _messageServiceMock!.Received(failed == 0 ? 1 : 0).ConfirmCommandExecuted(_messageMock!);
		await _messageServiceMock!.Received(failed == 0 ? 0 : 1).ConfirmCommandFailed(_messageMock!);
	}

	[TestMethod]
	[DataRow("nee", 2)]
	[DataRow("ja", 0)]
	public async Task HandleUpdateHof_ChangesNothing_WhenNotConfirmedOrNothingToDo(string reply, int messages)
	{
		// Arrange.
		SetCommand("UpdateHOF", DiscordAdminRoleId);
		_hallOfFameServiceMock!.UpdateTanksAndTitles(_guildMock!, true).Returns(new HofUpdateResult { Messages = messages });
		ArrangeConfirmation(reply);

		// Act.
		await _commands!.HandleUpdateHof(_ctxMock!);

		// Assert.
		await _hallOfFameServiceMock!.DidNotReceive().UpdateTanksAndTitles(_guildMock!, false);
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", Arg.Is<string>(s => s!.Contains(messages == 0 ? "niets aan te passen" : "Geannuleerd")), MessageSeverity.Information);
		await _messageServiceMock!.Received(1).ConfirmCommandExecuted(_messageMock!);
	}

	[TestMethod]
	[DataRow(true)]
	[DataRow(false)]
	public async Task HandleUpdateHof_SaysWhatIsWrong_WhenItCannotUpdate(bool inThePreview)
	{
		// Arrange.
		SetCommand("UpdateHOF", DiscordAdminRoleId);
		_hallOfFameServiceMock!.UpdateTanksAndTitles(_guildMock!, true).Returns(new HofUpdateResult { Messages = 1, Problem = inThePreview ? HofUpdateProblem.TanksUnknown : HofUpdateProblem.None });
		_hallOfFameServiceMock!.UpdateTanksAndTitles(_guildMock!, false).Returns(new HofUpdateResult { Problem = HofUpdateProblem.TanksUnknown });
		ArrangeConfirmation("ja");

		// Act.
		await _commands!.HandleUpdateHof(_ctxMock!);

		// Assert.
		await _messageServiceMock!.Received(1).SaySomethingWentWrong(_channelMock!, _memberMock!, "TestGuild", HofUpdateText.Problem(HofUpdateProblem.TanksUnknown), MessageSeverity.Warning);
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
	}

	[TestMethod]
	[DataRow("ja", 2, true)]
	[DataRow("nee", 2, false)]
	[DataRow("ja", 0, false)]
	public async Task HandleRestoreHof_PutsBackThePreviewedBackup_OnlyWhenConfirmed(string reply, int messages, bool restored)
	{
		// Arrange.
		SetCommand("RestoreHOF", DiscordAdminRoleId);
		HofBackup backup = new(DateTimeOffset.UtcNow, "nlbe updatehof", []);
		_hallOfFameServiceMock!.PreviewBackup(_guildMock!, 2).Returns(new HofBackupResult { Backup = backup, Messages = messages });
		_hallOfFameServiceMock!.RestoreBackup(_guildMock!, backup).Returns(new HofBackupResult { Backup = backup, Messages = messages });
		ArrangeConfirmation(reply);

		// Act.
		await _commands!.HandleRestoreHof(_ctxMock!, 2);

		// Assert.
		await _hallOfFameServiceMock!.Received(restored ? 1 : 0).RestoreBackup(_guildMock!, backup);
		await _messageServiceMock!.Received(restored ? 1 : 0).SendMessage(_channelMock!, _memberMock!, "TestGuild", Arg.Is<string>(s => s!.Contains("teruggezet!")), MessageSeverity.Information);
		await _messageServiceMock!.Received(1).ConfirmCommandExecuted(_messageMock!);
	}

	[TestMethod]
	[DataRow(true)]
	[DataRow(false)]
	public async Task HandleRestoreHof_SaysWhatIsWrong_WhenItCannotRestore(bool inThePreview)
	{
		// Arrange.
		SetCommand("RestoreHOF", DiscordAdminRoleId);
		HofBackup backup = new(DateTimeOffset.UtcNow, "nlbe updatehof", []);
		_hallOfFameServiceMock!.PreviewBackup(_guildMock!, 0).Returns(new HofBackupResult { Backup = backup, Messages = 1, Problem = inThePreview ? HofUpdateProblem.NoBackup : HofUpdateProblem.None });
		_hallOfFameServiceMock!.RestoreBackup(_guildMock!, backup).Returns(new HofBackupResult { Problem = HofUpdateProblem.NoBackup });
		ArrangeConfirmation("ja");

		// Act.
		await _commands!.HandleRestoreHof(_ctxMock!);

		// Assert.
		await _messageServiceMock!.Received(1).SaySomethingWentWrong(_channelMock!, _memberMock!, "TestGuild", HofUpdateText.Problem(HofUpdateProblem.NoBackup), MessageSeverity.Warning);
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
	}

	[TestMethod]
	[DataRow("ResetHOF")]
	[DataRow("MigrateHOF")]
	[DataRow("RemovePlayerHOF")]
	[DataRow("RenamePlayerHOF")]
	[DataRow("UpdateHOF")]
	[DataRow("RestoreHOF")]
	public async Task HofCommands_SayNothingWasChanged_WhenTheBackupFails(string command)
	{
		// Arrange.
		SetCommand(command, DiscordAdminRoleId);
		IDiscordChannel hofChannel = SetupHallOfFameChannel();
		HofBackup backup = new(DateTimeOffset.UtcNow, "test", []);
		HofBackupFailedException failure = new();
		ArrangeHofMigrationPreview(foreignMessages: 1, restored: 0, uploads: 0);
		ArrangeConfirmation("ja");
		_hallOfFameServiceMock!.FindTierMessages(hofChannel).Returns([]);
		_hallOfFameServiceMock!.CreateOrCleanHOFMessages(hofChannel).ThrowsAsync(failure);
		_hallOfFameServiceMock!.MigrateHOFMessages(_guildMock!).ThrowsAsync(failure);
		_hallOfFameServiceMock!.RemovePlayer(hofChannel, "Alice").ThrowsAsync(failure);
		_hallOfFameServiceMock!.RenamePlayer(hofChannel, "Alice", "Eve").ThrowsAsync(failure);
		_hallOfFameServiceMock!.UpdateTanksAndTitles(_guildMock!, true).Returns(new HofUpdateResult { Messages = 1 });
		_hallOfFameServiceMock!.UpdateTanksAndTitles(_guildMock!, false).ThrowsAsync(failure);
		_hallOfFameServiceMock!.PreviewBackup(_guildMock!, 0).Returns(new HofBackupResult { Backup = backup, Messages = 1 });
		_hallOfFameServiceMock!.RestoreBackup(_guildMock!, backup).ThrowsAsync(failure);

		// Act.
		await (command switch
		{
			"ResetHOF" => _commands!.HandleResetHof(_ctxMock!),
			"MigrateHOF" => _commands!.HandleMigrateHof(_ctxMock!),
			"RemovePlayerHOF" => _commands!.HandleRemovePlayerFromHOF(_ctxMock!, "Alice"),
			"RenamePlayerHOF" => _commands!.HandleRenamePlayerHOF(_ctxMock!, "Alice", "Eve"),
			"UpdateHOF" => _commands!.HandleUpdateHof(_ctxMock!),
			_ => _commands!.HandleRestoreHof(_ctxMock!)
		});

		// Assert.
		await _messageServiceMock!.Received(1).SaySomethingWentWrong(_channelMock!, _memberMock!, "TestGuild", "**De back-up kon niet gemaakt worden, dus er is niets aangepast.** Zie het log.", MessageSeverity.Error);
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandExecuted(default!);
	}

	private void ArrangeHofMigrationPreview(int foreignMessages, int restored, int uploads)
	{
		_hallOfFameServiceMock!.PreviewMigration(_guildMock!).Returns(new HofMigrationPreview(4, foreignMessages));
		_hallOfFameServiceMock!.RestoreMissingEntries(_guildMock!, true).Returns(new HofRestoreResult { Restored = restored, UploadsProcessed = uploads });
	}

	private void ArrangeConfirmation(string? reply, bool timedOut = false)
	{
		IDiscordMessage? replyMessage = null;

		if (reply != null)
		{
			replyMessage = Substitute.For<IDiscordMessage>();
			replyMessage.Content.Returns(reply);
		}

		IDiscordInteractivityResult<IDiscordMessage> result = Substitute.For<IDiscordInteractivityResult<IDiscordMessage>>();
		result.TimedOut.Returns(timedOut);
		result.Result.Returns(replyMessage);
		_channelMock!.GetNextMessageAsync(Arg.Any<IDiscordUser>(), Arg.Any<TimeSpan>()).Returns(result);
	}

	[TestMethod]
	public async Task HandleResetHof_ShouldCleanTierMessagesAndConfirm()
	{
		// Arrange.
		SetCommand("ResetHOF", AdministratorRoleId);
		IDiscordChannel hofChannel = SetupHallOfFameChannel();
		_hallOfFameServiceMock!.FindTierMessages(hofChannel).Returns([new(8, Substitute.For<IDiscordMessage>())]);
		_hallOfFameServiceMock!.CreateOrCleanHOFMessages(hofChannel).Returns(true);

		ArrangeConfirmation("ja");

		// Act.
		await _commands!.HandleResetHof(_ctxMock!);

		// Assert.
		await _hallOfFameServiceMock!.Received(1).CreateOrCleanHOFMessages(hofChannel);
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", "**De Hall Of Fame is gereset!**", MessageSeverity.Information);
		await _messageServiceMock!.Received(1).ConfirmCommandExecuted(_messageMock!);
		await _messageServiceMock!.Received(1).ConfirmCommandExecuted(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandFailed(default!);
	}

	[TestMethod]
	public async Task HandleResetHof_ShowsPreviewAndDoesNotReset_WhenNotConfirmed()
	{
		// Arrange.
		SetCommand("ResetHOF", AdministratorRoleId);
		IDiscordChannel hofChannel = SetupHallOfFameChannel();
		_hallOfFameServiceMock!.FindTierMessages(hofChannel).Returns([new(8, Substitute.For<IDiscordMessage>())]);
		ArrangeConfirmation("nee");

		// Act.
		await _commands!.HandleResetHof(_ctxMock!);

		// Assert.
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", Arg.Is<string>(s => s!.Contains("nlbe resethof") && s.Contains("1 bestaand(e)") && s.Contains("Typ **ja** binnen 5 minuten")), MessageSeverity.Information);
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", "**Geannuleerd: er is niets aangepast.**", MessageSeverity.Information);
		await _hallOfFameServiceMock!.DidNotReceiveWithAnyArgs().CreateOrCleanHOFMessages(default!);
		await _messageServiceMock!.Received(1).ConfirmCommandExecuted(_messageMock!);
	}

	[TestMethod]
	public async Task HandleResetHof_DoesNotReset_WhenConfirmationTimesOut()
	{
		// Arrange.
		SetCommand("ResetHOF", AdministratorRoleId);
		IDiscordChannel hofChannel = SetupHallOfFameChannel();
		_hallOfFameServiceMock!.FindTierMessages(hofChannel).Returns([]);
		ArrangeConfirmation(null, timedOut: true);

		// Act.
		await _commands!.HandleResetHof(_ctxMock!);

		// Assert.
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", "**Geannuleerd: er is niets aangepast.**", MessageSeverity.Information);
		await _hallOfFameServiceMock!.DidNotReceiveWithAnyArgs().CreateOrCleanHOFMessages(default!);
	}

	[TestMethod]
	public async Task HandleResetHof_ShouldSaySomethingWentWrong_WhenCleaningFails()
	{
		// Arrange.
		SetCommand("ResetHOF", DiscordAdminRoleId);
		IDiscordChannel hofChannel = SetupHallOfFameChannel();
		_hallOfFameServiceMock!.FindTierMessages(hofChannel).Returns([]);
		_hallOfFameServiceMock!.CreateOrCleanHOFMessages(hofChannel).Returns(false);

		ArrangeConfirmation("ja");

		// Act.
		await _commands!.HandleResetHof(_ctxMock!);

		// Assert.
		await _messageServiceMock!.Received(1).SaySomethingWentWrong(_channelMock!, _memberMock!, "TestGuild", "**De Hall Of Fame kon de berichten niet resetten!**", MessageSeverity.Error);
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandExecuted(default!);
	}

	[TestMethod]
	public async Task HandleResetHof_ShouldSaySomethingWentWrong_WhenReadingMessagesFails()
	{
		// Arrange.
		SetCommand("ResetHOF", AdministratorRoleId);
		IDiscordChannel hofChannel = SetupHallOfFameChannel();
		_hallOfFameServiceMock!.FindTierMessages(hofChannel).ThrowsAsync(new InvalidOperationException("boom"));

		ArrangeConfirmation("ja");

		// Act.
		await _commands!.HandleResetHof(_ctxMock!);

		// Assert.
		await _hallOfFameServiceMock!.DidNotReceiveWithAnyArgs().CreateOrCleanHOFMessages(default!);
		await _messageServiceMock!.Received(1).SaySomethingWentWrong(_channelMock!, _memberMock!, "TestGuild", "**De Hall Of Fame kon niet gereset worden door een interne reden!**", MessageSeverity.Error);
		_loggerMock!.Received(1).Log(LogLevel.Error, Arg.Any<EventId>(), Arg.Any<object>(), Arg.Any<InvalidOperationException>(), Arg.Any<Func<object, Exception?, string>>());
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandExecuted(default!);
	}

	[TestMethod]
	public async Task HandleResetHof_ShouldSaySomethingWentWrong_WhenChannelIsMissing()
	{
		// Arrange.
		SetCommand("ResetHOF", AdministratorRoleId);
		_guildMock!.GetChannel(_options!.Value.ChannelIds.HallOfFame).Returns((IDiscordChannel?) null);

		ArrangeConfirmation("ja");

		// Act.
		await _commands!.HandleResetHof(_ctxMock!);

		// Assert.
		await _messageServiceMock!.Received(1).SaySomethingWentWrong(_channelMock!, _memberMock!, "TestGuild", "**Hall Of Fame kanaal kon niet gevonden worden!**", MessageSeverity.Warning);
		await _messageServiceMock!.DidNotReceive().ConfirmCommandExecuting(Arg.Any<IDiscordMessage>());
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandExecuted(default!);
	}

	[TestMethod]
	public async Task HandleRemovePlayerFromHOF_ShouldRemovePlayerFromEveryTierMessage()
	{
		// Arrange.
		SetCommand("RemovePlayerHOF", DeputyRoleId);
		IDiscordChannel hofChannel = SetupHallOfFameChannel();
		string storedName = "bad" + Constants.UNDERSCORE_REPLACEMENT_CHAR + "player";
		_hallOfFameServiceMock!.RemovePlayer(hofChannel, storedName).Returns(new HofPlayerChange([7], []));

		// Act.
		await _commands!.HandleRemovePlayerFromHOF(_ctxMock!, "bad_player");

		// Assert.
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", "**" + storedName + " werd verwijderd uit tier VII**", MessageSeverity.Information);
		await _messageServiceMock!.Received(1).ConfirmCommandExecuted(_messageMock!);
		await _messageServiceMock!.Received(1).ConfirmCommandExecuted(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandFailed(default!);
	}

	[TestMethod]
	public async Task HandleRemovePlayerFromHOF_ShouldSayPlayerNotFound_WhenNameDoesNotOccur()
	{
		// Arrange.
		SetCommand("RemovePlayerHOF", DiscordAdminRoleId);
		IDiscordChannel hofChannel = SetupHallOfFameChannel();
		_hallOfFameServiceMock!.RemovePlayer(hofChannel, "Good").Returns(new HofPlayerChange([], []));

		// Act.
		await _commands!.HandleRemovePlayerFromHOF(_ctxMock!, "Good");

		// Assert.
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", "**Persoon met `Good` als naam komt niet voor in de HOF.**", MessageSeverity.Warning);
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandExecuted(default!);
	}

	[TestMethod]
	public async Task HandleRenamePlayerHOF_ShouldRenamePlayerInEveryTierMessage()
	{
		// Arrange.
		SetCommand("RenamePlayerHOF", DeputyRoleId);
		IDiscordChannel hofChannel = SetupHallOfFameChannel();
		string newName = "new" + Constants.UNDERSCORE_REPLACEMENT_CHAR + "name";
		_hallOfFameServiceMock!.RenamePlayer(hofChannel, "old", newName).Returns(new HofPlayerChange([8, 10], []));

		// Act.
		await _commands!.HandleRenamePlayerHOF(_ctxMock!, "old", "new_name");

		// Assert.
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", "**old werd veranderd naar " + newName + " in tier VIII**", MessageSeverity.Information);
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", "**old werd veranderd naar " + newName + " in tier X**", MessageSeverity.Information);
		await _messageServiceMock!.Received(1).ConfirmCommandExecuted(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandFailed(default!);
	}

	[TestMethod]
	public async Task HandleRenamePlayerHOF_ShouldSayPlayerNotFound_WhenNameDoesNotOccur()
	{
		// Arrange.
		SetCommand("RenamePlayerHOF", DeputyRoleId);
		IDiscordChannel hofChannel = SetupHallOfFameChannel();
		_hallOfFameServiceMock!.RenamePlayer(hofChannel, "missing", "new").Returns(new HofPlayerChange([], []));

		// Act.
		await _commands!.HandleRenamePlayerHOF(_ctxMock!, "missing", "new");

		// Assert.
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", "**Persoon met `missing` als naam komt niet voor in de HOF.**", MessageSeverity.Warning);
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandExecuted(default!);
	}

	[TestMethod]
	public async Task HandleRemovePlayerFromHOF_ShouldReportTheTiersThatFailed()
	{
		// Arrange.
		SetCommand("RemovePlayerHOF", DeputyRoleId);
		IDiscordChannel hofChannel = SetupHallOfFameChannel();
		_hallOfFameServiceMock!.RemovePlayer(hofChannel, "Alice").Returns(new HofPlayerChange([7], [9]));

		// Act.
		await _commands!.HandleRemovePlayerFromHOF(_ctxMock!, "Alice");

		// Assert.
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", "**Alice werd verwijderd uit tier VII**", MessageSeverity.Information);
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", "**Tier IX kon niet (helemaal) aangepast worden, dus Alice kan daar nog in staan.** Zie het log en voer het commando later nog eens uit.", MessageSeverity.Error);
		await AssertOnlyFailureConfirmed();
	}

	[TestMethod]
	public async Task HandleRenamePlayerHOF_ShouldReportTheFailure_WhenNoTierCouldBeChanged()
	{
		// Arrange.
		SetCommand("RenamePlayerHOF", DeputyRoleId);
		IDiscordChannel hofChannel = SetupHallOfFameChannel();
		_hallOfFameServiceMock!.RenamePlayer(hofChannel, "Alice", "Eve").Returns(new HofPlayerChange([], [9]));

		// Act.
		await _commands!.HandleRenamePlayerHOF(_ctxMock!, "Alice", "Eve");

		// Assert.
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", "**Tier IX kon niet (helemaal) aangepast worden, dus Alice kan daar nog in staan.** Zie het log en voer het commando later nog eens uit.", MessageSeverity.Error);
		await _messageServiceMock!.DidNotReceive().SendMessage(_channelMock!, _memberMock!, "TestGuild", Arg.Is<string>(text => text!.Contains("komt niet voor")), Arg.Any<MessageSeverity>());
		await AssertOnlyFailureConfirmed();
	}

	#region Ignore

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

	#endregion

	private IDiscordChannel SetupHallOfFameChannel()
	{
		IDiscordChannel hofChannel = Substitute.For<IDiscordChannel>();
		_guildMock!.GetChannel(_options!.Value.ChannelIds.HallOfFame).Returns(hofChannel);
		return hofChannel;
	}

	private static TankHof Hof(string player, string tank, int damage, int tier)
	{
		return new($"https://replays/{player}/{tank}", player, tank, damage, tier);
	}

	#region Refactored commands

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

	#endregion

	#region Less common paths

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
	public async Task HandleUpdateHof_WarnsAndFails_WhenThereIsNothingToDoButAMessageCouldNotBeRead()
	{
		// Arrange.
		SetCommand("UpdateHOF", DiscordAdminRoleId);
		_hallOfFameServiceMock!.UpdateTanksAndTitles(_guildMock!, true).Returns(new HofUpdateResult { Failed = 1 });

		// Act.
		await _commands!.HandleUpdateHof(_ctxMock!);

		// Assert.
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", Arg.Is<string>(s => s!.Contains("niets aan te passen")), MessageSeverity.Warning);
		await AssertOnlyFailureConfirmed();
	}

	[TestMethod]
	public async Task HandleUpdateHof_ChangesNothing_WhenTheReplyHasNoText()
	{
		// Arrange.
		SetCommand("UpdateHOF", DiscordAdminRoleId);
		_hallOfFameServiceMock!.UpdateTanksAndTitles(_guildMock!, true).Returns(new HofUpdateResult { Messages = 1 });
		ArrangeConfirmation(null);

		// Act.
		await _commands!.HandleUpdateHof(_ctxMock!);

		// Assert.
		await _hallOfFameServiceMock.DidNotReceive().UpdateTanksAndTitles(_guildMock!, false);
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", "**Geannuleerd: er is niets aangepast.**", MessageSeverity.Information);
	}

	[TestMethod]
	public async Task HandleRestoreHof_WarnsAndFails_WhenAMessageCouldNotBeChanged()
	{
		// Arrange.
		SetCommand("RestoreHOF", DiscordAdminRoleId);
		HofBackup backup = new(DateTimeOffset.UtcNow, "nlbe updatehof", []);
		_hallOfFameServiceMock!.PreviewBackup(_guildMock!, 0).Returns(new HofBackupResult { Backup = backup, Messages = 2 });
		_hallOfFameServiceMock.RestoreBackup(_guildMock!, backup).Returns(new HofBackupResult { Backup = backup, Messages = 1, Failed = 1 });
		ArrangeConfirmation("ja");

		// Act.
		await _commands!.HandleRestoreHof(_ctxMock!);

		// Assert.
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", Arg.Is<string>(s => s!.Contains("teruggezet!")), MessageSeverity.Warning);
		await AssertOnlyFailureConfirmed();
	}

	[TestMethod]
	public async Task HandleHofPlayer_AlignsThePlacesAndSeparatesTheTanks_WhenATierHasSeveralTanks()
	{
		// Arrange.
		SetCommand("hofplayer", NlbeRoleId);
		TankHof third = Hof("Player", "Tiger", 1500, 7);
		third.Place = 3;
		_hallOfFameServiceMock!.GetTankHofsPerPlayer(_guildMock!).Returns(
		[
			new("Player", [Hof("Player", "Tiger", 2000, 7), third, Hof("Player", "Long tank name that does not fit", 1000, 7), Hof("Player", "IS-7", 3000, 10)])
		]);
		string expectedTier7 =
			"```Tiger           nr.1       2000 dmg\n" +
			"Tiger           nr.3       1500 dmg\n" +
			"\n" +
			"Long tank name  nr.1       1000 dmg```";
		string expectedTier10 = "```\nIS-7            nr.1       3000 dmg```";

		// Act.
		await _commands!.HandleHofPlayer(_ctxMock!, "Player");

		// Assert.
		await _messageServiceMock!.Received(1).CreateEmbed(_channelMock!, Arg.Is<EmbedOptions>(e => e!.Fields.Select(field => field.Value).SequenceEqual(new[] { expectedTier7, expectedTier10 })));
	}

	#endregion
}
