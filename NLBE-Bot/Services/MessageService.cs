namespace NLBE_Bot.Services;

using DSharpPlus.Entities;
using Microsoft.Extensions.Logging;
using NLBE_Bot.Helpers;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Models;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using WorldOfTanksBlitzApi.Models;

internal class MessageService(IDiscordClient discordClient, ILogger<MessageService> logger, IDiscordMessageUtils discordMessageUtils,
								IMapService mapService, ITankCardService tankCardService) : IMessageService
{
	private readonly IDiscordClient _discordClient = discordClient ?? throw new ArgumentNullException(nameof(discordClient));
	private readonly ILogger<MessageService> _logger = logger ?? throw new ArgumentNullException(nameof(logger));
	private readonly IDiscordMessageUtils _discordMessageUtils = discordMessageUtils ?? throw new ArgumentNullException(nameof(discordMessageUtils));
	/// <summary>
	/// How to answer a list of choices (see <see cref="WaitForReply"/>).
	/// </summary>
	internal const string ChooseFromListInstruction = "Typ het nummer of de naam uit de lijst.";

	private const string EmbedNotSentTemplate = "Could not send the embedded message {Title} to channel {ChannelName}.";

	private readonly IMapService _mapService = mapService ?? throw new ArgumentNullException(nameof(mapService));
	private readonly ITankCardService _tankCardService = tankCardService ?? throw new ArgumentNullException(nameof(tankCardService));

	public async Task<IDiscordMessage?> SendMessage(IDiscordChannel channel, IDiscordMember? member, string guildName, string message, MessageSeverity severity)
	{
		try
		{
			// These are answers to a member, which can repeat what they typed; none of them has to notify anyone.
			return await channel.SendMessageAsync(MessageStyle.CreateEmbed(severity, message.WithoutMentions()));
		}
		catch (Exception ex)
		{
			_logger.LogError(ex, "Could not send message to channel {ChannelName} in guild {GuildName}: {Message}", channel.Name, guildName, message);

			if (ex.Message.Contains("unauthorized", StringComparison.CurrentCultureIgnoreCase))
			{
				await SayBotNotAuthorized(channel);
			}
			else
			{
				await SayTooManyCharacters(channel);
			}

			if (member != null)
			{
				await SendPrivateMessage(member, guildName, message);
			}
		}

		return null;
	}

	public async Task<IDiscordMessage?> SendPrivateMessage(IDiscordMember member, string guildName, string message)
	{
		try
		{
			return await member.SendMessageAsync(message);
		}
		catch (Exception ex)
		{
			_logger.LogError(ex, "Could not send private message to member {MemberName} in guild {GuildName}: {Message}", member.DisplayName, guildName, message);
		}

		return null;
	}

	public async Task<IDiscordMessage?> SayCannotBePlayedAt(IDiscordChannel channel, IDiscordMember member, string guildName, string roomType)
	{
		// An unknown room type has no name (the Hall of Fame logs its number, so it can be added to WotInspectorBattle.RoomTypeAsString).
		string room = roomType.Length == 0 ? "dit type room" : "een " + roomType + " room";
		return await SendMessage(channel, member, guildName, "**De battle mag niet in " + room + " gespeeld zijn!**", MessageSeverity.Warning);
	}

	public async Task SaySomethingWentWrong(IDiscordChannel channel, IDiscordMember member, string guildName)
	{
		await SendMessage(channel, member, guildName, "**Er ging iets mis, probeer het opnieuw!**", MessageSeverity.Error);
	}

	public Task<IDiscordMessage?> SaySomethingWentWrong(IDiscordChannel channel, IDiscordMember member, string guildName, string text, MessageSeverity severity)
	{
		return SendMessage(channel, member, guildName, text, severity);
	}

	public async Task SayWrongAttachments(IDiscordChannel channel, IDiscordMember member, string guildName)
	{
		await SendMessage(channel, member, guildName, "**Geen bruikbare documenten in de bijlage gevonden!**", MessageSeverity.Warning);
	}

	public async Task SayNoAttachments(IDiscordChannel channel, IDiscordMember member, string guildName)
	{
		await SendMessage(channel, member, guildName, "**Geen documenten in de bijlage gevonden!**", MessageSeverity.Warning);
	}
	public async Task SayNoResponse(IDiscordChannel channel)
	{
		await channel.SendMessageAsync(MessageStyle.CreateEmbed(MessageSeverity.Warning, "`Time-out: Geen antwoord.`"));
	}
	public async Task SayNoResponse(IDiscordChannel channel, IDiscordMember member, string guildName)
	{
		await SendMessage(channel, member, guildName, "`Time-out: Geen antwoord.`", MessageSeverity.Warning);
	}

	public async Task SayMustBeNumber(IDiscordChannel channel)
	{
		await channel.SendMessageAsync(MessageStyle.CreateEmbed(MessageSeverity.Warning, "**Je moest een cijfer geven!**"));
	}

	public async Task SayNumberTooSmall(IDiscordChannel channel)
	{
		await channel.SendMessageAsync(MessageStyle.CreateEmbed(MessageSeverity.Warning, "**Dat cijfer was te klein!**"));
	}

	public async Task SayNumberTooBig(IDiscordChannel channel)
	{
		await channel.SendMessageAsync(MessageStyle.CreateEmbed(MessageSeverity.Warning, "**Dat cijfer was te groot!**"));
	}

	public async Task SayBeMoreSpecific(IDiscordChannel channel)
	{
		EmbedOptions embedOptions = new()
		{
			Title = "Wees specifieker",
			Description = "Er waren te veel resultaten, probeer iets specifieker te zijn!",
			Severity = MessageSeverity.Warning,
		};
		await CreateEmbed(channel, embedOptions);
	}

	public Task<IDiscordMessage?> SayMultipleResults(IDiscordChannel channel, string description)
	{
		return SendStandardEmbedAsync(channel, MessageSeverity.Information, "Meerdere resultaten gevonden", description.AdaptToChat());
	}

	public async Task SayNoResults(IDiscordChannel channel, string description)
	{
		await SendStandardEmbedAsync(channel, MessageSeverity.Warning, "Geen resultaten gevonden", description.Replace('_', '▁'));
	}

	public async Task SayTheUserIsNotAllowed(IDiscordChannel channel)
	{
		await SendStandardEmbedAsync(channel, MessageSeverity.Warning, "Geen toegang", ":raised_back_of_hand: Je hebt onvoldoende rechten om dit commando uit te voeren!");
	}

	public async Task SayBotNotAuthorized(IDiscordChannel channel)
	{
		await SendStandardEmbedAsync(channel, MessageSeverity.Warning, "Onvoldoende rechten", ":raised_back_of_hand: De bot heeft onvoldoende rechten om dit uit te voeren!");
	}

	public async Task SayTooManyCharacters(IDiscordChannel channel)
	{
		await SendStandardEmbedAsync(channel, MessageSeverity.Error, "Onvoldoende rechten", ":raised_back_of_hand: Er zaten te veel characters in het bericht dat de bot wilde verzenden!");
	}

	/// <summary>
	/// Sends an embed with a title. A failure is logged with the title and the channel, so the Say* helpers can be told apart.
	/// </summary>
	private async Task<IDiscordMessage?> SendStandardEmbedAsync(IDiscordChannel channel, MessageSeverity severity, string title, string description)
	{
		try
		{
			return await channel.SendMessageAsync(MessageStyle.CreateEmbed(severity, title, description));
		}
		catch (Exception ex)
		{
			_logger.LogError(ex, EmbedNotSentTemplate, title, channel.Name);
		}

		return null;
	}

	public Task<IDiscordMessage> SayReplayNotWorthy(IDiscordChannel channel, WotInspectorBattle battle, string extraDescription, IDiscordMessage lastCreatedDiscordMessage)
	{
		string description = "De statistieken van deze replay waren onvoldoende om in de Hall Of Fame te komen te staan!\n\n"
							 + extraDescription;
		return SendReplayMessage(channel, battle, "Helaas...", description, lastCreatedDiscordMessage);
	}

	public Task<IDiscordMessage> SayReplayIsWorthy(IDiscordChannel channel, WotInspectorBattle battle, string extraDescription, int position, string vehicleName, IDiscordMessage lastCreatedDiscordMessage)
	{
		// No ": " in the first line: ReplayResultParser reads the "key: value" lines of this message to restore the Hall of Fame.
		string description = $"Je replay staat op **plaats {position}** in de Hall Of Fame van de {vehicleName}!\n\n"
							 + extraDescription;
		return SendReplayMessage(channel, battle, "Hoera! :trophy:", description, lastCreatedDiscordMessage);
	}

	public async Task<int> WaitForReply(IDiscordChannel channel, IDiscordUser user, string description, IReadOnlyList<string> names)
	{
		IDiscordMessage? discMessage = await SayMultipleResults(channel, description + "\n" + ChooseFromListInstruction);
		IDiscordInteractivityExtension interactivity = _discordClient.GetInteractivity();
		// Compare IDs: the wrappers are created on every access, so they are never the same objects.
		IDiscordInteractivityResult<IDiscordMessage> message = await interactivity.WaitForMessageAsync(x => x.Channel?.Id == channel.Id && x.Author?.Id == user.Id);
		int choice;

		if (!message.TimedOut)
		{
			choice = await ChooseFromAnswerAsync(channel, message.Result.Content?.Trim() ?? string.Empty, names);
		}
		else if (discMessage != null)
		{
			choice = await ChooseFromReactionsAsync(channel, user, discMessage, names.Count);
		}
		else
		{
			await SayNoResponse(channel);
			choice = -1;
		}

		if (choice < 0)
		{
			_logger.LogInformation("{Username} made no valid choice from a list of {Count} option(s).", user.Username, names.Count);
		}
		else
		{
			_logger.LogDebug("{Username} chose option {Choice} of {Count}.", user.Username, choice + 1, names.Count);
		}

		return choice;
	}

	/// <summary>
	/// Reads a typed answer: the number of an option, or its name.
	/// </summary>
	/// <returns>The zero-based index of the chosen option, or -1 when the answer is not in the list.</returns>
	private async Task<int> ChooseFromAnswerAsync(IDiscordChannel channel, string answer, IReadOnlyList<string> names)
	{
		if (!int.TryParse(answer, NumberStyles.Integer, CultureInfo.InvariantCulture, out int number))
		{
			int index = names.ToList().FindIndex(name => string.Equals(name, answer, StringComparison.OrdinalIgnoreCase));

			if (index < 0)
			{
				await channel.SendMessageAsync(MessageStyle.CreateEmbed(MessageSeverity.Warning, "**Dat staat niet in de lijst!** " + ChooseFromListInstruction));
			}

			return index;
		}

		if (number > names.Count)
		{
			await SayNumberTooBig(channel);
			return -1;
		}

		if (number < 1)
		{
			await SayNumberTooSmall(channel);
			return -1;
		}

		return number - 1;
	}

	/// <summary>
	/// Reads the choice from the number emoji the user reacted with on the list, used when they typed no answer in time.
	/// </summary>
	/// <returns>The zero-based index of the chosen option, or -1 without exactly one valid reaction.</returns>
	private async Task<int> ChooseFromReactionsAsync(IDiscordChannel channel, IDiscordUser user, IDiscordMessage listMessage, int count)
	{
		List<IDiscordEmoji> reacted = [];

		for (int i = 1; i <= 10; i++)
		{
			IDiscordEmoji? emoji = _discordMessageUtils.GetDiscordEmoji(Emoj.GetName(i));

			if (emoji != null)
			{
				IReadOnlyList<IDiscordUser> users = await listMessage.GetReactionsAsync(emoji);
				reacted.AddRange(users.Where(reactingUser => reactingUser.Id.Equals(user.Id)).Select(_ => emoji));
			}
		}

		_logger.LogDebug("Reacted count: {Count}", reacted.Count);

		if (reacted.Count > 1)
		{
			await channel.SendMessageAsync(MessageStyle.CreateEmbed(MessageSeverity.Warning, "**Je mocht maar 1 reactie geven!**"));
			return -1;
		}

		if (reacted.Count == 0)
		{
			await SayNoResponse(channel);
			return -1;
		}

		int index = Emoj.GetIndex(_discordMessageUtils.GetEmojiAsString(reacted[0].Name));

		_logger.LogDebug("Index: {Index}", index);

		if (index > 0 && index <= count)
		{
			return index - 1;
		}

		await channel.SendMessageAsync(MessageStyle.CreateEmbed(MessageSeverity.Warning, "**Dat was geen van de optionele emoji's!**"));
		return -1;
	}

	public async Task<string?> AskQuestion(IDiscordChannel channel, IDiscordUser user, string question, TimeSpan timeout, MessageSeverity severity)
	{
		channel = channel ?? throw new ArgumentNullException(nameof(channel));

		await channel.SendMessageAsync(user.Mention, MessageStyle.CreateEmbed(severity, question));
		return await WaitForAnswer(channel, user, timeout);
	}

	public async Task<string?> WaitForAnswer(IDiscordChannel channel, IDiscordUser user, TimeSpan timeout)
	{
		channel = channel ?? throw new ArgumentNullException(nameof(channel));

		IDiscordInteractivityResult<IDiscordMessage> message = await channel.GetNextMessageAsync(user, timeout);

		if (message.TimedOut)
		{
			_logger.LogDebug("{Username} did not answer the question in channel {ChannelName} within {Timeout}.", user.Username, channel.Name, timeout);
			return null;
		}

		return message.Result.Content;
	}

	public async Task ConfirmCommandExecuting(IDiscordMessage message)
	{
		await Task.Delay(875);
		await message.CreateReactionAsync(_discordMessageUtils.GetDiscordEmoji(Constants.IN_PROGRESS_REACTION)!);
	}

	public async Task ConfirmCommandExecuted(IDiscordMessage message)
	{
		await Task.Delay(875);
		await message.DeleteReactionsEmojiAsync(_discordMessageUtils.GetDiscordEmoji(Constants.IN_PROGRESS_REACTION)!);
		await Task.Delay(875);
		await message.CreateReactionAsync(_discordMessageUtils.GetDiscordEmoji(Constants.ACTION_COMPLETED_REACTION)!);
	}

	public async Task ConfirmCommandFailed(IDiscordMessage message)
	{
		await Task.Delay(875);
		await message.DeleteReactionsEmojiAsync(_discordMessageUtils.GetDiscordEmoji(Constants.IN_PROGRESS_REACTION)!);
		await Task.Delay(875);
		await message.CreateReactionAsync(_discordMessageUtils.GetDiscordEmoji(Constants.ERROR_REACTION)!);
	}

	public IDiscordEmbed CreateStandardEmbed(string title, string description, DiscordColor color)
	{
		return new DiscordEmbedWrapper(new DiscordEmbedBuilder
		{
			Title = title,
			Description = description,
			Color = color
		}.Build());
	}

	public virtual async Task<IDiscordMessage> CreateEmbed(IDiscordChannel channel, EmbedOptions options, IDiscordMessage? lastCreatedDiscordMessage = null)
	{
		IDiscordEmbed embed = BuildEmbed(options);

		IDiscordMessage theMessage = options.IsForReplay && lastCreatedDiscordMessage != null
			? await lastCreatedDiscordMessage.RespondAsync(options.Content, embed)
			: await _discordClient.SendMessageAsync(channel, options.Content, embed);

		if (options.Emojis != null)
		{
			foreach (IDiscordEmoji anEmoji in options.Emojis)
			{
				await theMessage.CreateReactionAsync(anEmoji);
			}
		}

		return theMessage;
	}

	private DiscordEmbedWrapper BuildEmbed(EmbedOptions options)
	{
		DiscordEmbedBuilder newDiscEmbedBuilder = new()
		{
			Color = MessageStyle.GetColor(options.Severity),
			Title = MessageStyle.AddSymbol(options.Severity, options.Title),
			Description = options.Description
		};

		if (!string.IsNullOrEmpty(options.Thumbnail))
		{
			newDiscEmbedBuilder.WithThumbnail(options.Thumbnail);
		}
		if (options.Author != null)
		{
			newDiscEmbedBuilder.Author = options.Author;
		}

		if (!string.IsNullOrEmpty(options.ImageUrl))
		{
			newDiscEmbedBuilder.ImageUrl = options.ImageUrl;
		}

		AddTankPicture(newDiscEmbedBuilder, options.TankId);

		foreach (EmbedField field in options.Fields?.Where(field => field.Value.Length > 0) ?? [])
		{
			newDiscEmbedBuilder.AddField(field.Name, field.Value, field.Inline);
		}
		if (!string.IsNullOrEmpty(options.Footer))
		{
			DiscordEmbedBuilder.EmbedFooter embedFooter = new()
			{
				Text = options.Footer
			};
			newDiscEmbedBuilder.Footer = embedFooter;
		}

		return new DiscordEmbedWrapper(newDiscEmbedBuilder.Build());
	}

	/// <summary>
	/// Shows the picture of the tank of a replay below the text; the thumbnail is the picture of the map. This is the only place
	/// that decides where it goes.
	/// </summary>
	private void AddTankPicture(DiscordEmbedBuilder builder, long tankId)
	{
		string imageUrl = _tankCardService.GetImageUrl(tankId);

		if (!string.IsNullOrEmpty(imageUrl))
		{
			builder.ImageUrl = imageUrl;
		}
	}

	private async Task<IDiscordMessage> SendReplayMessage(IDiscordChannel channel, WotInspectorBattle battle, string title, string description, IDiscordMessage? lastCreatedDiscordMessage)
	{
		DiscordEmbedBuilder embedBuilder = new()
		{
			Color = MessageStyle.GetColor(MessageSeverity.Information),
			Title = title,
			Description = description
		};

		Dictionary<string, MapInfo> maps = await _mapService.GetAllMaps();
		maps.TryGetValue(battle.MapId.ToString(), out MapInfo? map);

		if (!string.IsNullOrEmpty(map?.ImageUrl))
		{
			embedBuilder.Thumbnail = new()
			{
				Url = map.ImageUrl
			};
		}

		AddTankPicture(embedBuilder, battle.VehicleDescr);
		IDiscordEmbed embed = new DiscordEmbedWrapper(embedBuilder.Build());

		return lastCreatedDiscordMessage != null
			? await lastCreatedDiscordMessage.RespondAsync(embed)
			: await channel.SendMessageAsync(embed);
	}
}
