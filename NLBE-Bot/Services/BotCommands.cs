namespace NLBE_Bot.Services;

using DSharpPlus.CommandsNext;
using DSharpPlus.CommandsNext.Attributes;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NLBE_Bot;
using NLBE_Bot.Commands;
using NLBE_Bot.Configuration;
using NLBE_Bot.Helpers;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Models;
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using WorldOfTanksBlitzApi.Models;

[RequireConfiguredServer]
[RequireCommandsEnabled]
internal class BotCommands(IDiscordClient discordClient,
						   ILogger<BotCommands> logger,
						   IOptions<BotOptions> options,
						   BotRuntime runtime,
						   BotServices services) : BotCommandModule(logger, services.Messages)
{
	private const string HofChannelNotFound = "**Hall Of Fame kanaal kon niet gevonden worden!**";
	private const string HofRestoreNotPossible = "**De Hall Of Fame kon niet hersteld worden: het mastery-replays kanaal of de bot zelf is niet gevonden.**";
	private const int HofConfirmationTimeoutInMinutes = 5;
	private const int MAX_NAME_LENGTH_IN_WOTB = 25;
	private const int MAX_TANK_NAME_LENGTH_IN_WOTB = 14;

	private readonly IDiscordClient _discordClient = discordClient ?? throw new ArgumentNullException(nameof(discordClient));
	private readonly ILogger<BotCommands> _logger = logger ?? throw new ArgumentNullException(nameof(logger));
	private readonly BotOptions _options = options?.Value ?? throw new ArgumentNullException(nameof(options));
	private readonly IBotState _botState = runtime?.State ?? throw new ArgumentNullException(nameof(runtime));
	private readonly IMessageService _messageService = services?.Messages ?? throw new ArgumentNullException(nameof(services));
	private readonly IMapService _mapService = services.Maps;
	private readonly IHallOfFameService _hallOfFameService = services.HallOfFame;
	private readonly ICatchUpService _catchUpService = runtime.CatchUp;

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

	[Command("ResetHOF")]
	[RequireBotRoles(BotRole.Administrator, BotRole.DiscordAdmin)]
	[Description("Verwijdert alle opgeslagen replays in de Hall Of Fame. Toont eerst wat er gereset wordt; pas na het antwoord 'ja' wordt er iets aangepast.")]
	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	public Task ResetHof(CommandContext ctx)
	{
		return HandleResetHof(new CommandContextWrapper(ctx));
	}

	internal async Task HandleResetHof(IDiscordCommandContext ctx)
	{
		await RunHofChangeAsync(ctx, async caller =>
		{
			if (Guard.ReturnIfNull(ctx.Guild.GetChannel(_options.ChannelIds.HallOfFame), _logger, "Hall Of Fame channel", out IDiscordChannel hallOfFameChannel))
			{
				await _messageService.SaySomethingWentWrong(ctx.Channel, caller, ctx.Guild.Name, HofChannelNotFound, MessageSeverity.Warning);
				await _messageService.ConfirmCommandFailed(ctx.Message);
				return;
			}

			await _messageService.ConfirmCommandExecuting(ctx.Message);

			List<Tuple<int, IDiscordMessage>>? tiersFound = await FindHofTierMessages(hallOfFameChannel);
			bool succeeded = tiersFound != null;

			if (tiersFound != null)
			{
				string preview = "**Voorbeeld van `nlbe resethof`: er is nog niets aangepast.**\n" +
					$"Alle opgeslagen replays worden uit de Hall Of Fame verwijderd: {tiersFound.Count} bestaand(e) tier-bericht(en) worden leeggemaakt, ontbrekende tier-berichten worden aangemaakt en overtollige worden verwijderd. " +
					"Eerst wordt een back-up gemaakt; met `nlbe restorehof` zet je die terug." +
					HofMigrationText.ConfirmationLine(HofConfirmationTimeoutInMinutes);

				if (!await AskHofConfirmation(ctx, caller, preview, "reset"))
				{
					await _messageService.ConfirmCommandExecuted(ctx.Message);
					return;
				}

				_logger.LogInformation("Resetting the Hall of Fame: found {TierMessageCount} existing tier message(s).", tiersFound.Count);

				if (await _hallOfFameService.CreateOrCleanHOFMessages(hallOfFameChannel))
				{
					_logger.LogInformation("Hall of Fame reset.");
					await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**De Hall Of Fame is gereset!**", MessageSeverity.Information);
				}
				else
				{
					succeeded = false;
					await _messageService.SaySomethingWentWrong(ctx.Channel, caller, ctx.Guild.Name, "**De Hall Of Fame kon de berichten niet resetten!**", MessageSeverity.Error);
				}
			}
			else
			{
				await _messageService.SaySomethingWentWrong(ctx.Channel, caller, ctx.Guild.Name, "**De Hall Of Fame kon niet gereset worden door een interne reden!**", MessageSeverity.Error);
			}

			await ConfirmOutcome(ctx, succeeded);
		});
	}

	/// <summary>
	/// Finds the unpinned tier messages of the Hall of Fame, with their tier.
	/// </summary>
	/// <returns>The messages found, or <c>null</c> when the messages could not be read.</returns>
	private async Task<List<Tuple<int, IDiscordMessage>>?> FindHofTierMessages(IDiscordChannel hallOfFameChannel)
	{
		try
		{
			return await _hallOfFameService.FindTierMessages(hallOfFameChannel);
		}
		catch (Exception ex)
		{
			_logger.LogError(ex, "Error while getting the Hall Of Fame messages.");
			return null;
		}
	}

	[Command("MigrateHOF")]
	[RequireBotRoles(BotRole.Administrator, BotRole.DiscordAdmin)]
	[Aliases("migreerhof")]
	[Description("Plaatst de Hall Of Fame berichten opnieuw als deze bot, zodat ze weer aangepast kunnen worden. Nodig nadat de bot vervangen is. " +
				 "Daarna worden de resultaten met een HOF-positie die niet in de HOF staan toegevoegd, en worden gemiste replays alsnog gecontroleerd. " +
				 "Toont eerst een voorbeeld; pas na het antwoord 'ja' wordt er iets aangepast.")]
	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	public Task MigrateHof(CommandContext ctx)
	{
		return HandleMigrateHof(new CommandContextWrapper(ctx));
	}

	internal async Task HandleMigrateHof(IDiscordCommandContext ctx)
	{
		await RunHofChangeAsync(ctx, async caller =>
		{
			await _messageService.ConfirmCommandExecuting(ctx.Message);

			bool? confirmed = await ConfirmHofMigration(ctx, caller);
			bool succeeded = confirmed switch
			{
				null => false,
				true => await MigrateAndRestoreHof(ctx, caller),
				_ => true // Nothing to migrate, or not confirmed: nothing went wrong.
			};

			await ConfirmOutcome(ctx, succeeded);
		});
	}

	/// <summary>
	/// Shows what <c>nlbe migratehof</c> would change, without changing anything, and waits for the caller to confirm it.
	/// </summary>
	/// <returns><c>true</c> when the caller confirmed; <c>false</c> when there is nothing to do, or it was not confirmed in time; <c>null</c> when the preview could not be made.</returns>
	private async Task<bool?> ConfirmHofMigration(IDiscordCommandContext ctx, IDiscordMember caller)
	{
		HofMigrationPreview? migration = await _hallOfFameService.PreviewMigration(ctx.Guild);

		if (migration == null)
		{
			await _messageService.SaySomethingWentWrong(ctx.Channel, caller, ctx.Guild.Name, HofChannelNotFound, MessageSeverity.Warning);
			return null;
		}

		HofRestoreResult? restore = await _hallOfFameService.RestoreMissingEntries(ctx.Guild, preview: true);

		if (restore == null)
		{
			await _messageService.SaySomethingWentWrong(ctx.Channel, caller, ctx.Guild.Name, HofRestoreNotPossible, MessageSeverity.Warning);
			return null;
		}

		if (!HofMigrationText.HasChanges(migration, restore))
		{
			_logger.LogInformation("Hall of Fame migration not needed: nothing to repost or restore.");
			await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**Er is niets te migreren of te herstellen: de Hall Of Fame is bijgewerkt.**", MessageSeverity.Information);
			return false;
		}

		return await AskHofConfirmation(ctx, caller, HofMigrationText.Preview(migration, restore, HofConfirmationTimeoutInMinutes), "migration");
	}

	/// <summary>
	/// Posts a preview and waits for the caller to answer <c>ja</c> within <see cref="HofConfirmationTimeoutInMinutes"/> minutes.
	/// Anything else, or no answer, cancels. Shared by the commands that change the whole Hall of Fame.
	/// </summary>
	private async Task<bool> AskHofConfirmation(IDiscordCommandContext ctx, IDiscordMember caller, string preview, string action)
	{
		await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, preview, MessageSeverity.Information);
		IDiscordInteractivityResult<IDiscordMessage> reply = await ctx.Channel.GetNextMessageAsync(ctx.User, TimeSpan.FromMinutes(HofConfirmationTimeoutInMinutes));

		if (reply.TimedOut || !string.Equals(reply.Result?.Content?.Trim(), HofMigrationText.ConfirmationWord, StringComparison.OrdinalIgnoreCase))
		{
			_logger.LogInformation("Hall of Fame {Action} cancelled: {Username} did not confirm the preview.", action, caller.Username);
			await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**Geannuleerd: er is niets aangepast.**", MessageSeverity.Information);
			return false;
		}

		_logger.LogInformation("Hall of Fame {Action} confirmed by {Username}.", action, caller.Username);
		return true;
	}

	private async Task<bool> MigrateAndRestoreHof(IDiscordCommandContext ctx, IDiscordMember caller)
	{
		// The Hall of Fame can only be restored once this bot can edit all tier messages. When reposting them fails, the
		// exception ends the command before the restore.
		int? reposted = await _hallOfFameService.MigrateHOFMessages(ctx.Guild);

		if (reposted == null)
		{
			await _messageService.SaySomethingWentWrong(ctx.Channel, caller, ctx.Guild.Name, HofChannelNotFound, MessageSeverity.Warning);
			return false;
		}

		string migrated = reposted == 0
			? "**Alle Hall Of Fame berichten zijn al van deze bot.**"
			: $"**{reposted} Hall Of Fame bericht(en) opnieuw geplaatst!**";
		await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, migrated, MessageSeverity.Information);

		HofRestoreResult? restored = await _hallOfFameService.RestoreMissingEntries(ctx.Guild);

		if (restored == null)
		{
			await _messageService.SaySomethingWentWrong(ctx.Channel, caller, ctx.Guild.Name, HofRestoreNotPossible, MessageSeverity.Warning);
			return false;
		}

		await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, HofMigrationText.Summary(restored), MessageSeverity.Information);
		return true;
	}

	[Command("UpdateHOF")]
	[RequireBotRoles(BotRole.Administrator, BotRole.DiscordAdmin)]
	[Aliases("bijwerkenhof")]
	[Description("Geeft tanks met een oude naam in de Hall Of Fame de naam uit het spel, zet de tier in de titels in Romeinse cijfers en verwijdert dubbele tanks. " +
				 "Toont eerst een voorbeeld; pas na het antwoord 'ja' wordt er een back-up gemaakt en iets aangepast.")]
	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	public Task UpdateHof(CommandContext ctx)
	{
		return HandleUpdateHof(new CommandContextWrapper(ctx));
	}

	internal async Task HandleUpdateHof(IDiscordCommandContext ctx)
	{
		await RunHofChangeAsync(ctx, async caller =>
		{
			await _messageService.ConfirmCommandExecuting(ctx.Message);
			await ConfirmOutcome(ctx, await UpdateHof(ctx, caller));
		});
	}

	/// <returns><c>false</c> when something went wrong; not when there was nothing to do or it was not confirmed.</returns>
	private async Task<bool> UpdateHof(IDiscordCommandContext ctx, IDiscordMember caller)
	{
		HofUpdateResult preview = await _hallOfFameService.UpdateTanksAndTitles(ctx.Guild, preview: true);

		if (preview.Problem != HofUpdateProblem.None)
		{
			return await SayHofProblem(ctx, caller, preview.Problem);
		}

		if (!HofUpdateText.HasChanges(preview))
		{
			_logger.LogInformation("Hall of Fame update not needed: {FailedCount} message(s) could not be read, {NotRenamedCount} tank(s) keep an old name.", preview.Failed, preview.NotRenamed.Count);
			await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, HofUpdateText.NothingToUpdate(preview), preview.Failed == 0 ? MessageSeverity.Information : MessageSeverity.Warning);
			return preview.Failed == 0;
		}

		if (!await AskHofConfirmation(ctx, caller, HofUpdateText.UpdatePreview(preview, HofConfirmationTimeoutInMinutes), "update"))
		{
			return true;
		}

		HofUpdateResult result = await _hallOfFameService.UpdateTanksAndTitles(ctx.Guild);

		if (result.Problem != HofUpdateProblem.None)
		{
			return await SayHofProblem(ctx, caller, result.Problem);
		}

		await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, HofUpdateText.UpdateSummary(result), result.Failed == 0 ? MessageSeverity.Information : MessageSeverity.Warning);
		return result.Failed == 0;
	}

	/// <summary>
	/// Runs a command that changes the Hall of Fame. These save a backup first; when that fails, the caller hears that nothing was changed.
	/// </summary>
	private Task RunHofChangeAsync(IDiscordCommandContext ctx, Func<IDiscordMember, Task> action)
	{
		return RunCommandAsync(ctx, async caller =>
		{
			try
			{
				await action(caller);
			}
			catch (HofBackupFailedException ex)
			{
				_logger.LogWarning(ex, "The Hall of Fame was not changed, because it could not be backed up.");
				await _messageService.SaySomethingWentWrong(ctx.Channel, caller, ctx.Guild.Name, HofUpdateText.BackupFailed, MessageSeverity.Error);
				await _messageService.ConfirmCommandFailed(ctx.Message);
			}
		});
	}

	private async Task<bool> SayHofProblem(IDiscordCommandContext ctx, IDiscordMember caller, HofUpdateProblem problem)
	{
		_logger.LogWarning("The Hall of Fame was not changed: {Problem}.", problem);
		await _messageService.SaySomethingWentWrong(ctx.Channel, caller, ctx.Guild.Name, HofUpdateText.Problem(problem), MessageSeverity.Warning);
		return false;
	}

	[Command("RestoreHOF")]
	[RequireBotRoles(BotRole.Administrator, BotRole.DiscordAdmin)]
	[Aliases("herstelhof")]
	[Description("Zet een back-up van de Hall Of Fame terug: de laatste die anders is dan nu, of die met het opgegeven nummer. Toont eerst een voorbeeld; pas na het antwoord 'ja' wordt er iets aangepast.")]
	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	public Task RestoreHof(CommandContext ctx, int nummer = 0)
	{
		return HandleRestoreHof(new CommandContextWrapper(ctx), nummer);
	}

	internal async Task HandleRestoreHof(IDiscordCommandContext ctx, int number = 0)
	{
		await RunHofChangeAsync(ctx, async caller =>
		{
			await _messageService.ConfirmCommandExecuting(ctx.Message);
			await ConfirmOutcome(ctx, await RestoreHof(ctx, caller, number));
		});
	}

	/// <returns><c>false</c> when something went wrong; not when there was nothing to do or it was not confirmed.</returns>
	private async Task<bool> RestoreHof(IDiscordCommandContext ctx, IDiscordMember caller, int number)
	{
		HofBackupResult preview = await _hallOfFameService.PreviewBackup(ctx.Guild, number);

		if (preview.Problem != HofUpdateProblem.None)
		{
			return await SayHofProblem(ctx, caller, preview.Problem);
		}

		if (preview.Messages == 0)
		{
			_logger.LogInformation("Hall of Fame backup not put back: the Hall of Fame is the same.");
			await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**De Hall Of Fame is al gelijk aan de back-up.**", MessageSeverity.Information);
			return true;
		}

		if (!await AskHofConfirmation(ctx, caller, HofUpdateText.RestorePreview(preview, HofConfirmationTimeoutInMinutes), "restore"))
		{
			return true;
		}

		HofBackupResult result = await _hallOfFameService.RestoreBackup(ctx.Guild, preview.Backup!);

		if (result.Problem != HofUpdateProblem.None)
		{
			return await SayHofProblem(ctx, caller, result.Problem);
		}

		await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, HofUpdateText.RestoreSummary(result), result.Failed == 0 ? MessageSeverity.Information : MessageSeverity.Warning);
		return result.Failed == 0;
	}

	[Command("RemovePlayerHOF")]
	[RequireBotRoles(BotRole.DiscordAdmin, BotRole.Deputy)]
	[Aliases("verwijderspelerhof")]
	[Description("Verwijdert een bepaalde persoon van de HOF. (Hoofdlettergevoelig)")]
	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	public Task RemovePlayerFromHOF(CommandContext ctx, string naam)
	{
		return HandleRemovePlayerFromHOF(new CommandContextWrapper(ctx), naam);
	}

	internal async Task HandleRemovePlayerFromHOF(IDiscordCommandContext ctx, string naam)
	{
		await RunHofChangeAsync(ctx, async caller =>
		{
			if (Guard.ReturnIfNull(ctx.Guild.GetChannel(_options.ChannelIds.HallOfFame), _logger, "Hall Of Fame channel", out IDiscordChannel hallOfFameChannel))
			{
				await _messageService.SaySomethingWentWrong(ctx.Channel, caller, ctx.Guild.Name, HofChannelNotFound, MessageSeverity.Warning);
				await _messageService.ConfirmCommandFailed(ctx.Message);
				return;
			}

			await _messageService.ConfirmCommandExecuting(ctx.Message);
			naam = naam.Replace(Constants.UNDERSCORE_REPLACEMENT_CHAR, '_');
			naam = naam.Replace('_', Constants.UNDERSCORE_REPLACEMENT_CHAR);

			HofPlayerChange change = await _hallOfFameService.RemovePlayer(hallOfFameChannel, naam);
			bool foundAtLeastOnce = change.ChangedTiers.Count > 0 || change.FailedTiers.Count > 0;

			foreach (int tier in change.ChangedTiers)
			{
				_logger.LogInformation("Removed {PlayerName} from the tier {Tier} Hall of Fame.", naam, tier);
				await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**" + naam + " werd verwijderd uit tier " + TierText.ToRoman(tier) + "**", MessageSeverity.Information);
			}

			await SayFailedTiers(ctx, caller, naam, change.FailedTiers);

			if (!foundAtLeastOnce)
			{
				_logger.LogInformation("{PlayerName} does not appear in the Hall of Fame; nothing removed.", naam);
				await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**Persoon met `" + naam + "` als naam komt niet voor in de HOF.**", MessageSeverity.Warning);
			}
			await ConfirmOutcome(ctx, foundAtLeastOnce && change.FailedTiers.Count == 0);
		});
	}

	[Command("RenamePlayerHOF")]
	[RequireBotRoles(BotRole.DiscordAdmin, BotRole.Deputy)]
	[Aliases("hernoemspelerhof")]
	[Description("Verandert de naam in de HOF naar een andere naam. (Hoofdlettergevoelig)")]
	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	public Task RenamePlayerHOF(CommandContext ctx, string oldName, string niewe_naam)
	{
		return HandleRenamePlayerHOF(new CommandContextWrapper(ctx), oldName, niewe_naam);
	}

	internal async Task HandleRenamePlayerHOF(IDiscordCommandContext ctx, string oldName, string niewe_naam)
	{
		await RunHofChangeAsync(ctx, async caller =>
		{
			if (Guard.ReturnIfNull(ctx.Guild.GetChannel(_options.ChannelIds.HallOfFame), _logger, "Hall Of Fame channel", out IDiscordChannel hallOfFameChannel))
			{
				await _messageService.SaySomethingWentWrong(ctx.Channel, caller, ctx.Guild.Name, HofChannelNotFound, MessageSeverity.Warning);
				await _messageService.ConfirmCommandFailed(ctx.Message);
				return;
			}

			await _messageService.ConfirmCommandExecuting(ctx.Message);
			oldName = oldName.Replace(Constants.UNDERSCORE_REPLACEMENT_CHAR, '_');
			oldName = oldName.Replace('_', Constants.UNDERSCORE_REPLACEMENT_CHAR);
			niewe_naam = niewe_naam.Replace('_', Constants.UNDERSCORE_REPLACEMENT_CHAR);

			HofPlayerChange change = await _hallOfFameService.RenamePlayer(hallOfFameChannel, oldName, niewe_naam);
			bool foundAtLeastOnce = change.ChangedTiers.Count > 0 || change.FailedTiers.Count > 0;

			foreach (int tier in change.ChangedTiers)
			{
				_logger.LogInformation("Renamed {OldName} to {NewName} in the tier {Tier} Hall of Fame.", oldName, niewe_naam, tier);
				await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**" + oldName + " werd veranderd naar " + niewe_naam + " in tier " + TierText.ToRoman(tier) + "**", MessageSeverity.Information);
			}

			await SayFailedTiers(ctx, caller, oldName, change.FailedTiers);

			if (!foundAtLeastOnce)
			{
				_logger.LogInformation("{OldName} does not appear in the Hall of Fame; nothing renamed.", oldName);
				await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**Persoon met `" + oldName + "` als naam komt niet voor in de HOF.**", MessageSeverity.Warning);
			}
			await ConfirmOutcome(ctx, foundAtLeastOnce && change.FailedTiers.Count == 0);
		});
	}

	private async Task SayFailedTiers(IDiscordCommandContext ctx, IDiscordMember caller, string playerName, IReadOnlyList<int> failedTiers)
	{
		foreach (int tier in failedTiers)
		{
			// The service logged the error itself.
			_logger.LogWarning("The tier {Tier} Hall of Fame could not be changed (completely) for {PlayerName}.", tier, playerName);
			await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name,
				$"**Tier {TierText.ToRoman(tier)} kon niet (helemaal) aangepast worden, dus {playerName} kan daar nog in staan.** Zie het log en voer het commando later nog eens uit.", MessageSeverity.Error);
		}
	}

	[Command("hof")]
	[RequireBotRoles(BotRole.Nlbe, BotRole.Nlbe2)]
	[Description("Geeft een lijst van de spelers die in de Hall of Fame voorkomen.")]
	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	public Task Hof(CommandContext ctx)
	{
		return HandleHof(new CommandContextWrapper(ctx));
	}

	internal async Task HandleHof(IDiscordCommandContext ctx)
	{
		await RunCommandAsync(ctx, async caller =>
		{
			await _messageService.ConfirmCommandExecuting(ctx.Message);
			List<Tuple<string, List<TankHof>>> playerList = await _hallOfFameService.GetTankHofsPerPlayer(ctx.Guild);
			playerList = [.. playerList.OrderByDescending(x => x.Item2.Count).ThenBy(x => x.Item1, StringComparer.OrdinalIgnoreCase)];
			StringBuilder sb = new("```");
			bool firstTime = true;
			foreach (Tuple<string, List<TankHof>> player in playerList)
			{
				if (firstTime)
				{
					firstTime = false;
				}
				else
				{
					sb.Append('\n');
				}
				sb.Append(player.Item1.Replace(Constants.UNDERSCORE_REPLACEMENT_CHAR, '_'));
				for (int i = player.Item1.Length; i < MAX_NAME_LENGTH_IN_WOTB + 7; i++) //25 = max name length in wotb (minimum 2)
				{
					sb.Append(' ');
				}
				sb.Append(player.Item2.Count);
			}
			sb.Append("```");
			EmbedOptions embedOptions = new()
			{
				Title = "Hall Of Fame plekken per speler",
				Description = sb.ToString()
			};
			await _messageService.CreateEmbed(ctx.Channel, embedOptions);
			await _messageService.ConfirmCommandExecuted(ctx.Message);
		});
	}

	[Command("hofplayer")]
	[RequireBotRoles(BotRole.Nlbe, BotRole.Nlbe2)]
	[Aliases("hofp")]
	[Description("Geeft een lijst van plekken dat de speler in de Hall Of Fame gehaald heeft.")]
	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	public Task HofPlayer(CommandContext ctx, string name)
	{
		return HandleHofPlayer(new CommandContextWrapper(ctx), name);
	}

	internal async Task HandleHofPlayer(IDiscordCommandContext ctx, string name)
	{
		await RunCommandAsync(ctx, async caller =>
		{
			name = name.Replace('_', Constants.UNDERSCORE_REPLACEMENT_CHAR);
			await _messageService.ConfirmCommandExecuting(ctx.Message);
			List<Tuple<string, List<TankHof>>> playerList = await _hallOfFameService.GetTankHofsPerPlayer(ctx.Guild);
			playerList.Reverse();
			Tuple<string, List<TankHof>>? player = playerList.FirstOrDefault(p => name.ToLower().Equals(p.Item1.ToLower()));
			string displayName = name.Replace(Constants.UNDERSCORE_REPLACEMENT_CHAR, '_');

			if (player == null)
			{
				_logger.LogInformation("Hall of Fame places not shown: {PlayerName} has no places.", displayName);
			}

			EmbedOptions embedOptions = new()
			{
				Title = "Hall Of Fame plekken van " + displayName,
				Description = player != null ? string.Empty : "Deze speler heeft nog geen plekken in de Hall Of Fame gehaald.",
				Fields = player != null ? CreateHofPlayerFields(player.Item2) : [],
			};
			await _messageService.CreateEmbed(ctx.Channel, embedOptions);
			await _messageService.ConfirmCommandExecuted(ctx.Message);
		});
	}

	/// <summary>
	/// One field per tier, each with a code block that lists the places of the player per tank.
	/// </summary>
	private static List<EmbedField> CreateHofPlayerFields(List<TankHof> tanks)
	{
		List<EmbedField> fields = [];
		List<int> alreadyUsedTiers = [];
		List<string> alreadyUsedTanks = [];
		StringBuilder sb = new();
		bool firstTime = true;
		int lastTier = 0;

		foreach (TankHof tank in tanks)
		{
			if (!alreadyUsedTiers.Contains(tank.Tier))
			{
				alreadyUsedTiers.Add(tank.Tier);
				alreadyUsedTanks = [];

				if (lastTier > 0)
				{
					sb.Append("```");
					fields.Add(CreateHofTierField(lastTier, sb));
					sb = new StringBuilder();
				}

				sb.Append("```");
			}

			if (!firstTime)
			{
				sb.Append('\n');
			}

			firstTime = false;

			if (!alreadyUsedTanks.Contains(tank.Tank))
			{
				alreadyUsedTanks.Add(tank.Tank);

				if (alreadyUsedTanks.Count > 1)
				{
					sb.Append('\n');
				}
			}

			AppendHofTankLine(sb, tank);
			lastTier = tank.Tier;
		}

		sb.Append("```");
		fields.Add(CreateHofTierField(lastTier, sb));
		return fields;
	}

	private static EmbedField CreateHofTierField(int tier, StringBuilder text)
	{
		return new EmbedField
		{
			Name = TierText.Format(tier),
			Inline = false,
			Value = text.ToString()
		};
	}

	private static void AppendHofTankLine(StringBuilder sb, TankHof tank)
	{
		int shownLength = Math.Min(tank.Tank.Length, MAX_TANK_NAME_LENGTH_IN_WOTB);
		sb.Append(tank.Tank[..shownLength]);
		sb.Append(' ', MAX_TANK_NAME_LENGTH_IN_WOTB + 2 - shownLength);
		sb.Append("nr." + tank.Place.ToString());
		sb.Append(' ', 7);
		sb.Append(tank.Damage + " dmg");
	}
}
