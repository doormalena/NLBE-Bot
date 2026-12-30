namespace NLBE_Bot.Commands;

using DSharpPlus.CommandsNext;
using DSharpPlus.CommandsNext.Attributes;
using DSharpPlus.Entities;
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
using System.Linq;
using System.Threading.Tasks;
using WorldOfTanksBlitzApi.Interfaces;
using WorldOfTanksBlitzApi.Models;

/// <summary>
/// The command of the deputy polls, registered when <see cref="FeaturesOptions.Polls"/> is on.
/// </summary>
[RequireConfiguredServer]
[RequireCommandsEnabled]
internal class DeputyPollCommands(ILogger<DeputyPollCommands> logger,
								  IOptions<BotOptions> options,
								  IDiscordMessageUtils discordMessageUtils,
								  BotServices services,
								  WotbLookups lookups,
								  TimeProvider timeProvider) : BotCommandModule(logger, services.Messages)
{
	private readonly ILogger<DeputyPollCommands> _logger = logger ?? throw new ArgumentNullException(nameof(logger));
	private readonly BotOptions _options = options?.Value ?? throw new ArgumentNullException(nameof(options));
	private readonly IDiscordMessageUtils _discordMessageUtils = discordMessageUtils ?? throw new ArgumentNullException(nameof(discordMessageUtils));
	private readonly IMessageService _messageService = services?.Messages ?? throw new ArgumentNullException(nameof(services));
	private readonly IUserService _userService = services.Users;
	private readonly IClansRepository _clanRepository = lookups?.Clans ?? throw new ArgumentNullException(nameof(lookups));
	private readonly IAccountsRepository _accountsRepository = lookups.Accounts;
	private readonly TimeProvider _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));

	[Command("Deputypoll")]
	[RequireBotRoles(BotRole.Deputy, BotRole.DeputyNlbe, BotRole.DeputyNlbe2, BotRole.DiscordAdmin)]
	[Aliases("dp")]
	[Description("Creëert een nieuwe poll ivm de kandidaat/inactieve clanleden.\n\n" +
		"De mogelijke Tags zijn:\n`nlbe`\n`nlbe2`\n`all` (= algemene deputies rol)\n\n" +
		"De mogelijke ondewerwerpen zijn:\n`nieuw` (= indien er een nieuw kandidaat-clanclid is)\n`inactief` (= indien een clanclid inactief is)\n`overstap` (= indien clanlid van NLBE2 naar NLBE wilt overstappen)\n\n" +
		"De mogelijke reacties zijn:\n:thumbsup: = akkoord\n:thinking: = neutraal\n:thumbsdown: = Niet akkoord\n\n" +
		"Indien je opnieuw een naam mee geeft dan kan je kiezen uit:\n`ja`\n`stop`\nindien iets anders herhaalt hij het gewoon\n\nIndien je niet antwoord binnen de 30s dan stopt de bot gewoon met vragen en stopt hij ook met de commando verder uit te voeren.")]
	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	public Task DeputyPoll(CommandContext ctx, string tag, string subject, string speler_naam, params string[] optioneel_clan_naam_indien_nieuwe_kandidaat)
	{
		return HandleDeputyPoll(new CommandContextWrapper(ctx), tag, subject, speler_naam, optioneel_clan_naam_indien_nieuwe_kandidaat);
	}

	internal async Task HandleDeputyPoll(IDiscordCommandContext ctx, string tag, string subject, string speler_naam, params string[] optioneel_clan_naam_indien_nieuwe_kandidaat)
	{
		await RunCommandAsync(ctx, async caller =>
		{
			if (Guard.ReturnIfNull(ctx.Guild.GetChannel(_options.ChannelIds.Deputies), _logger, "Deputies channel", out IDiscordChannel deputiesChannel) ||
				Guard.ReturnIfNull(ctx.Guild.GetChannel(_options.ChannelIds.BotNotifications), _logger, "Bot Notifications channel", out IDiscordChannel botNotificationsChannel) ||
				Guard.ReturnIfNull(ctx.Guild.GetChannel(_options.ChannelIds.DeputiesPolls), _logger, "Deputies Polls channel", out IDiscordChannel deputiesPollsChannel))
			{
				return;
			}

			// 3 reacties voorzien, :thumbsup: :thinking: :thumbsdown:
			await _messageService.ConfirmCommandExecuting(ctx.Message);

			if (ctx.Channel.Id.Equals(deputiesChannel.Id) || ctx.Channel.Id.Equals(botNotificationsChannel.Id))
			{
				await StartDeputyPoll(ctx, caller, deputiesPollsChannel, tag, subject, speler_naam, string.Join(' ', optioneel_clan_naam_indien_nieuwe_kandidaat));
			}
			else
			{
				_logger.LogInformation("Deputy poll not posted: used in {ChannelName} instead of the deputies channel.", ctx.Channel.Name);
				await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**Je mag deze commando enkel vanuit " + deputiesChannel.Mention + " uitvoeren!**", MessageSeverity.Warning);
			}
			await _messageService.ConfirmCommandExecuted(ctx.Message);
		});
	}

	/// <summary>
	/// What a deputy poll is about: who is tagged, the text with placeholders, and the clan a new candidate wants to join.
	/// </summary>
	private sealed record DeputyPollRequest(string Tag, string Subject, string Template, string ClanName);

	private async Task StartDeputyPoll(IDiscordCommandContext ctx, IDiscordMember caller, IDiscordChannel deputiesPollsChannel, string tag, string subject, string playerName, string clanName)
	{
		string? pollTag = ResolveDeputyPollTag(ctx.Guild, tag);

		if (pollTag == null)
		{
			_logger.LogInformation("Deputy poll not posted: unknown tag {Tag}.", tag);
			await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**Je hebt een verkeerde `Tag` meegegeven.**", MessageSeverity.Warning);
			return;
		}

		string? template = GetDeputyPollTemplate(subject);

		if (template == null)
		{
			_logger.LogInformation("Deputy poll not posted: unknown subject {Subject}.", subject);
			await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**Je hebt een verkeerde `Wat` meegegeven.**", MessageSeverity.Warning);
			return;
		}

		(WotbAccountInfo? account, string confirmedName) = await ConfirmDeputyPollPlayer(ctx, caller, playerName);

		if (account == null)
		{
			return;
		}

		if (string.IsNullOrEmpty(account.Nickname))
		{
			_logger.LogWarning("Deputy poll not posted: the WoTB account found for {PlayerName} has no nickname.", confirmedName);
			await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**Kon de speler niet vinden.**", MessageSeverity.Warning);
			return;
		}

		await PostDeputyPoll(ctx, caller, deputiesPollsChannel, new DeputyPollRequest(pollTag, subject, template, clanName), account);
	}

	private string? ResolveDeputyPollTag(IDiscordGuild guild, string tag)
	{
		IDiscordRole? deputiesNLBERole = guild.GetRole(_options.RoleIds.DeputyNlbe);
		IDiscordRole? deputiesNLBE2Role = guild.GetRole(_options.RoleIds.DeputyNlbe2);

		switch (tag.ToLower())
		{
			case "nlbe":
				return deputiesNLBERole != null ? deputiesNLBERole.Mention : "@Deputy-NLBE";
			case "nlbe2":
				return deputiesNLBE2Role != null ? deputiesNLBE2Role.Mention : "@Deputy-NLBE2";
			case "all":
				IDiscordRole? deputiesRole = guild.GetRole(_options.RoleIds.Deputy);

				if (deputiesRole != null)
				{
					return deputiesRole.Mention;
				}

				return deputiesNLBERole != null && deputiesNLBE2Role != null ? deputiesNLBERole.Mention + " " + deputiesNLBE2Role.Mention : "@Deputy";
			default:
				return null;
		}
	}

	private static string? GetDeputyPollTemplate(string subject)
	{
		return subject.ToLower() switch
		{
			"nieuw" => "Er heeft zich een nieuwe kandidaat voor <clan> gemeld, <|>. Dit zijn zijn stats:\n<link>.\n\nGraag hieronder stemmen.",
			"inactief" => "<|><clan> heeft zijn laatste battle gespeeld op <dd-mm-jjjj> en heeft in totaal <battles> battles gespeeld.<tanks>\n[Meer details op Blitzstars](<blitzstars>), als de speler daar gevolgd wordt.\nDeze speler sloot zich op <dd-mm-yyyy> aan in de clan.\nZullen we afscheid van hem nemen?\n\nGraag hieronder stemmen.",
			"overstap" => "<|> zou graag willen overstappen van NLBE2 naar NLBE.\nGaan jullie hiermee akkoord?\n\nGraag hieronder stemmen.",
			_ => null
		};
	}

	/// <summary>
	/// Searches the player and asks the caller whether it is the right one, until the caller answers <c>ja</c> or <c>stop</c>. Any other
	/// answer asks for another name.
	/// </summary>
	/// <returns>The confirmed account (<c>null</c> when the poll stops) and the last name that was searched.</returns>
	private async Task<(WotbAccountInfo? Account, string PlayerName)> ConfirmDeputyPollPlayer(IDiscordCommandContext ctx, IDiscordMember caller, string playerName)
	{
		bool firstTime = true;

		while (true)
		{
			if (!firstTime)
			{
				(bool timedOut, string? newName) = await AskForAnotherPlayerName(ctx, caller);

				if (timedOut)
				{
					_logger.LogInformation("Deputy poll stopped: no new player name given in time.");
					await _messageService.SayNoResponse(ctx.Channel);
					return (null, playerName);
				}

				playerName = newName ?? playerName;
			}

			firstTime = false;
			WotbAccountInfo? account = await _userService.SearchPlayer(ctx.Channel, caller, ctx.User, ctx.Guild.Name, playerName);

			if (account == null)
			{
				_logger.LogInformation("Deputy poll stopped: no WoTB player found for {PlayerName}.", playerName);
				return (null, playerName);
			}

			string? answer = await AskIfThePlayerIsRight(ctx, caller, account);

			if (answer == null)
			{
				return (null, playerName);
			}

			if (answer.Equals("ja"))
			{
				return (account, playerName);
			}

			if (answer.Equals("stop"))
			{
				_logger.LogInformation("Deputy poll stopped by {Username}.", ctx.User.Username);
				return (null, playerName);
			}
		}
	}

	/// <returns>The answer in lower case, or <c>null</c> when there was no answer in time.</returns>
	private async Task<string?> AskIfThePlayerIsRight(IDiscordCommandContext ctx, IDiscordMember caller, WotbAccountInfo account)
	{
		await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**Is dit de gebruiker dat je zocht? ( ja / nee / stop )**", MessageSeverity.Information);
		IDiscordInteractivityResult<IDiscordMessage> message = await ctx.Client.GetInteractivity().WaitForMessageAsync(x => x.Channel.Id == ctx.Channel.Id && x.Author.Id == ctx.User.Id);

		if (message.TimedOut || message.Result?.Content == null)
		{
			_logger.LogInformation("Deputy poll stopped: no confirmation of player {PlayerName} given in time.", account.Nickname);
			await _messageService.SayNoResponse(ctx.Channel);
			return null;
		}

		return message.Result.Content.ToLower();
	}

	private async Task<(bool TimedOut, string? Name)> AskForAnotherPlayerName(IDiscordCommandContext ctx, IDiscordMember caller)
	{
		await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**Geef opnieuw een naam:**", MessageSeverity.Information);
		IDiscordInteractivityResult<IDiscordMessage> message = await ctx.Client.GetInteractivity().WaitForMessageAsync(x => x.Channel.Id == ctx.Channel.Id && x.Author.Id == ctx.User.Id);
		return (message.TimedOut, message.Result?.Content);
	}

	private async Task PostDeputyPoll(IDiscordCommandContext ctx, IDiscordMember caller, IDiscordChannel deputiesPollsChannel, DeputyPollRequest request, WotbAccountInfo account)
	{
		WotbAccountClanInfo? accountClanInfo = await _clanRepository.GetAccountClanInfoAsync(account.AccountId);
		string subject = FillDeputyPollPlaceholders(request.Template, account, accountClanInfo);

		if (subject.Contains(TanksPlaceholder))
		{
			subject = subject.Replace(TanksPlaceholder, await DescribeRecentTanks(account));
		}

		if (request.Subject.ToLower().Equals("nieuw"))
		{
			if (request.ClanName.Length == 0)
			{
				_logger.LogInformation("Deputy poll not posted: no clan given for the new candidate {PlayerName}.", account.Nickname);
				await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**Je moet de clan meegeven waarin de speler wilt joinen!**", MessageSeverity.Warning);
				return;
			}

			subject = subject.Replace("<clan>", "**" + request.ClanName + "**");
		}
		else
		{
			subject = subject.Replace("<clan>", accountClanInfo != null && accountClanInfo.Clan.Tag != null ? " van **" + accountClanInfo.Clan.Tag + "**" : string.Empty);
		}

		EmbedOptions embedOptions = new()
		{
			Content = request.Tag,
			Title = "Poll",
			Description = subject,
			Emojis = [_discordMessageUtils.GetRequiredEmoji(":thumbsup:"), _discordMessageUtils.GetRequiredEmoji(":thinking:"), _discordMessageUtils.GetRequiredEmoji(":thumbsdown:")],
			Author = new DiscordEmbedBuilder.EmbedAuthor
			{
				Name = InGameName.Of(caller),
				IconUrl = caller.AvatarUrl
			},
		};
		await _messageService.CreateEmbed(deputiesPollsChannel, embedOptions);
		_logger.LogInformation("Deputy poll ({Subject}) about {PlayerName} posted in {ChannelName}.", request.Subject, account.Nickname, deputiesPollsChannel.Name);
	}

	private string FillDeputyPollPlaceholders(string template, WotbAccountInfo account, WotbAccountClanInfo? accountClanInfo)
	{
		string link = "www.blitzstars.com/player/eu/" + account.Nickname;
		string subject = template.Replace("<|>", "**" + account.Nickname.AdaptToChat() + "**");
		subject = subject.Replace("<link>", "[" + link + "](https://" + link + ")");

		subject = subject.Replace("<dd-mm-jjjj>", account.LastBattleTime.HasValue ? FormatDayMonthYear(account.LastBattleTime.Value.ToLocalTime(_timeProvider)) : UnknownDate);
		subject = subject.Replace("<dd-mm-yyyy>", accountClanInfo != null && accountClanInfo.JoinedAt.HasValue ? FormatDayMonthYear(accountClanInfo.JoinedAt.Value.ToLocalTime(_timeProvider)) : UnknownDate);

		// The bot can't check whether Blitzstars knows the player: the site refuses programs.
		subject = subject.Replace("<blitzstars>", BlitzstarsLink.OfPlayer(account.Nickname));

		// The Wargaming API has no battles per period, only the total. It is 0 too when the statistics are missing.
		int battles = account.Statistics?.TotalBattles ?? 0;
		return subject.Replace("<battles>", battles > 0 ? "**" + battles + "**" : "een **onbekend** aantal");
	}

	/// <summary>
	/// In how many different tanks the player played recently. The Wargaming API has no battles per period, only the last battle in each tank.
	/// </summary>
	/// <returns>The line with a line break before it, or an empty text when no tank was played in the last 90 days or Wargaming does not give the tanks.</returns>
	private async Task<string> DescribeRecentTanks(WotbAccountInfo account)
	{
		IReadOnlyList<WotbTankStatistics> tanks;

		try
		{
			tanks = await _accountsRepository.GetTankStatisticsAsync(account.AccountId);
		}
		catch (Exception ex)
		{
			_logger.LogWarning(ex, "Could not read the tanks of {PlayerName}; the deputy poll is posted without them.", account.Nickname);
			return string.Empty;
		}

		int last90Days = CountTanksPlayedInLastDays(tanks, 90);

		if (last90Days == 0)
		{
			return string.Empty;
		}

		int last30Days = CountTanksPlayedInLastDays(tanks, 30);
		return $"\nSpeelde in de laatste 30 dagen in **{last30Days}** {(last30Days == 1 ? "tank" : "verschillende tanks")} en in de laatste 90 dagen in **{last90Days}**.";
	}

	private int CountTanksPlayedInLastDays(IReadOnlyList<WotbTankStatistics> tanks, int days)
	{
		DateTime since = _timeProvider.GetUtcNow().UtcDateTime.AddDays(-days);
		return tanks.Count(tank => tank.LastBattleTime >= since);
	}

	private const string TanksPlaceholder = "<tanks>";
	private const string UnknownDate = "een onbekende datum";

	private static string FormatDayMonthYear(DateTime date)
	{
		return date.Day + "-" + date.Month + "-" + date.Year;
	}
}
