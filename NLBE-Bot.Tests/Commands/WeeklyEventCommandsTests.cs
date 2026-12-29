namespace NLBE_Bot.Tests.Commands;

using Microsoft.Extensions.Logging;
using NLBE_Bot.Commands;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Models;
using NLBE_Bot.Services;
using NSubstitute;
using WorldOfTanksBlitzApi.Models;

[TestClass]
public class WeeklyEventCommandsTests : CommandTestsBase
{
	private WeeklyEventCommands? _commands;

	[TestInitialize]
	public void Setup()
	{
		ILogger<WeeklyEventCommands> logger = Substitute.For<ILogger<WeeklyEventCommands>>();
		_loggerMock = logger;
		_commands = new WeeklyEventCommands(logger, _options!, _botStateMock!, CreateServices(), _vehiclesRepositoryMock!);
	}

	[TestMethod]
	public async Task HandleWeekly_FailsWithoutStarting_WhenTheWeeklyEventChannelIsMissing()
	{
		// Arrange.
		SetCommand("Weekly", AdministratorRoleId);
		_guildMock!.GetChannel(_options!.Value.ChannelIds.WeeklyEvent).Returns((IDiscordChannel?) null);

		// Act.
		await _commands!.HandleWeekly(_ctxMock!, "Tiger");

		// Assert.
		await _messageServiceMock!.DidNotReceive().ConfirmCommandExecuting(Arg.Any<IDiscordMessage>());
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandExecuted(default!);
	}

	private void SetupVehicles(Dictionary<string, WotbVehicle>? vehicles)
	{
		_vehiclesRepositoryMock!.GetAllAsync().Returns(vehicles);
	}

	private static Dictionary<string, WotbVehicle> TigerVehicles()
	{
		return new() { { "1", new WotbVehicle { TankId = 1, Name = "Tiger II" } } };
	}

	[TestMethod]
	public async Task HandleWeekly_CreatesEventWithCanonicalTankNameAndClearsPendingWinner_WhenTankIsGiven()
	{
		// Arrange.
		SetCommand("Weekly", AdministratorRoleId);
		IDiscordChannel weeklyEventChannel = SetupChannel(503, (o, id) => o.WeeklyEvent = id);
		SetupVehicles(TigerVehicles());
		_weeklyEventServiceMock!.CreateNewWeeklyEvent("Tiger II", weeklyEventChannel).Returns(true);
		_botStateMock!.WeeklyEventWinner.Returns(new WeeklyEventWinner { UserId = 7 });

		// Act.
		await _commands!.HandleWeekly(_ctxMock!, "tiger", "ii");

		// Assert.
		await _weeklyEventServiceMock!.Received(1).CreateNewWeeklyEvent("Tiger II", weeklyEventChannel);
		_botStateMock!.Received(1).WeeklyEventWinner = null;
		await _memberMock!.DidNotReceiveWithAnyArgs().SendMessageAsync(default!);
		VerifyLogged(LogLevel.Information, "Cleared the pending weekly event winner 7: the event was started by");
		await _weeklyEventServiceMock!.Received(1).AnnounceNewWeeklyEventAsync(_guildMock!, "Tiger II", WeeklyEventChoice.Moderator);
		await _messageServiceMock!.Received(1).ConfirmCommandExecuted(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandFailed(default!);
	}

	[TestMethod]
	public async Task HandleWeekly_DoesNotTouchWinnerState_WhenNoWinnerIsPending()
	{
		// Arrange.
		SetCommand("Weekly", AdministratorRoleId);
		IDiscordChannel weeklyEventChannel = SetupChannel(503, (o, id) => o.WeeklyEvent = id);
		SetupVehicles(TigerVehicles());
		_weeklyEventServiceMock!.CreateNewWeeklyEvent("Tiger II", weeklyEventChannel).Returns(true);
		_botStateMock!.WeeklyEventWinner.Returns((WeeklyEventWinner?) null);

		// Act.
		await _commands!.HandleWeekly(_ctxMock!, "Tiger II");

		// Assert.
		_botStateMock!.DidNotReceive().WeeklyEventWinner = Arg.Any<WeeklyEventWinner?>();
	}

	[TestMethod]
	public async Task HandleWeekly_CreatesEventWithTheNameOfTheTank_WhenAnAliasIsGiven()
	{
		// Arrange.
		SetCommand("Weekly", AdministratorRoleId);
		IDiscordChannel weeklyEventChannel = SetupChannel(503, (o, id) => o.WeeklyEvent = id);
		SetupVehicles(new() { { "16897", new WotbVehicle { TankId = 16897, Name = "Object 140", Aliases = ["Obj. 140"] } } });

		// Act.
		await _commands!.HandleWeekly(_ctxMock!, "obj.", "140");

		// Assert.
		await _weeklyEventServiceMock!.Received(1).CreateNewWeeklyEvent("Object 140", weeklyEventChannel);
	}

	[TestMethod]
	public async Task HandleWeekly_NamesTheTanks_WhenTheNameIsAmbiguous()
	{
		// Arrange.
		SetCommand("Weekly", AdministratorRoleId);
		SetupChannel(503, (o, id) => o.WeeklyEvent = id);
		SetupVehicles(new()
		{
			{ "2145", new WotbVehicle { TankId = 2145, Name = "Type 97 Chi-Ha", Aliases = ["Chi-Ha"] } },
			{ "4401", new WotbVehicle { TankId = 4401, Name = "Type 2597 Chi-Ha", Aliases = ["Chi-Ha"] } }
		});

		// Act.
		await _commands!.HandleWeekly(_ctxMock!, "Chi-Ha");

		// Assert.
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", Arg.Is<string>(s => s.Contains("`Type 97 Chi-Ha`, `Type 2597 Chi-Ha`")), MessageSeverity.Warning);
		await _weeklyEventServiceMock!.DidNotReceiveWithAnyArgs().CreateNewWeeklyEvent(default!, default!);
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
	}

	[TestMethod]
	public async Task HandleWeekly_AnswersUnknownTank_WhenTankDoesNotExist()
	{
		// Arrange.
		SetCommand("Weekly", AdministratorRoleId);
		SetupChannel(503, (o, id) => o.WeeklyEvent = id);
		SetupVehicles(TigerVehicles());

		// Act.
		await _commands!.HandleWeekly(_ctxMock!, "Nonexistent");

		// Assert.
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", Arg.Is<string>(s => s.Contains("Ik ken geen tank met de naam `Nonexistent`")), MessageSeverity.Warning);
		await _weeklyEventServiceMock!.DidNotReceiveWithAnyArgs().CreateNewWeeklyEvent(default!, default!);
		await _messageServiceMock!.DidNotReceive().ConfirmCommandExecuted(_messageMock!);
		VerifyLogged(LogLevel.Information, "Weekly event not started: no tank named Nonexistent.");
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandExecuted(default!);
	}

	[TestMethod]
	public async Task HandleWeekly_AnswersError_WhenVehicleListCannotBeLoaded()
	{
		// Arrange.
		SetCommand("Weekly", AdministratorRoleId);
		SetupChannel(503, (o, id) => o.WeeklyEvent = id);
		SetupVehicles(null);

		// Act.
		await _commands!.HandleWeekly(_ctxMock!, "Tiger II");

		// Assert.
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", Arg.Is<string>(s => s.Contains("lijst met tanks")), MessageSeverity.Error);
		await _weeklyEventServiceMock!.DidNotReceiveWithAnyArgs().CreateNewWeeklyEvent(default!, default!);
		VerifyLogged(LogLevel.Warning, "Weekly event not started: the WoTB vehicle list could not be loaded.");
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandExecuted(default!);
	}

	[TestMethod]
	public async Task HandleWeekly_AnswersAndLogsError_WhenEventCannotBePosted()
	{
		// Arrange.
		SetCommand("Weekly", AdministratorRoleId);
		IDiscordChannel weeklyEventChannel = SetupChannel(503, (o, id) => o.WeeklyEvent = id);
		SetupVehicles(TigerVehicles());
		_weeklyEventServiceMock!.CreateNewWeeklyEvent("Tiger II", weeklyEventChannel).Returns(false);
		_botStateMock!.WeeklyEventWinner.Returns(new WeeklyEventWinner { UserId = 7 });

		// Act.
		await _commands!.HandleWeekly(_ctxMock!, "Tiger II");

		// Assert.
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", Arg.Is<string>(s => s.Contains("kon niet geplaatst worden")), MessageSeverity.Error);
		_botStateMock!.DidNotReceive().WeeklyEventWinner = Arg.Any<WeeklyEventWinner?>();
		await _messageServiceMock!.DidNotReceive().ConfirmCommandExecuted(_messageMock!);
		VerifyLogged(LogLevel.Error, "Weekly event with tank Tiger II could not be posted in the weekly event channel.");
		await _weeklyEventServiceMock!.DidNotReceiveWithAnyArgs().AnnounceNewWeeklyEventAsync(default!, default!, default);
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandExecuted(default!);
	}

	[TestMethod]
	public async Task HandleWeekly_AsksCallerForTankAndMarksThemAsWinner_WhenNoTankIsGiven()
	{
		// Arrange.
		SetCommand("Weekly", AdministratorRoleId);
		SetupChannel(503, (o, id) => o.WeeklyEvent = id);
		_memberMock!.Id.Returns(42UL);
		_memberMock!.DisplayName.Returns("[TAG] Moderator");
		DateTime before = DateTime.UtcNow;

		// Act.
		await _commands!.HandleWeekly(_ctxMock!);

		// Assert.
		await _memberMock!.Received(1).SendMessageAsync(Arg.Is<string>(s => s.StartsWith(@"Hoi \[TAG\] Moderator! Welke tank")));
		_botStateMock!.Received(1).WeeklyEventWinner = Arg.Is<WeeklyEventWinner>(w => w.UserId == 42 && w.AskedByModerator && w.LastEventDate >= before && w.LastEventDate.Kind == DateTimeKind.Utc);
		await _weeklyEventServiceMock!.DidNotReceiveWithAnyArgs().CreateNewWeeklyEvent(default!, default!);
		await _messageServiceMock!.Received(1).ConfirmCommandExecuted(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandFailed(default!);
	}

	[TestMethod]
	public async Task HandleWeekly_AsksCallerAgain_WhenCallerIsThePendingWinner()
	{
		// Arrange.
		SetCommand("Weekly", AdministratorRoleId);
		SetupChannel(503, (o, id) => o.WeeklyEvent = id);
		_memberMock!.Id.Returns(42UL);
		_memberMock!.DisplayName.Returns("[TAG] Moderator");
		_botStateMock!.WeeklyEventWinner.Returns(new WeeklyEventWinner { UserId = 42, LastEventDate = DateTime.UtcNow.AddHours(-1) });

		// Act.
		await _commands!.HandleWeekly(_ctxMock!);

		// Assert.
		await _memberMock!.Received(1).SendMessageAsync(Arg.Is<string>(s => s.StartsWith(@"Hoi \[TAG\] Moderator! Welke tank")));
		_botStateMock!.Received(1).WeeklyEventWinner = Arg.Is<WeeklyEventWinner>(w => w.UserId == 42);
	}

	[TestMethod]
	public async Task HandleWeekly_RefusesAndNamesPendingWinner_WhenAnotherMemberIsChoosing()
	{
		// Arrange.
		SetCommand("Weekly", AdministratorRoleId);
		SetupChannel(503, (o, id) => o.WeeklyEvent = id);
		_memberMock!.Id.Returns(42UL);
		DateTime asked = DateTime.UtcNow.AddHours(-1);
		_botStateMock!.WeeklyEventWinner.Returns(new WeeklyEventWinner { UserId = 7, LastEventDate = asked });
		IDiscordMember chooser = Substitute.For<IDiscordMember>();
		chooser.DisplayName.Returns("[TAG] Winnaar");
		_guildMock!.GetMemberAsync(7).Returns(chooser);
		string deadline = WeeklyEventService.GetChoiceDeadline(asked).ToString("dddd HH:mm", System.Globalization.CultureInfo.GetCultureInfo("nl-NL"));

		// Act.
		await _commands!.HandleWeekly(_ctxMock!);

		// Assert.
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", Arg.Is<string>(s => s.Contains(@"**\[TAG\] Winnaar** is nog bezig") && s.Contains(deadline)), MessageSeverity.Warning);
		await _memberMock!.DidNotReceiveWithAnyArgs().SendMessageAsync(default!);
		_botStateMock!.DidNotReceive().WeeklyEventWinner = Arg.Any<WeeklyEventWinner?>();
		await _messageServiceMock!.DidNotReceive().ConfirmCommandExecuted(_messageMock!);
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandExecuted(default!);
	}

	[TestMethod]
	public async Task HandleWeekly_RefusesWithGenericName_WhenPendingWinnerIsNoLongerOnTheServer()
	{
		// Arrange.
		SetCommand("Weekly", AdministratorRoleId);
		SetupChannel(503, (o, id) => o.WeeklyEvent = id);
		_memberMock!.Id.Returns(42UL);
		_botStateMock!.WeeklyEventWinner.Returns(new WeeklyEventWinner { UserId = 7, LastEventDate = DateTime.UtcNow });
		_guildMock!.GetMemberAsync(7).Returns((IDiscordMember?) null);

		// Act.
		await _commands!.HandleWeekly(_ctxMock!);

		// Assert.
		await _messageServiceMock!.Received(1).SendMessage(_channelMock!, _memberMock!, "TestGuild", Arg.Is<string>(s => s.Contains("**Een ander lid** is nog bezig")), MessageSeverity.Warning);
		await _messageServiceMock!.Received(1).ConfirmCommandFailed(_messageMock!);
		await _messageServiceMock!.DidNotReceiveWithAnyArgs().ConfirmCommandExecuted(default!);
	}

	[TestMethod]
	public void Constructor_ThrowsArgumentNullException_WhenAnyDependencyIsNull()
	{
		// Arrange.
		ILogger<WeeklyEventCommands> logger = Substitute.For<ILogger<WeeklyEventCommands>>();

		// Act & Assert.
		Assert.ThrowsExactly<ArgumentNullException>(() => new WeeklyEventCommands(null!, _options!, _botStateMock!, CreateServices(), _vehiclesRepositoryMock!));
		Assert.ThrowsExactly<ArgumentNullException>(() => new WeeklyEventCommands(logger, null!, _botStateMock!, CreateServices(), _vehiclesRepositoryMock!));
		Assert.ThrowsExactly<ArgumentNullException>(() => new WeeklyEventCommands(logger, _options!, null!, CreateServices(), _vehiclesRepositoryMock!));
		Assert.ThrowsExactly<ArgumentNullException>(() => new WeeklyEventCommands(logger, _options!, _botStateMock!, null!, _vehiclesRepositoryMock!));
		Assert.ThrowsExactly<ArgumentNullException>(() => new WeeklyEventCommands(logger, _options!, _botStateMock!, CreateServices(), null!));
	}
}
