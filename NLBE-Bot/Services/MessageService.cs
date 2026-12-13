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
								IMapService mapService) : IMessageService
{
	private readonly IDiscordClient _discordClient = discordClient ?? throw new ArgumentNullException(nameof(discordClient));
	private readonly ILogger<MessageService> _logger = logger ?? throw new ArgumentNullException(nameof(logger));
	private readonly IDiscordMessageUtils _discordMessageUtils = discordMessageUtils ?? throw new ArgumentNullException(nameof(discordMessageUtils));
	/// <summary>
	/// How to answer a list of choices (see <see cref="WaitForReply"/>).
	/// </summary>
	internal const string ChooseFromListInstruction = "Typ het nummer of de naam uit de lijst.";

	private readonly IMapService _mapService = mapService ?? throw new ArgumentNullException(nameof(mapService));

	public async Task<IDiscordMessage?> SendMessage(IDiscordChannel channel, IDiscordMember? member, string guildName, string message)
	{
		try
		{
			return await channel.SendMessageAsync(message);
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
		return await SendMessage(channel, member, guildName, "**De battle mag niet in " + room + " gespeeld zijn!**");
	}

	public async Task SaySomethingWentWrong(IDiscordChannel channel, IDiscordMember member, string guildName)
	{
		await SendMessage(channel, member, guildName, "**Er ging iets mis, probeer het opnieuw!**");
	}

	public Task<IDiscordMessage?> SaySomethingWentWrong(IDiscordChannel channel, IDiscordMember member, string guildName, string text)
	{
		return SendMessage(channel, member, guildName, text);
	}

	public async Task SayWrongAttachments(IDiscordChannel channel, IDiscordMember member, string guildName)
	{
		await SendMessage(channel, member, guildName, "**Geen bruikbare documenten in de bijlage gevonden!**");
	}

	public async Task SayNoAttachments(IDiscordChannel channel, IDiscordMember member, string guildName)
	{
		await SendMessage(channel, member, guildName, "**Geen documenten in de bijlage gevonden!**");
	}
	public async Task SayNoResponse(IDiscordChannel channel)
	{
		await channel.SendMessageAsync("`Time-out: Geen antwoord.`");
	}
	public async Task SayNoResponse(IDiscordChannel channel, IDiscordMember member, string guildName)
	{
		await SendMessage(channel, member, guildName, "`Time-out: Geen antwoord.`");
	}

	public async Task SayMustBeNumber(IDiscordChannel channel)
	{
		await channel.SendMessageAsync("**Je moest een cijfer geven!**");
	}

	public async Task SayNumberTooSmall(IDiscordChannel channel)
	{
		await channel.SendMessageAsync("**Dat cijfer was te klein!**");
	}

	public async Task SayNumberTooBig(IDiscordChannel channel)
	{
		await channel.SendMessageAsync("**Dat cijfer was te groot!**");
	}

	public async Task SayBeMoreSpecific(IDiscordChannel channel)
	{
		EmbedOptions embedOptions = new()
		{
			Title = "Wees specifieker",
			Description = "Er waren te veel resultaten, probeer iets specifieker te zijn!",
		};
		await CreateEmbed(channel, embedOptions);
	}

	public async Task<IDiscordMessage?> SayMultipleResults(IDiscordChannel channel, string description)
	{
		try
		{
			IDiscordEmbed embed = CreateStandardEmbed("Meerdere resultaten gevonden", description.AdaptToChat(), DiscordColor.Red);
			return await channel.SendMessageAsync(embed);
		}
		catch (Exception ex)
		{
			_logger.LogError(ex, "Something went wrong while trying to send an embedded message.");
		}

		return null;
	}

	public async Task SayNoResults(IDiscordChannel channel, string description)
	{
		try
		{
			IDiscordEmbed embed = CreateStandardEmbed("Geen resultaten gevonden", description.Replace('_', '▁'), DiscordColor.Red);
			await channel.SendMessageAsync(embed);
		}
		catch (Exception ex)
		{
			_logger.LogError(ex, "Something went wrong while trying to send an embedded message.");
		}
	}

	public async Task SayTheUserIsNotAllowed(IDiscordChannel channel)
	{
		try
		{
			IDiscordEmbed embed = CreateStandardEmbed("Geen toegang", ":raised_back_of_hand: Je hebt onvoldoende rechten om dit commando uit te voeren!", DiscordColor.Red);
			await channel.SendMessageAsync(embed);
		}
		catch (Exception ex)
		{
			_logger.LogError(ex, "Something went wrong while trying to send an embedded message.");
		}
	}

	public async Task SayBotNotAuthorized(IDiscordChannel channel)
	{
		try
		{
			IDiscordEmbed embed = CreateStandardEmbed("Onvoldoende rechten", ":raised_back_of_hand: De bot heeft onvoldoende rechten om dit uit te voeren!", DiscordColor.Red);
			await channel.SendMessageAsync(embed);
		}
		catch (Exception ex)
		{
			_logger.LogError(ex, "Something went wrong while trying to send an embedded message.");
		}
	}

	public async Task SayTooManyCharacters(IDiscordChannel channel)
	{
		try
		{
			IDiscordEmbed embed = CreateStandardEmbed("Onvoldoende rechten", ":raised_back_of_hand: Er zaten te veel characters in het bericht dat de bot wilde verzenden!", DiscordColor.Red);
			await channel.SendMessageAsync(embed);
		}
		catch (Exception ex)
		{
			_logger.LogError(ex, "Something went wrong while trying to send an embedded message.");
		}
	}

	public Task<IDiscordMessage> SayReplayNotWorthy(IDiscordChannel channel, WotInspectorBattle battle, string extraDescription, IDiscordMessage lastCreatedDiscordMessage)
	{
		string description = "De statistieken van deze replay waren onvoldoende om in de Hall Of Fame te komen te staan!\n\n"
							 + extraDescription;
		return SendReplayMessage(channel, battle, "Helaas...", description, lastCreatedDiscordMessage);
	}

	public Task<IDiscordMessage> SayReplayIsWorthy(IDiscordChannel channel, WotInspectorBattle battle, string extraDescription, int position, IDiscordMessage lastCreatedDiscordMessage)
	{
		string description = "Je replay heeft een plaatsje gekregen in onze Hall Of Fame!\n\n"
							 + extraDescription;
		return SendReplayMessage(channel, battle, "Hoera! :trophy:", description, lastCreatedDiscordMessage);
	}

	public async Task<int> WaitForReply(IDiscordChannel channel, IDiscordUser user, string description, IReadOnlyList<string> names)
	{
		int count = names.Count;
		IDiscordMessage? discMessage = await SayMultipleResults(channel, description + "\n" + ChooseFromListInstruction);
		IDiscordInteractivityExtension interactivity = _discordClient.GetInteractivity();
		// Compare IDs: the wrappers are created on every access, so they are never the same objects.
		IDiscordInteractivityResult<IDiscordMessage> message = await interactivity.WaitForMessageAsync(x => x.Channel?.Id == channel.Id && x.Author?.Id == user.Id);
		if (!message.TimedOut)
		{
			string answer = message.Result.Content?.Trim() ?? string.Empty;

			if (int.TryParse(answer, NumberStyles.Integer, CultureInfo.InvariantCulture, out int number))
			{
				if (number > 0 && number <= count)
				{
					return number - 1;
				}
				else if (number > count)
				{
					await SayNumberTooBig(channel);
				}
				else if (1 > number)
				{
					await SayNumberTooSmall(channel);
				}
			}
			else
			{
				int index = names.ToList().FindIndex(name => string.Equals(name, answer, StringComparison.OrdinalIgnoreCase));

				if (index >= 0)
				{
					return index;
				}

				await channel.SendMessageAsync("**Dat staat niet in de lijst!** " + ChooseFromListInstruction);
			}
		}
		else if (discMessage != null)
		{
			List<IDiscordEmoji> reacted = [];
			for (int i = 1; i <= 10; i++)
			{
				IDiscordEmoji? emoji = _discordMessageUtils.GetDiscordEmoji(Emoj.GetName(i));
				if (emoji != null)
				{
					IReadOnlyList<IDiscordUser> users = await discMessage.GetReactionsAsync(emoji);
					foreach (IDiscordUser tempUser in users)
					{
						if (tempUser.Id.Equals(user.Id))
						{
							reacted.Add(emoji);
						}
					}
				}
			}

			_logger.LogDebug("Reacted count: {Count}", reacted.Count);

			if (reacted.Count == 1)
			{
				int index = Emoj.GetIndex(_discordMessageUtils.GetEmojiAsString(reacted[0].Name));

				_logger.LogDebug("Index: {Index}", index);

				if (index > 0 && index <= count)
				{
					return index - 1;
				}
				else
				{
					await channel.SendMessageAsync("**Dat was geen van de optionele emoji's!**");
				}
			}
			else if (reacted.Count > 1)
			{
				await channel.SendMessageAsync("**Je mocht maar 1 reactie geven!**");
			}
			else
			{
				await SayNoResponse(channel);
			}
		}
		else
		{
			await SayNoResponse(channel);
		}
		return -1;
	}

	public async Task<string?> AskQuestion(IDiscordChannel channel, IDiscordUser user, string question, TimeSpan timeout)
	{
		channel = channel ?? throw new ArgumentNullException(nameof(channel));

		await channel.SendMessageAsync(question);
		IDiscordInteractivityResult<IDiscordMessage> message = await channel.GetNextMessageAsync(user, timeout);
		return message.TimedOut ? null : message.Result.Content;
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

		if (!string.IsNullOrEmpty(options.NextMessage))
		{
			await channel.SendMessageAsync(options.NextMessage);
		}

		return theMessage;
	}

	private static DiscordEmbedWrapper BuildEmbed(EmbedOptions options)
	{
		DiscordEmbedBuilder newDiscEmbedBuilder = new()
		{
			Color = options.Color,
			Title = options.Title,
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

		foreach (DEF field in options.Fields?.Where(field => field.Value.Length > 0) ?? [])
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

	private async Task<IDiscordMessage> SendReplayMessage(IDiscordChannel channel, WotInspectorBattle battle, string title, string description, IDiscordMessage? lastCreatedDiscordMessage)
	{
		DiscordEmbedBuilder embedBuilder = new()
		{
			Color = DiscordColor.Red,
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

		IDiscordEmbed embed = new DiscordEmbedWrapper(embedBuilder.Build());

		return lastCreatedDiscordMessage != null
			? await lastCreatedDiscordMessage.RespondAsync(embed)
			: await channel.SendMessageAsync(embed);
	}
}
