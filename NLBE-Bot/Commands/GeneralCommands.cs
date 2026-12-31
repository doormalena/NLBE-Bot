namespace NLBE_Bot.Commands;

using DSharpPlus.CommandsNext;
using DSharpPlus.CommandsNext.Attributes;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NLBE_Bot.Configuration;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Models;
using NLBE_Bot.Services;
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using WorldOfTanksBlitzApi.Models;

/// <summary>
/// The general commands: the help, turning commands and events off and on, the maps and the page for bonus codes.
/// </summary>
[RequireConfiguredServer]
[RequireCommandsEnabled]
internal class GeneralCommands(IDiscordClient discordClient,
							   ILogger<GeneralCommands> logger,
							   IOptions<BotOptions> options,
							   BotRuntime runtime,
							   BotServices services) : BotCommandModule(logger, services.Messages)
{
	private readonly IDiscordClient _discordClient = discordClient ?? throw new ArgumentNullException(nameof(discordClient));
	private readonly ILogger<GeneralCommands> _logger = logger ?? throw new ArgumentNullException(nameof(logger));
	private readonly BotOptions _options = options?.Value ?? throw new ArgumentNullException(nameof(options));
	private readonly IBotState _botState = runtime?.State ?? throw new ArgumentNullException(nameof(runtime));
	private readonly ICatchUpService _catchUpService = runtime.CatchUp;
	private readonly IMessageService _messageService = services?.Messages ?? throw new ArgumentNullException(nameof(services));
	private readonly IMapService _mapService = services.Maps;

	[Command("Bonuscode")]
	[AllowEveryone]
	[Aliases("bc")]
	[Description("Geeft de link om een bonuscode in te vullen (enkel nodig voor pc spelers, anderen kunnen dit via het spel doen).")]
	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	public Task BonusCode(CommandContext ctx)
	{
		return HandleBonusCode(new CommandContextWrapper(ctx));
	}

	internal async Task HandleBonusCode(IDiscordCommandContext ctx)
	{
		await RunCommandAsync(ctx, async caller =>
		{
			await _messageService.ConfirmCommandExecuting(ctx.Message);
			await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name,
				"**Redeem code:**\nhttps://eu.wargaming.net/shop/redeem/?utm_content=bonus-code&utm_source=global-nav&utm_medium=link&utm_campaign=wotb-portal", MessageSeverity.Information);
			await _messageService.ConfirmCommandExecuted(ctx.Message);
		});
	}

	[Command("Map")]
	[AllowEveryone]
	[Aliases("maps")]
	[Description("Laadt de map in de chat." +
		"Bijvoorbeeld:`" + Constants.Prefix + "map` --> geeft de lijst van mappen\n`" + Constants.Prefix + "map list` --> geeft de lijst van mappen\n`" + Constants.Prefix + "map mines` --> geeft de map \"Mines\"")]
	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	public Task MapLoader(CommandContext ctx, params string[] map)
	{
		return HandleMapLoader(new CommandContextWrapper(ctx), map);
	}

	internal async Task HandleMapLoader(IDiscordCommandContext ctx, params string[] map)
	{
		await RunCommandAsync(ctx, async caller =>
		{
			await _messageService.ConfirmCommandExecuting(ctx.Message);
			Dictionary<string, MapInfo> maps = await _mapService.GetAllMaps();
			string mapName = string.Join(' ', map);

			bool found = mapName.Length == 0 || mapName.Equals("list", StringComparison.OrdinalIgnoreCase) || FindMap(maps, mapName) != null;
			EmbedOptions embedOptions = mapName.Length == 0 || mapName.ToLower().Equals("list")
				? CreateMapListEmbed(maps)
				: CreateMapEmbed(maps, mapName);
			await _messageService.CreateEmbed(ctx.Channel, embedOptions);

			await ConfirmOutcome(ctx, found);
		});
	}

	private static EmbedOptions CreateMapListEmbed(Dictionary<string, MapInfo> maps)
	{
		return new()
		{
			Title = "Mappen",
			Description = string.Concat(maps.Values.Select(mapInfo => mapInfo.Name + Environment.NewLine)),
		};
	}

	private static MapInfo? FindMap(Dictionary<string, MapInfo> maps, string mapName)
	{
		return maps.Values.FirstOrDefault(x => x.Name.Equals(mapName, StringComparison.OrdinalIgnoreCase));
	}

	private EmbedOptions CreateMapEmbed(Dictionary<string, MapInfo> maps, string mapName)
	{
		MapInfo? mapInfo = FindMap(maps, mapName);

		if (mapInfo == null)
		{
			_logger.LogInformation("Map {MapName} not found.", mapName);
			return new()
			{
				Title = "De map `" + mapName + "` kon niet gevonden worden.",
				Severity = MessageSeverity.Warning
			};
		}

		return new()
		{
			Title = mapInfo.Name,
			Url = mapInfo.PageUrl,
			Description = mapInfo.PageUrl.Length > 0 ? "[Bekijk de map in 3D op BlitzInfo](" + mapInfo.PageUrl + ")" : string.Empty,
			Thumbnail = mapInfo.ImageUrl
		};
	}

	[Command("Help")]
	[AllowEveryone]
	[Description("Geeft alle commando's of geeft uitleg voor het gegeven commando." +
		"Bijvoorbeeld:`" + Constants.Prefix + "help`\n`" + Constants.Prefix + "help teams`")]
	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	public Task Help(CommandContext ctx, params string[] optioneel_commando)
	{
		return HandleHelp(new CommandContextWrapper(ctx), optioneel_commando);
	}

	internal async Task HandleHelp(IDiscordCommandContext ctx, params string[] optioneel_commando)
	{
		await RunCommandAsync(ctx, async caller =>
		{
			await _messageService.ConfirmCommandExecuting(ctx.Message);

			bool succeeded = true;

			if (optioneel_commando.Length == 0)
			{
				await ShowCommandList(ctx, caller);
			}
			else if (optioneel_commando.Length == 1)
			{
				succeeded = await ShowCommandHelp(ctx, caller, optioneel_commando[0]);
			}
			else
			{
				_logger.LogInformation("Help not shown: {ArgumentCount} values given, at most 1 allowed.", optioneel_commando.Length);
				await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**Te veel parameters! Max 1 parameter!**", MessageSeverity.Warning);
				succeeded = false;
			}

			await ConfirmOutcome(ctx, succeeded);
		});
	}

	private async Task ShowCommandList(IDiscordCommandContext ctx, IDiscordMember caller)
	{
		IEnumerable<string> commandNames = ctx.CommandsNext.RegisteredCommands.Values
			.Where(command => RequireBotRolesAttribute.IsAllowed(caller, command, _options.RoleIds))
			.Select(command => command.Name)
			.Distinct();
		StringBuilder sb = new();

		foreach (string commandName in commandNames)
		{
			sb.AppendLine(commandName);
		}

		EmbedOptions embedOptions = new()
		{
			Title = "Help",
			Description = "Versie: `" + Constants.Version + "`",
			Fields =
			[
				new EmbedField
				{
					Inline = true,
					Name = "Commando's",
					Value = sb.ToString()
				}
			]
		};
		await _messageService.CreateEmbed(ctx.Channel, embedOptions);
	}

	private async Task<bool> ShowCommandHelp(IDiscordCommandContext ctx, IDiscordMember caller, string commandName)
	{
		KeyValuePair<string, IDiscordCommand>? command = ctx.CommandsNext.RegisteredCommands
			.Where(registered => registered.Key.Equals(commandName, StringComparison.OrdinalIgnoreCase))
			.Select(registered => (KeyValuePair<string, IDiscordCommand>?) registered)
			.FirstOrDefault();

		if (command == null)
		{
			_logger.LogInformation("Help not shown: command {CommandName} does not exist.", commandName);
			await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**Kan info voor " + commandName + " niet vinden omdat deze commando niet bestaat!**", MessageSeverity.Warning);
			return false;
		}

		EmbedOptions embedOptions = new()
		{
			Title = "Help voor `" + command.Value.Key + "`",
			Fields = CreateCommandHelpFields(command.Value.Value),
		};
		await _messageService.CreateEmbed(ctx.Channel, embedOptions);
		return true;
	}

	private static List<EmbedField> CreateCommandHelpFields(IDiscordCommand command)
	{
		List<EmbedField> fields =
		[
			new EmbedField
			{
				Inline = true,
				Name = "Commando",
				Value = command.Name
			}
		];

		if (command.Overloads.Count > 0)
		{
			string arguments = string.Join(' ', command.Overloads[0].Arguments.Select(argument => FormatArgumentName(argument.Name)));

			if (arguments.Length > 0)
			{
				fields.Add(new EmbedField
				{
					Inline = true,
					Name = "Argument" + (command.Overloads[0].Arguments.Count > 1 ? "en" : ""),
					Value = arguments
				});
			}
		}

		if (command.Aliases.Count > 0)
		{
			string aliases = string.Join(", ", command.Aliases);

			if (aliases.Length > 0)
			{
				fields.Add(new EmbedField
				{
					Inline = true,
					Name = "Alias" + (command.Aliases.Count > 1 ? "sen" : ""),
					Value = aliases
				});
			}
		}

		if (!string.IsNullOrEmpty(command.Description))
		{
			fields.AddRange(CreateDescriptionFields(command.Description));
		}

		return fields;
	}

	/// <summary>
	/// An optional argument is named <c>optioneel_what__extra</c>: it is shown as <c>[OPTIONEEL what] (extra)</c>.
	/// </summary>
	private static string FormatArgumentName(string name)
	{
		string formatted;

		if (name.Contains("optioneel_"))
		{
			string[] splitted = name.Split("__");
			formatted = "[" + splitted[0].Replace('_', ' ').Replace("optioneel_", string.Empty) + "]" + string.Concat(splitted.Skip(1).Select(part => " (" + part.Replace('_', ' ') + ")"));
		}
		else
		{
			formatted = "(" + name + ")";
		}

		return formatted.Replace("optioneel", "OPTIONEEL").Replace('_', ' ');
	}

	/// <summary>
	/// The part of a description before <c>Bijvoorbeeld:</c> is the description, the part after it the example.
	/// </summary>
	private static List<EmbedField> CreateDescriptionFields(string description)
	{
		EmbedField descriptionField = new()
		{
			Inline = true,
			Name = "Omschrijving"
		};

		if (!description.Contains("Bijvoorbeeld:"))
		{
			descriptionField.Value = description;
			return [descriptionField];
		}

		string[] splitted = description.Split("Bijvoorbeeld:");
		descriptionField.Value = splitted[0];
		EmbedField exampleField = new()
		{
			Inline = true,
			Name = "Bijvoorbeeld",
			Value = splitted[1]
		};
		return [exampleField, descriptionField];
	}

	[Command("Ignore")]
	[RequireBotRoles(BotRole.DiscordAdmin, BotRole.Deputy, BotRole.Administrator, BotRole.TournamentDirectors)]
	[Description("Negeert alle commando's behalve deze commando zelf tot de gebruiker dit weer inschakelt. Indien \"event\" of \"events\" als parameter meegegeven wordt, negeert hij de events. Je kan de events met dezelfde commando terug inschakelen.")]
	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	public Task Ignore(CommandContext ctx, params string[] optioneel_events)
	{
		return HandleIgnore(new CommandContextWrapper(ctx), optioneel_events);
	}

	public async Task HandleIgnore(IDiscordCommandContext ctx, params string[] options)
	{
		await RunCommandAsync(ctx, async caller =>
		{
			await _messageService.ConfirmCommandExecuting(ctx.Message);

			if (options.Length > 0 && options[0].Contains("event", StringComparison.OrdinalIgnoreCase))
			{
				_botState.IgnoreEvents = !_botState.IgnoreEvents;
				await ReportIgnoreState(ctx, caller, "Events", "de events", _botState.IgnoreEvents);

				if (!_botState.IgnoreEvents)
				{
					// Discord did not keep the events of the meantime: catch up in the background, like after a restart.
					_ = _catchUpService.CatchUpAsync(_discordClient, ctx.Guild, DateTimeOffset.UtcNow);
				}
			}
			else
			{
				_botState.IgnoreCommands = !_botState.IgnoreCommands;
				await ReportIgnoreState(ctx, caller, "Commands", "de commando's", _botState.IgnoreCommands);
			}

			await _messageService.ConfirmCommandExecuted(ctx.Message);
		});
	}

	private async Task ReportIgnoreState(IDiscordCommandContext ctx, IDiscordMember caller, string what, string whatInDutch, bool ignored)
	{
		_logger.LogWarning("{What} are now {State} by {Username}.", what, ignored ? "ignored" : "handled again", caller?.Username);
		await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**NLBE-Bot (`v " + Constants.Version + "`) negeert nu " + whatInDutch + (ignored ? "" : " niet meer") + "!**", MessageSeverity.Information);
	}
}
