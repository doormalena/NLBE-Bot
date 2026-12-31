namespace NLBE_Bot.Commands;

using DSharpPlus.CommandsNext;
using DSharpPlus.CommandsNext.Attributes;
using DSharpPlus.Exceptions;
using Microsoft.Extensions.Logging;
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
using WorldOfTanksBlitzApi;
using WorldOfTanksBlitzApi.Interfaces;
using WorldOfTanksBlitzApi.Models;

/// <summary>
/// The commands that show the members of the server and WoTB players.
/// </summary>
[RequireConfiguredServer]
[RequireCommandsEnabled]
internal class UserCommands(IDiscordClient discordClient,
							ILogger<UserCommands> logger,
							IDiscordMessageUtils discordMessageUtils,
							BotServices services,
							WotbLookups lookups) : BotCommandModule(logger, services.Messages)
{
	private readonly IDiscordClient _discordClient = discordClient ?? throw new ArgumentNullException(nameof(discordClient));
	private readonly ILogger<UserCommands> _logger = logger ?? throw new ArgumentNullException(nameof(logger));
	private readonly IDiscordMessageUtils _discordMessageUtils = discordMessageUtils ?? throw new ArgumentNullException(nameof(discordMessageUtils));
	private readonly IAccountsRepository _accountRepository = lookups?.Accounts ?? throw new ArgumentNullException(nameof(lookups));
	private readonly IClansRepository _clanRepository = lookups.Clans;
	private readonly IMessageService _messageService = services?.Messages ?? throw new ArgumentNullException(nameof(services));
	private readonly IUserService _userService = services.Users;

	[Command("User")]
	[AllowEveryone]
	[Aliases("gebruiker", "speler")]
	[Description("Geeft info over een speler.\n-i --> op ID zoeken (zoekt ook buiten de discord server)\nAnders zoekt de bot op een deel van de bijnaam in deze server (ook op de clantag) of van de Discord-gebruikersnaam." +
		"\nBijvoorbeeld:`" + Constants.Prefix + "gebruiker naam` --> zoekt op naam, ook als de naam een getal is\n`" + Constants.Prefix + "gebruiker -i 123456789012345678` --> zoekt op Discord ID")]
	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	public Task Player(CommandContext ctx, params string[] optioneel_zoeken_op_id__zoekterm)
	{
		return HandlePlayer(new CommandContextWrapper(ctx), optioneel_zoeken_op_id__zoekterm);
	}

	public async Task HandlePlayer(IDiscordCommandContext ctx, params string[] optioneel_zoeken_op_id__zoekterm)
	{
		await RunCommandAsync(ctx, async caller =>
		{
			await _messageService.ConfirmCommandExecuting(ctx.Message);
			List<string> temp = GetSearchTermAndCondition(optioneel_zoeken_op_id__zoekterm);
			string searchTerm = temp[0];
			string conditie = temp[1];

			bool succeeded = searchTerm.ToLower().Contains('i')
				? await ShowDiscordUserById(ctx, caller, conditie)
				: await ShowMemberByName(ctx, caller, conditie);

			await ConfirmOutcome(ctx, succeeded);
		});
	}

	private async Task<bool> ShowDiscordUserById(IDiscordCommandContext ctx, IDiscordMember caller, string conditie)
	{
		if (!ulong.TryParse(conditie, out ulong id))
		{
			_logger.LogInformation("User not shown: ID {Id} is not a number.", conditie);
			await _messageService.SayMustBeNumber(ctx.Channel);
			return false;
		}

		bool found = false;
		bool error = false;

		try
		{
			// A member has a nickname, roles and a join date to show, which the Discord account does not have.
			object? user = await ctx.Guild.GetMemberAsync(id);
			user ??= await _discordClient.GetUserAsync(id);

			if (user != null)
			{
				await _userService.ShowMemberInfo(ctx.Channel, user);
				found = true;
			}
		}
		catch (NotFoundException ex)
		{
			_logger.LogDebug(ex, "Discord reported no user with ID {Id}.", id); // Reported as not found below.
		}
		catch (Exception ex)
		{
			error = true;
			_logger.LogError(ex, "Something went wrong while showing the memberInfo for ID {Id} in guild {GuildName}.", id, ctx.Guild.Name);
			await _messageService.SaySomethingWentWrong(ctx.Channel, caller, ctx.Guild.Name);
		}

		if (!found && !error)
		{
			_logger.LogInformation("User not shown: no Discord user with ID {Id}.", id);
			await _messageService.SayNoResults(ctx.Channel, "**Gebruiker met ID `" + conditie + "` kon niet gevonden worden!**");
		}

		return found;
	}

	/// <summary>
	/// Searches the nicknames on the server and <c>username#discriminator</c>. Members whose nickname matches come first, because
	/// members know each other by that name.
	/// </summary>
	private async Task<bool> ShowMemberByName(IDiscordCommandContext ctx, IDiscordMember caller, string conditie)
	{
		IReadOnlyCollection<IDiscordMember> members = await ctx.Guild.GetAllMembersAsync();
		List<IDiscordMember> foundMemberList = [.. members
			.Where(member => NicknameMatches(member) || (member.Username + "#" + member.Discriminator).Contains(conditie, StringComparison.OrdinalIgnoreCase))
			.OrderByDescending(NicknameMatches)];

		if (foundMemberList.Count > 1)
		{
			return await ChooseMember(ctx, foundMemberList, conditie);
		}
		else if (foundMemberList.Count == 1)
		{
			await _userService.ShowMemberInfo(ctx.Channel, foundMemberList[0]);
			return true;
		}
		else
		{
			_logger.LogInformation("User not shown: no match for {SearchTerm} among {MemberCount} members.", conditie, members.Count);
			await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**Gebruiker(**`" + conditie.Replace("\\", string.Empty) + "`**) kon niet gevonden worden! (In een lijst van " + members.Count + " gebruikers)**", MessageSeverity.Warning);
			return false;
		}

		bool NicknameMatches(IDiscordMember member)
		{
			return member.DisplayName.Contains(conditie, StringComparison.OrdinalIgnoreCase);
		}
	}

	/// <summary>
	/// Lets the caller choose one of several matching members, by typing a number or by clicking a number emoji.
	/// </summary>
	private async Task<bool> ChooseMember(IDiscordCommandContext ctx, List<IDiscordMember> foundMemberList, string conditie)
	{
		StringBuilder sbFound = new();

		for (int i = 0; i < foundMemberList.Count; i++)
		{
			IDiscordMember member = foundMemberList[i];
			// The whole nickname, not only the player name in it, because the search term can be in any part of it.
			sbFound.AppendLine($"{i + 1}. {InGameName.Format(member.DisplayName)} ({InGameName.Format(member.Username)}#{member.Discriminator})");
		}

		if (sbFound.Length >= 1024)
		{
			_logger.LogInformation("User not shown: too many matches ({MatchCount}) for {SearchTerm}.", foundMemberList.Count, conditie);
			await _messageService.SayBeMoreSpecific(ctx.Channel);
			return false;
		}

		IDiscordMessage? discMessage = await _messageService.SayMultipleResults(ctx.Channel, sbFound.ToString());
		IDiscordInteractivityExtension interactivity = ctx.Client.GetInteractivity();
		IDiscordInteractivityResult<IDiscordMessage> message = await interactivity.WaitForMessageAsync(x => x.Channel.Id == ctx.Channel.Id && x.Author.Id == ctx.User.Id);

		if (!message.TimedOut)
		{
			return await ShowMemberByNumber(ctx, foundMemberList, message.Result.Content);
		}

		return await ShowMemberByReaction(ctx, foundMemberList, discMessage, conditie);
	}

	private async Task<bool> ShowMemberByNumber(IDiscordCommandContext ctx, List<IDiscordMember> foundMemberList, string choice)
	{
		if (!int.TryParse(choice, out int number))
		{
			_logger.LogInformation("User not shown: choice {Choice} is not a number.", choice);
			await _messageService.SayMustBeNumber(ctx.Channel);
			return false;
		}

		if (number > 0 && number <= foundMemberList.Count)
		{
			await _userService.ShowMemberInfo(ctx.Channel, foundMemberList[number - 1]);
			return true;
		}

		_logger.LogInformation("User not shown: choice {Choice} is not in the list of {MatchCount} users.", number, foundMemberList.Count);

		if (number > foundMemberList.Count)
		{
			await _messageService.SayNumberTooBig(ctx.Channel);
		}
		else
		{
			await _messageService.SayNumberTooSmall(ctx.Channel);
		}

		return false;
	}

	/// <summary>
	/// When the caller did not type a number in time, the number emoji the caller clicked on the list is the choice.
	/// </summary>
	private async Task<bool> ShowMemberByReaction(IDiscordCommandContext ctx, List<IDiscordMember> foundMemberList, IDiscordMessage? discMessage, string conditie)
	{
		List<IDiscordEmoji> reacted = discMessage == null ? [] : await GetReactedNumberEmojis(ctx, discMessage);

		if (reacted.Count == 1)
		{
			int index = Emoj.GetIndex(_discordMessageUtils.GetEmojiAsString(reacted[0].Name));

			if (index > 0 && index <= foundMemberList.Count)
			{
				await _userService.ShowMemberInfo(ctx.Channel, foundMemberList[index - 1]);
				return true;
			}

			_logger.LogInformation("User not shown: the clicked emoji is not one of the {MatchCount} options.", foundMemberList.Count);
			await ctx.Channel.SendMessageAsync(MessageStyle.CreateEmbed(MessageSeverity.Warning, "**Dat was geen van de optionele emoji's!**"));
		}
		else if (reacted.Count > 1)
		{
			_logger.LogInformation("User not shown: {ReactionCount} emojis clicked instead of 1.", reacted.Count);
			await ctx.Channel.SendMessageAsync(MessageStyle.CreateEmbed(MessageSeverity.Warning, "**Je mocht maar 1 reactie geven!**"));
		}
		else
		{
			_logger.LogInformation("User not shown: no choice made from {MatchCount} matches for {SearchTerm}.", foundMemberList.Count, conditie);
			await _messageService.SayNoResponse(ctx.Channel);
		}

		return false;
	}

	private async Task<List<IDiscordEmoji>> GetReactedNumberEmojis(IDiscordCommandContext ctx, IDiscordMessage discMessage)
	{
		List<IDiscordEmoji> reacted = [];

		for (int i = 1; i <= 10; i++)
		{
			IDiscordEmoji? emoji = _discordMessageUtils.GetDiscordEmoji(Emoj.GetName(i));

			if (emoji != null)
			{
				IReadOnlyList<IDiscordUser> users = await discMessage.GetReactionsAsync(emoji);
				reacted.AddRange(from IDiscordUser user in users
								 where user.Id.Equals(ctx.User.Id)
								 select emoji);
			}
		}

		return reacted;
	}

	[Command("UserList")]
	[AllowEveryone]
	[Aliases("gebruikerslijst", "gl")]
	[Description("Geeft alle members van de server als format: username#discriminator.\n-u --> username\n-d --> discriminator\n-n --> nickname\n-! --> not\n-b --> geeft bijnamen ipv standaard format (enkel voor de weergave, niet voor de filtering)\n-o --> sorteert op datum van creatie van WarGaming account (de niet gevonden accounts sorteert ie alfabetisch)\n-c --> sorteert op clanjoindatum (de niet gevonden accounts sorteert ie alfabetisch)"
	+ "Bijvoorbeeld:\n`" + Constants.Prefix + "gl -n [NLBE]` --> geeft alle leden waarbij \"[NLBE]\" in de bijnaam voorkomt (die dus de NLBE rol hebben)\n" +
		"`" + Constants.Prefix + "gl -n!u [NLBE]` --> geeft de gebruikers waarbij \"[NLBE]\" niet in de gebruikersnaam voorkomt maar wel in de bijnaam\n" +
		"`" + Constants.Prefix + "gl -!n [NLBE` --> geeft alle leden waarbij \"[NLBE\" niet in de bijnaam voorkomt (dus de personen die niet in een NLBE clan zitten)\n" +
		"`" + Constants.Prefix + "gl -d 98` --> geeft alle leden waarbij de discriminator \"98\" bevat\n" +
		"`" + Constants.Prefix + "gl -nu [NLBE]` --> geeft alle leden waarvan zowel de gebruikersnaam als de bijnaam \"[NLBE]\" bevat\n" +
		"`" + Constants.Prefix + "gl -!nu [NLBE]` --> geeft de leden waarbij \"[NLBE]\" noch in de gebruikersnaam noch in de bijnaam voorkomt" +
		"`" + Constants.Prefix + "gl -on [NLBE]` --> geeft de leden waarbij \"[NLBE]\" in de bijnaam voorkomt en sorteert dit op de creatie van het WG account")]
	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	public Task PlayerList(CommandContext ctx, params string[] optioneel_optie_met_als_default_ud__waarde)
	{
		return HandlePlayerList(new CommandContextWrapper(ctx), optioneel_optie_met_als_default_ud__waarde);
	}

	internal async Task HandlePlayerList(IDiscordCommandContext ctx, params string[] optioneel_optie_met_als_default_ud__waarde)
	{
		await RunCommandAsync(ctx, async caller =>
		{
			await _messageService.ConfirmCommandExecuting(ctx.Message);
			const int COLUMNS = 3;
			List<string> temp = GetSearchTermAndCondition(optioneel_optie_met_als_default_ud__waarde);
			bool optionGiven = temp[0] != string.Empty;
			string searchTerm = optionGiven ? temp[0] : "ud";
			string conditie = temp[1].Split('*')[0];

			if (optionGiven && !IsValidUserListOption(searchTerm))
			{
				_logger.LogInformation("User list not shown: option {Option} does not exist.", searchTerm);
				await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**Oei! De parameter waarop gezocht moet worden (`" + searchTerm + "`) bestaat niet!**", MessageSeverity.Warning);
				await _messageService.ConfirmCommandFailed(ctx.Message);
				return;
			}

			IReadOnlyCollection<IDiscordMember> members = await ctx.Guild.GetAllMembersAsync();
			List<IDiscordMember> memberList = [.. members.Where(member => MatchesUserListFilter(member, searchTerm, conditie, optionGiven))];
			bool usersFound = memberList.Count > 0;
			(memberList, string sortedBy) = await SortUserListAsync(ctx, caller, memberList, searchTerm);

			int amountOfMembers = memberList.Count;
			List<EmbedField> embedFields = amountOfMembers > 0 ? _userService.ListInMemberEmbed(COLUMNS, memberList, searchTerm) : [];

			EmbedOptions embedOptions = new()
			{
				Title = "Gebruikerslijst [" + ctx.Guild.Name.AdaptToChat() + ": " + members.Count + "] (Gevonden: " + amountOfMembers + ") " + "(Gesorteerd: " + sortedBy + ")",
				Description = usersFound ? string.Empty : "Geen gebruikers gevonden die voldoen aan de zoekterm!",
				Fields = usersFound ? embedFields : [],
				Severity = usersFound ? MessageSeverity.Information : MessageSeverity.Warning
			};
			await _messageService.CreateEmbed(ctx.Channel, embedOptions);
			_logger.LogInformation("User list shown: {MatchCount} of {MemberCount} members match {Condition} (option {Option}).", amountOfMembers, members.Count, conditie, searchTerm);
			await _messageService.ConfirmCommandExecuted(ctx.Message);
		});
	}

	/// <summary>
	/// Sorts the user list by the creation date of the WoTB account (<c>o</c>), the clan join date (<c>c</c>) or alphabetically,
	/// by nickname when the option contains <c>b</c> and by username otherwise.
	/// </summary>
	private async Task<(List<IDiscordMember> Members, string SortedBy)> SortUserListAsync(IDiscordCommandContext ctx, IDiscordMember caller, List<IDiscordMember> memberList, string searchTerm)
	{
		bool byNickname = searchTerm.Contains('b');

		if (searchTerm.Contains('o') || searchTerm.Contains('c'))
		{
			bool byAccountCreation = searchTerm.Contains('o');
			return (await SortByAccountDateAsync(ctx, caller, memberList, byAccountCreation, byNickname), byAccountCreation ? "Creatie WG account" : "Clanjoindatum");
		}

		return (byNickname ? [.. memberList.OrderBy(p => p.DisplayName)] : [.. memberList.OrderBy(p => p.Username)], "alfabetisch");
	}

	/// <summary>
	/// An option of <c>nlbe userlist</c> starts with <c>-</c> and only uses the letters the help describes.
	/// </summary>
	private static bool IsValidUserListOption(string option)
	{
		const string AllowedLetters = "udnboc!";
		string letters = option.TrimStart('-');
		return option.StartsWith('-') && letters.Length > 0 && letters.All(c => AllowedLetters.Contains(char.ToLowerInvariant(c)));
	}

	/// <summary>
	/// Without an option the search term must occur in <c>username#discriminator</c>. With an option it must occur in every field it
	/// names (<c>u</c> username, <c>d</c> discriminator, <c>n</c> nickname); after <c>!</c> it must not occur in the fields that follow.
	/// </summary>
	private static bool MatchesUserListFilter(IDiscordMember member, string option, string condition, bool optionGiven)
	{
		if (!optionGiven)
		{
			return (member.Username + "#" + member.Discriminator).Contains(condition, StringComparison.OrdinalIgnoreCase);
		}

		bool negate = false;

		foreach (char letter in option.TrimStart('-').ToLowerInvariant())
		{
			string? field = letter switch
			{
				'u' => member.Username,
				'd' => member.Discriminator,
				'n' => member.DisplayName,
				_ => null
			};

			if (letter == '!')
			{
				negate = true;
			}
			else if (field != null && field.Contains(condition, StringComparison.OrdinalIgnoreCase) == negate)
			{
				return false;
			}
		}

		return true;
	}

	/// <summary>
	/// Sorts members by the creation date of their WoTB account or the date they joined their clan, most recent first. Members whose
	/// account or date is not found follow alphabetically.
	/// </summary>
	private async Task<List<IDiscordMember>> SortByAccountDateAsync(IDiscordCommandContext ctx, IDiscordMember caller, List<IDiscordMember> memberList, bool byAccountCreation, bool byNickname)
	{
		List<(DateTime Date, IDiscordMember Member)> dated = [];
		List<IDiscordMember> dateNotFound = [];

		foreach (IDiscordMember member in memberList)
		{
			DateTime? date = await GetAccountDateAsync(ctx, caller, member, byAccountCreation);

			if (date.HasValue)
			{
				dated.Add((date.Value, member));
			}
			else
			{
				dateNotFound.Add(member);
			}
		}

		IEnumerable<IDiscordMember> notFoundSorted = byNickname ? dateNotFound.OrderBy(p => p.DisplayName) : dateNotFound.OrderBy(p => p.Username);
		return [.. dated.OrderByDescending(item => item.Date).Select(item => item.Member), .. notFoundSorted];
	}

	private async Task<DateTime?> GetAccountDateAsync(IDiscordCommandContext ctx, IDiscordMember caller, IDiscordMember member, bool byAccountCreation)
	{
		string playerName = UserService.SplitClanTag(member.DisplayName).PlayerName;
		IReadOnlyList<WotbAccountListItem> searchResults = await _accountRepository.SearchByNameAsync(SearchType.Exact, playerName);
		WotbAccountListItem? account = searchResults.FirstOrDefault(result => string.Equals(result.Nickname, playerName, StringComparison.OrdinalIgnoreCase));

		if (account == null)
		{
			return null;
		}

		try
		{
			if (byAccountCreation)
			{
				WotbAccountInfo? accountInfo = await _accountRepository.GetByIdAsync(account.AccountId);
				return accountInfo?.CreatedAt;
			}

			WotbAccountClanInfo? accountClanInfo = await _clanRepository.GetAccountClanInfoAsync(account.AccountId);
			return accountClanInfo?.JoinedAt;
		}
		catch (Exception ex)
		{
			_logger.LogWarning(ex, "Could not load the account details of {PlayerName} ({AccountId}) for the user list.", account.Nickname, account.AccountId);
			await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**Kon gegevens niet nakijken bij **`" + account.Nickname.Replace("\\", string.Empty) + "`** met als ID **`" + account.AccountId + "`", MessageSeverity.Error);
			return null;
		}
	}

	[Command("PlayerInfo")]
	[AllowEveryone]
	[Aliases("spelerinfo", "si")]
	[Description("Geeft wotb info van een account.\n-i --> zoekt op spelerID")]
	[ExcludeFromCodeCoverage(Justification = "Not testable due to DSharpPlus limitations.")]
	public Task PlayerInfo(CommandContext ctx, params string[] optioneel_zoeken_op_ID__ign_naam)
	{
		return HandlePlayerInfo(new CommandContextWrapper(ctx), optioneel_zoeken_op_ID__ign_naam);
	}

	internal async Task HandlePlayerInfo(IDiscordCommandContext ctx, params string[] optioneel_zoeken_op_ID__ign_naam)
	{
		await RunCommandAsync(ctx, async caller =>
		{
			await _messageService.ConfirmCommandExecuting(ctx.Message);
			// -i --> zoek op ID
			List<string> temp = GetSearchTermAndCondition(optioneel_zoeken_op_ID__ign_naam);
			string searchTerm = temp[0];
			string conditie = temp[1];

			bool succeeded = searchTerm.Contains('i')
				? await ShowPlayerById(ctx, caller, conditie)
				: await _userService.SearchPlayer(ctx.Channel, caller, ctx.User, ctx.Guild.Name, conditie) != null;
			await ConfirmOutcome(ctx, succeeded);
		});
	}

	private async Task<bool> ShowPlayerById(IDiscordCommandContext ctx, IDiscordMember caller, string conditie)
	{
		if (!long.TryParse(conditie, out long id))
		{
			_logger.LogInformation("Player info not shown: {Id} is not an ID.", conditie);
			await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**Geef een ID!**", MessageSeverity.Warning);
			return false;
		}

		try
		{
			WotbAccountInfo? account = await _accountRepository.GetByIdAsync(id);
			if (account == null)
			{
				_logger.LogInformation("Player info not shown: no player with ID {Id}.", id);
				await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**GebruikersID (`" + id + "`) kon niet gevonden worden!**", MessageSeverity.Warning);
				return false;
			}

			await _userService.ShowMemberInfo(ctx.Channel, account);
			return true;
		}
		catch (Exception ex)
		{
			await _messageService.SendMessage(ctx.Channel, caller, ctx.Guild.Name, "**GebruikersID (`" + id + "`) kon niet gevonden worden!**", MessageSeverity.Error);
			_logger.LogError(ex, "User with ID {Id} could not be found or loaded.", id);
			return false;
		}
	}
}
