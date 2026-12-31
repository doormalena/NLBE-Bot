namespace NLBE_Bot.Commands;

using DSharpPlus.CommandsNext;
using DSharpPlus.CommandsNext.Attributes;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NLBE_Bot;
using NLBE_Bot.Configuration;
using NLBE_Bot.Helpers;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Models;
using NLBE_Bot.Services;
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

/// <summary>
/// The commands that show and change the Hall of Fame.
/// </summary>
[RequireConfiguredServer]
[RequireCommandsEnabled]
internal class HallOfFameCommands(ILogger<HallOfFameCommands> logger,
								  IOptions<BotOptions> options,
								  BotServices services) : BotCommandModule(logger, services.Messages)
{
	private const string HofChannelNotFound = "**Hall Of Fame kanaal kon niet gevonden worden!**";
	private const string HofRestoreNotPossible = "**De Hall Of Fame kon niet hersteld worden: het mastery-replays kanaal of de bot zelf is niet gevonden.**";
	private const int HofConfirmationTimeoutInMinutes = 5;
	private const int MAX_NAME_LENGTH_IN_WOTB = 25;
	private const int MAX_TANK_NAME_LENGTH_IN_WOTB = 14;

	private readonly ILogger<HallOfFameCommands> _logger = logger ?? throw new ArgumentNullException(nameof(logger));
	private readonly BotOptions _options = options?.Value ?? throw new ArgumentNullException(nameof(options));
	private readonly IMessageService _messageService = services?.Messages ?? throw new ArgumentNullException(nameof(services));
	private readonly IHallOfFameService _hallOfFameService = services.HallOfFame;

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
	[Description("Geeft tanks met een oude naam in de Hall Of Fame de naam uit het spel, verplaatst tanks naar de tier die ze nu hebben, zet de tier in de titels in Romeinse cijfers en verwijdert dubbele tanks. " +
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

		IReadOnlyList<string> texts = HofUpdateText.UpdatePreview(preview, HofConfirmationTimeoutInMinutes);

		foreach (string text in texts.SkipLast(1))
		{
			await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, text, MessageSeverity.Information);
		}

		if (!await AskHofConfirmation(ctx, caller, texts[^1], "update"))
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

	[Command("HofRules")]
	[RequireBotRoles(BotRole.Administrator, BotRole.DiscordAdmin)]
	[Aliases("hofregels")]
	[Description("Plaatst of wijzigt het bericht met de regels boven de tiers in de Hall Of Fame. Zonder tekst toont het de tekst van nu, om te kopiëren en aan te passen. " +
				 "Toont eerst een voorbeeld; pas na het antwoord 'ja' wordt er iets aangepast.")]
	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	public Task HofRules(CommandContext ctx, [RemainingText] string tekst = "")
	{
		return HandleHofRules(new CommandContextWrapper(ctx), tekst);
	}

	internal async Task HandleHofRules(IDiscordCommandContext ctx, string? text = null)
	{
		await RunHofChangeAsync(ctx, async caller =>
		{
			await _messageService.ConfirmCommandExecuting(ctx.Message);
			await ConfirmOutcome(ctx, await ShowOrChangeHofRules(ctx, caller, text?.Trim() ?? string.Empty));
		});
	}

	/// <returns><c>false</c> when something went wrong; not when it was not confirmed.</returns>
	private async Task<bool> ShowOrChangeHofRules(IDiscordCommandContext ctx, IDiscordMember caller, string text)
	{
		if (HofRulesText.FindProblem(text) is { } problem)
		{
			_logger.LogInformation("Hall of Fame rules not changed: {Username} gave a text of {Length} characters that can't be used.", caller.Username, text.Length);
			await _messageService.SaySomethingWentWrong(ctx.Channel, caller, ctx.Guild.Name, problem, MessageSeverity.Warning);
			return false;
		}

		HofRulesResult current = await _hallOfFameService.GetRules(ctx.Guild);

		if (current.Status is not (HofRulesStatus.Found or HofRulesStatus.Missing))
		{
			return await AnswerHofRules(ctx, caller, current.Status);
		}

		bool isDefault = text.Length == 0;

		if (isDefault && current.Status == HofRulesStatus.Found)
		{
			_logger.LogInformation("Showed the text of the Hall of Fame rules to {Username}.", caller.Username);
			await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, HofRulesText.HowToChange(), MessageSeverity.Information);
			await ctx.Channel.SendMessageAsync(MessageStyle.CreateEmbed(MessageSeverity.Information, HofRulesText.ToCodeBlock(current.Text!)));
			return true;
		}

		string newText = isDefault ? HofRulesText.Default(_options.ChannelIds.MasteryReplays) : text;
		await ctx.Channel.SendMessageAsync(HofRulesText.CreatePreview(newText));

		if (!await AskHofConfirmation(ctx, caller, HofRulesText.ConfirmPreview(current.Status == HofRulesStatus.Missing, isDefault, HofConfirmationTimeoutInMinutes), "rules"))
		{
			return true;
		}

		return await AnswerHofRules(ctx, caller, (await _hallOfFameService.SetRules(ctx.Guild, newText)).Status);
	}

	private async Task<bool> AnswerHofRules(IDiscordCommandContext ctx, IDiscordMember caller, HofRulesStatus status)
	{
		bool succeeded = status is HofRulesStatus.Placed or HofRulesStatus.Changed;
		_logger.Log(succeeded ? LogLevel.Information : LogLevel.Warning, "Hall of Fame rules of {Username}: {Status}.", caller.Username, status);

		(string answer, MessageSeverity severity) = HofRulesText.Answer(status);
		await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, answer, severity);
		return succeeded;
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
