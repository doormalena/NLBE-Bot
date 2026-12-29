namespace NLBE_Bot.Commands;

using DSharpPlus.CommandsNext;
using DSharpPlus.CommandsNext.Attributes;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NLBE_Bot.Configuration;
using NLBE_Bot.Helpers;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Models;
using NLBE_Bot.Services;
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using WorldOfTanksBlitzApi.Interfaces;
using WorldOfTanksBlitzApi.Models;

/// <summary>
/// The command of the weekly event, registered when <see cref="FeaturesOptions.WeeklyEvent"/> is on.
/// </summary>
[RequireConfiguredServer]
[RequireCommandsEnabled]
internal class WeeklyEventCommands(ILogger<WeeklyEventCommands> logger,
								   IOptions<BotOptions> options,
								   IBotState botState,
								   BotServices services,
								   IVehiclesRepository vehiclesRepository) : BotCommandModule(logger, services.Messages)
{
	private readonly ILogger<WeeklyEventCommands> _logger = logger ?? throw new ArgumentNullException(nameof(logger));
	private readonly BotOptions _options = options?.Value ?? throw new ArgumentNullException(nameof(options));
	private readonly IBotState _botState = botState ?? throw new ArgumentNullException(nameof(botState));
	private readonly IVehiclesRepository _vehiclesRepository = vehiclesRepository ?? throw new ArgumentNullException(nameof(vehiclesRepository));
	private readonly IMessageService _messageService = services?.Messages ?? throw new ArgumentNullException(nameof(services));
	private readonly IWeeklyEventService _weeklyEventHandler = services.WeeklyEvents;

	[Command("Weekly")]
	[RequireBotRoles(BotRole.Administrator, BotRole.DiscordAdmin)]
	[Description("Start het proces van het instellen van de tank voor het wekelijkse event.")]
	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	public Task Weekly(CommandContext ctx, params string[] optioneel_tank)
	{
		return HandleWeekly(new CommandContextWrapper(ctx), optioneel_tank);
	}

	internal async Task HandleWeekly(IDiscordCommandContext ctx, params string[] options)
	{
		await RunCommandAsync(ctx, async caller =>
		{
			if (Guard.ReturnIfNull(ctx.Guild.GetChannel(_options.ChannelIds.WeeklyEvent), _logger, "Weekly Event channel", out IDiscordChannel weeklyEventChannel))
			{
				await _messageService.ConfirmCommandFailed(ctx.Message);
				return;
			}

			await _messageService.ConfirmCommandExecuting(ctx.Message);

			bool done = options.Length > 0
				? await StartWeeklyEventWithTank(ctx, caller, weeklyEventChannel, string.Join(' ', options))
				: await AskForWeeklyEventTank(ctx, caller);

			await ConfirmOutcome(ctx, done);
		});
	}

	private async Task<bool> StartWeeklyEventWithTank(IDiscordCommandContext ctx, IDiscordMember caller, IDiscordChannel weeklyEventChannel, string tankName)
	{
		Dictionary<string, WotbVehicle>? allVehicles = await _vehiclesRepository.GetAllAsync();

		if (allVehicles == null)
		{
			_logger.LogWarning("Weekly event not started: the WoTB vehicle list could not be loaded.");
			await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "Oeps, ik kan de lijst met tanks nu niet ophalen. Probeer het over een paar minuten nog eens!", MessageSeverity.Error);
			return false;
		}

		IReadOnlyList<WotbVehicle> matches = TankNames.Match(allVehicles.Values, tankName);

		if (matches.Count > 1)
		{
			string names = string.Join(", ", matches.Select(match => "`" + match.Name + "`"));
			_logger.LogInformation("Weekly event not started: {Count} tanks are named {TankName}.", matches.Count, tankName);
			await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "Er zijn meer tanks met de naam `" + tankName + "`: " + names + ". Gebruik de volledige naam en probeer het opnieuw.", MessageSeverity.Warning);
			return false;
		}

		if (matches.Count == 0)
		{
			_logger.LogInformation("Weekly event not started: no tank named {TankName}.", tankName);
			await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "Ik ken geen tank met de naam `" + tankName + "`. Controleer de naam en probeer het opnieuw.", MessageSeverity.Warning);
			return false;
		}

		string chosenTank = matches[0].Name;
		_logger.LogInformation("Starting a new weekly event with tank {TankName}.", chosenTank);

		if (!await _weeklyEventHandler.CreateNewWeeklyEvent(chosenTank, weeklyEventChannel))
		{
			_logger.LogError("Weekly event with tank {TankName} could not be posted in the weekly event channel.", chosenTank);
			await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "Het wekelijkse event met de **" + chosenTank + "** kon niet geplaatst worden. Controleer het weekly event-kanaal en probeer het opnieuw.", MessageSeverity.Error);
			return false;
		}

		if (_botState.WeeklyEventWinner != null)
		{
			_logger.LogInformation("Cleared the pending weekly event winner {UserId}: the event was started by {Username}.", _botState.WeeklyEventWinner.UserId, caller.Username);
			_botState.WeeklyEventWinner = null;
		}

		await _weeklyEventHandler.AnnounceNewWeeklyEventAsync(ctx.Guild, chosenTank, WeeklyEventChoice.Moderator);

		return true;
	}

	private async Task<bool> AskForWeeklyEventTank(IDiscordCommandContext ctx, IDiscordMember caller)
	{
		WeeklyEventWinner? pending = _botState.WeeklyEventWinner;

		if (pending != null && pending.UserId != 0 && pending.UserId != caller.Id)
		{
			string deadline = WeeklyEventService.GetChoiceDeadline(pending.LastEventDate).ToString("dddd HH:mm", CultureInfo.GetCultureInfo("nl-NL"));
			IDiscordMember? chooser = await ctx.Guild.GetMemberAsync(pending.UserId);
			string chooserName = chooser != null ? InGameName.Format(chooser) : "Een ander lid";
			_logger.LogInformation("Weekly event tank not asked: member {UserId} is still choosing until {Deadline}.", pending.UserId, deadline);
			await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**" + chooserName + "** is nog bezig met het kiezen van de tank, tot " + deadline + ". Wacht tot die keuze gemaakt is, of start het event met `" + Constants.Prefix + "weekly <tank>`.", MessageSeverity.Warning);
			return false;
		}

		await caller.SendMessageAsync("Hoi " + InGameName.Format(caller) + "! Welke tank wordt het voor het volgende wekelijkse event? Stuur me de naam van de tank. \uD83D\uDE80"); //deze triggert OOK het dmchannelcreated event
		_botState.WeeklyEventWinner = new WeeklyEventWinner { UserId = caller.Id, LastEventDate = DateTime.UtcNow, AskedByModerator = true };
		_logger.LogInformation("Asked {Username} by private message which tank to use for the next weekly event.", caller.Username);
		return true;
	}
}
