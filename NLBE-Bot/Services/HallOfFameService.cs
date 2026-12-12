namespace NLBE_Bot.Services;

using DSharpPlus.Entities;
using DSharpPlus.Exceptions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NLBE_Bot.Configuration;
using NLBE_Bot.Helpers;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using WorldOfTanksBlitzApi.Interfaces;
using WorldOfTanksBlitzApi.Models;

/// <summary>
/// Maintains the Hall of Fame (HOF): one embed message per tier in the HOF channel, with an embed field per tank and
/// a line per entry, formatted as <c>1. [player](replay link) `damage dmg`</c>.
/// </summary>
internal class HallOfFameService(ILogger<HallOfFameService> logger,
								 IOptions<BotOptions> options,
								 IDiscordMessageUtils discordMessageUtils,
								 IMessageService messageService,
								 IMapService mapService,
								 IReplayService replayService,
								 IVehiclesRepository vehiclesRepository) : IHallOfFameService
{
	private const int MaxFieldsPerEmbed = 15;
	private const int HofMessageHistoryLimit = 100;
	private const string TierTitlePrefix = "Tier ";

	private readonly BotOptions _options = options?.Value ?? throw new ArgumentNullException(nameof(options));
	private readonly ILogger<HallOfFameService> _logger = logger ?? throw new ArgumentNullException(nameof(logger));
	private readonly IDiscordMessageUtils _discordMessageUtils = discordMessageUtils ?? throw new ArgumentNullException(nameof(discordMessageUtils));
	private readonly IMessageService _messageService = messageService ?? throw new ArgumentNullException(nameof(messageService));
	private readonly IMapService _mapService = mapService ?? throw new ArgumentNullException(nameof(mapService));
	private readonly IReplayService _replayService = replayService ?? throw new ArgumentNullException(nameof(replayService));
	private readonly IVehiclesRepository _vehiclesRepository = vehiclesRepository ?? throw new ArgumentNullException(nameof(vehiclesRepository));

	public async Task<Tuple<string, IDiscordMessage?>> Handle(string title, IDiscordAttachment attachment, IDiscordChannel channel, IDiscordGuild guild, IDiscordMember member, IDiscordMessage lastCreatedDiscordMessage)
	{
		if (Guard.ReturnIfNull(guild.GetChannel(_options.ChannelIds.BotTest), _logger, "Bot Test channel", out IDiscordChannel botTestChannel) ||
			Guard.ReturnIfNull(guild.GetChannel(_options.ChannelIds.MasteryReplays), _logger, "Replay Results channel", out IDiscordChannel masteryReplaysChannel))
		{
			return new Tuple<string, IDiscordMessage?>("", null);
		}

		if (channel.Id != masteryReplaysChannel.Id && channel.Id != botTestChannel.Id)
		{
			return new Tuple<string, IDiscordMessage?>("Kanaal is niet geschikt voor HOF.", null);
		}

		WotInspectorBattle? replayInfo = await _replayService.GetReplayInfo(title, attachment);

		if (replayInfo == null)
		{
			return new Tuple<string, IDiscordMessage?>("Replayobject was null.", null);
		}

		return await GoHOFDetails(replayInfo, channel, member, guild, lastCreatedDiscordMessage);
	}

	private async Task<Tuple<string, IDiscordMessage?>> GoHOFDetails(WotInspectorBattle battle, IDiscordChannel channel, IDiscordMember member, IDiscordGuild guild, IDiscordMessage lastCreatedDiscordMessage)
	{
		if (battle.BattleType is not (0 or 1)) // 0 = encounter, 1 = supremacy
		{
			_logger.LogInformation("Replay {BattleId} of {PlayerName} rejected for the Hall of Fame: battle type {BattleType} is not a standard battle.", battle.Id, battle.PlayerName, battle.BattleType);
			IDiscordMessage? rejection = await _messageService.SaySomethingWentWrong(channel, member, guild.Name, "**Je mag enkel de standaardbattles gebruiken! (Geen speciale gamemodes)**");
			return await ShowReplayResult(guild, battle, channel, rejection);
		}

		if (battle.RoomType is not (1 or 4 or 5 or 7)) // 1 = normal, 4 = tournament, 5 = tournament, 7 = rating
		{
			if (battle.RoomTypeAsString.Length == 0)
			{
				_logger.LogWarning("Replay {BattleId} of {PlayerName} has unknown room type {RoomType}; add it to WotInspectorBattle.RoomTypeAsString.", battle.Id, battle.PlayerName, battle.RoomType);
			}

			_logger.LogInformation("Replay {BattleId} of {PlayerName} rejected for the Hall of Fame: room type {RoomType} is not allowed.", battle.Id, battle.PlayerName, battle.RoomTypeAsString);
			IDiscordMessage? rejection = await _messageService.SayCannotBePlayedAt(channel, member, guild.Name, battle.RoomTypeAsString);
			return await ShowReplayResult(guild, battle, channel, rejection);
		}

		try
		{
			if (battle.PlayersData == null)
			{
				_logger.LogWarning("Replay {BattleId} does not contain player data; Hall of Fame check skipped.", battle.Id);
				return new Tuple<string, IDiscordMessage?>("Replay does not contain player data.", null);
			}

			return await ReplayHOF(guild, battle, channel, member, lastCreatedDiscordMessage);
		}
		catch (Exception ex)
		{
			_ = await _messageService.SaySomethingWentWrong(channel, member, guild.Name, "**Er ging iets mis bij het controleren van de HOF!**");
			_logger.LogError(ex, "Error while checking replay {BattleId} for the Hall of Fame.", battle.Id);
		}

		IDiscordMessage? specialReplayMessage = await _messageService.SendMessage(channel, member, guild.Name, "**Dit is een speciale replay waardoor de gegevens niet fatsoenlijk ingelezen konden worden!**");
		return ToResult(specialReplayMessage);
	}

	/// <summary>
	/// Shows the replay result without adding it to the HOF, after the replay was rejected.
	/// </summary>
	private async Task<Tuple<string, IDiscordMessage?>> ShowReplayResult(IDiscordGuild guild, WotInspectorBattle battle, IDiscordChannel channel, IDiscordMessage? rejection)
	{
		EmbedOptions embedOptions = new()
		{
			Thumbnail = await GetMapImageUrl(battle),
			Title = "Resultaat",
			Description = await _replayService.GetDescriptionForReplay(guild, battle, -1),
		};

		await _messageService.CreateEmbed(channel, embedOptions);
		return ToResult(rejection);
	}

	private async Task<Tuple<string, IDiscordMessage?>> ReplayHOF(IDiscordGuild guild, WotInspectorBattle battle, IDiscordChannel channel, IDiscordMember member, IDiscordMessage lastCreatedDiscordMessage)
	{
		// The clan ID of the player data matches the WotB API (e.g. 865); protagonist_clan carries a region offset (500000865).
		long? clanId = battle.ProtagonistPlayerData?.ClanId;

		if (clanId == null || !_options.ClanIds.Contains(clanId.Value))
		{
			_logger.LogInformation("Replay {BattleId} of {PlayerName} rejected for the Hall of Fame: clan {ClanId} is not an NLBE clan.", battle.Id, battle.PlayerName, clanId);
			return ToResult(await _messageService.SaySomethingWentWrong(channel, member, guild.Name, "**Enkel replays van NLBE-clanleden mogen gebruikt worden!**"));
		}

		WotbVehicle? vehicle = await _vehiclesRepository.GetByIdAsync(battle.VehicleDescr);

		if (vehicle == null)
		{
			_logger.LogWarning("The vehicle {VehicleId} could not be found in the vehicles repository.", battle.VehicleDescr);
			return ToResult(await _messageService.SaySomethingWentWrong(channel, member, guild.Name, "**De tank van de replay kon niet gevonden worden!**"));
		}

		IDiscordMessage? message = await GetHOFMessage(guild, vehicle.Tier, vehicle.Name);

		if (message == null)
		{
			_logger.LogWarning("No Hall of Fame message found or created for tier {Tier} ({VehicleName}); replay {BattleId} not added.", vehicle.Tier, vehicle.Name, battle.Id);
			return ToResult(await _messageService.SaySomethingWentWrong(channel, member, guild.Name, "**Het bericht van de tier van de replay kon niet gevonden worden!**"));
		}

		List<Tuple<string, List<TankHof>>>? tierHOF = ConvertHOFMessageToTupleListAsync(message, vehicle.Tier);

		if (tierHOF == null)
		{
			return ToResult(await AddReplayToMessage(guild, battle, vehicle, message, channel, [], lastCreatedDiscordMessage));
		}

		if (ContainsReplay(tierHOF, battle))
		{
			_logger.LogInformation("Replay {BattleId} of {PlayerName} is already in the Hall of Fame.", battle.Id, battle.PlayerName);
			return await SayReplayAlreadyAdded(guild, battle, channel);
		}

		Tuple<string, List<TankHof>>? tank = FindTank(tierHOF, vehicle.Name);

		if (tank == null || tank.Item2.Count != Constants.HOF_AMOUNT_PER_TANK)
		{
			return ToResult(await AddReplayToMessage(guild, battle, vehicle, message, channel, tierHOF, lastCreatedDiscordMessage));
		}

		return await ReplaceLowestEntryIfBetter(guild, battle, vehicle, message, channel, tierHOF, lastCreatedDiscordMessage);
	}

	private static Tuple<string, List<TankHof>>? FindTank(List<Tuple<string, List<TankHof>>> tierHOF, string vehicleName)
	{
		return tierHOF.Find(tank => string.Equals(tank.Item1, vehicleName, StringComparison.OrdinalIgnoreCase));
	}

	private static bool ContainsReplay(List<Tuple<string, List<TankHof>>> tierHOF, WotInspectorBattle battle)
	{
		return tierHOF.Any(tank => tank.Item2.Any(hof => GetReplayId(hof.Link) == battle.Id));
	}

	/// <summary>
	/// The replay ID is the last part of the path, e.g. c92d0ff6e53142d952ff7beedca5c434 in
	/// https://replays.wotinspector.com/en/view/c92d0ff6e53142d952ff7beedca5c434 and in
	/// https://replays.wotinspector.com/en/blitz/view/c92d0ff6e53142d952ff7beedca5c434/?battle_type=0&amp;map_id=2.
	/// </summary>
	private static string GetReplayId(string link)
	{
		return Uri.TryCreate(link, UriKind.Absolute, out Uri? uri) ? uri.Segments[^1].TrimEnd('/') : link;
	}

	private async Task<Tuple<string, IDiscordMessage?>> SayReplayAlreadyAdded(IDiscordGuild guild, WotInspectorBattle battle, IDiscordChannel channel)
	{
		EmbedOptions embedOptions = new()
		{
			Thumbnail = await GetMapImageUrl(battle),
			Title = "Helaas... Deze replay staat er al in.",
			Description = await _replayService.GetDescriptionForReplay(guild, battle, 0),
		};
		IDiscordMessage message = await _messageService.CreateEmbed(channel, embedOptions);
		return new Tuple<string, IDiscordMessage?>(string.Empty, message); // Empty, so HofAfterUpload processes the result.
	}

	/// <summary>
	/// Replaces the lowest of the full list of entries of the vehicle when the battle has more damage.
	/// </summary>
	private async Task<Tuple<string, IDiscordMessage?>> ReplaceLowestEntryIfBetter(IDiscordGuild guild, WotInspectorBattle battle, WotbVehicle vehicle,
																				  IDiscordMessage message, IDiscordChannel channel,
																				  List<Tuple<string, List<TankHof>>> tierHOF,
																				  IDiscordMessage lastCreatedDiscordMessage)
	{
		List<TankHof> tankEntries = FindTank(tierHOF, vehicle.Name)!.Item2;

		if (tankEntries[^1].Damage >= battle.DamageMade)
		{
			_logger.LogInformation("Replay {BattleId} of {PlayerName} not added to the Hall of Fame: {Damage} damage in the {VehicleName} does not beat the lowest entry ({LowestDamage}).",
				battle.Id, battle.PlayerName, battle.DamageMade, vehicle.Name, tankEntries[^1].Damage);
			string description = await _replayService.GetDescriptionForReplay(guild, battle, 0);
			IDiscordMessage notWorthyMessage = await _messageService.SayReplayNotWorthy(channel, battle, description, lastCreatedDiscordMessage);
			return ToResult(notWorthyMessage);
		}

		tankEntries.Add(InitializeTankHof(battle, vehicle));
		List<TankHof> sortedEntries = SortByDamageDescending(tankEntries);
		sortedEntries.RemoveAt(sortedEntries.Count - 1);
		tankEntries.Clear();
		tankEntries.AddRange(sortedEntries);

		int position = UpdatePlaces(tankEntries, battle);
		await EditHOFMessage(message, tierHOF);
		_logger.LogInformation("Replay {BattleId} of {PlayerName} replaced the lowest Hall of Fame entry of the {VehicleName}: position {Position} with {Damage} damage.",
			battle.Id, battle.PlayerName, vehicle.Name, position, battle.DamageMade);

		string extraDescription = await _replayService.GetDescriptionForReplay(guild, battle, position);
		IDiscordMessage worthyMessage = await _messageService.SayReplayIsWorthy(channel, battle, extraDescription, position, lastCreatedDiscordMessage);
		return ToResult(worthyMessage);
	}

	private async Task<IDiscordMessage?> AddReplayToMessage(IDiscordGuild guild, WotInspectorBattle battle, WotbVehicle vehicle, IDiscordMessage message,
															IDiscordChannel channel, List<Tuple<string, List<TankHof>>> tierHOF,
															IDiscordMessage lastCreatedDiscordMessage)
	{
		int position = 1;
		Tuple<string, List<TankHof>>? tank = FindTank(tierHOF, vehicle.Name);

		if (tank == null)
		{
			tierHOF.Add(new Tuple<string, List<TankHof>>(vehicle.Name, [InitializeTankHof(battle, vehicle)]));
		}
		else
		{
			tank.Item2.Add(InitializeTankHof(battle, vehicle));
			position = UpdatePlaces(SortByDamageDescending(tank.Item2), battle);
		}

		await EditHOFMessage(message, tierHOF);
		_logger.LogInformation("Replay {BattleId} of {PlayerName} added to the Hall of Fame of the {VehicleName}: position {Position} with {Damage} damage.",
			battle.Id, battle.PlayerName, vehicle.Name, position, battle.DamageMade);

		string extraDescription = await _replayService.GetDescriptionForReplay(guild, battle, position);
		return await _messageService.SayReplayIsWorthy(channel, battle, extraDescription, position, lastCreatedDiscordMessage);
	}

	/// <summary>
	/// Numbers the (sorted) entries and returns the position of the given battle, or 0 when it is not one of them.
	/// </summary>
	private static int UpdatePlaces(List<TankHof> sortedEntries, WotInspectorBattle battle)
	{
		for (int i = 0; i < sortedEntries.Count; i++)
		{
			sortedEntries[i].Place = (short) (i + 1);
		}

		return sortedEntries.FindIndex(entry => entry.Link.Equals(battle.DetailsUrl)) + 1;
	}

	/// <summary>
	/// Sorts on damage, highest first. On equal damage, the entry that was added last comes first.
	/// </summary>
	private static List<TankHof> SortByDamageDescending(IEnumerable<TankHof> entries)
	{
		return [.. entries.OrderBy(x => x.Damage).Reverse()];
	}

	private async Task<IDiscordMessage?> GetHOFMessage(IDiscordGuild guild, int tier, string vehicle)
	{
		if (Guard.ReturnIfNull(guild.GetChannel(_options.ChannelIds.HallOfFame), _logger, "Hall Of Fame channel", out IDiscordChannel hallOfFameChannel))
		{
			return null;
		}

		IReadOnlyList<IDiscordMessage> messages = await hallOfFameChannel.GetMessagesAsync(HofMessageHistoryLimit);

		if (messages == null)
		{
			return null;
		}

		if (messages.Any(message => IsHOFMessage(message) && !IsOwnMessage(message)))
		{
			// Discord only lets a bot edit its own messages, e.g. after the bot application was replaced.
			_logger.LogError("The Hall of Fame channel contains tier messages posted by another bot, which this bot can't edit. Run `nlbe migratehof` to repost them.");
			return null;
		}

		List<IDiscordMessage> tierMessages = GetTierMessages(tier, messages);

		return tierMessages.Find(message => message.Embeds[0].Fields?.Any(field => string.Equals(field.Name, vehicle, StringComparison.OrdinalIgnoreCase)) == true)
			?? tierMessages.Find(message => message.Embeds[0].Fields == null || message.Embeds[0].Fields.Count < MaxFieldsPerEmbed)
			?? await CreateTierMessage(hallOfFameChannel, messages, tier);
	}

	/// <summary>
	/// Creates a message for the tier by moving every lower tier one message down. Messages are ordered from the highest
	/// tier (oldest message) to the lowest tier (newest message).
	/// </summary>
	private async Task<IDiscordMessage> CreateTierMessage(IDiscordChannel hallOfFameChannel, IReadOnlyList<IDiscordMessage> messagesNewestFirst, int tier)
	{
		List<IDiscordMessage> lowerTierMessages = [.. messagesNewestFirst
			.Where(message => message.Embeds != null && message.Embeds.Count > 0)
			.TakeWhile(message => GetTier(message) < tier)
			.Reverse()];

		_logger.LogInformation("Creating a Hall of Fame message for tier {Tier}; moving {MessageCount} lower tier message(s) down.", tier, lowerTierMessages.Count);

		if (lowerTierMessages.Count == 0)
		{
			// The tier is lower than every tier in the channel, so its message belongs at the end.
			return await hallOfFameChannel.SendMessageAsync(null!, CreateHOFResetEmbed(tier));
		}

		// The highest lower tier message becomes the new tier message.
		await lowerTierMessages[0].ModifyAsync(CreateHOFResetEmbed(tier));
		ulong newTierMessageId = lowerTierMessages[0].Id;

		// Every other lower tier message takes over the content of the tier above it.
		for (int i = 1; i < lowerTierMessages.Count; i++)
		{
			await lowerTierMessages[i].ModifyAsync(null!, lowerTierMessages[i - 1].Embeds[0]);
		}

		// The lowest tier gets a new message at the end of the channel.
		await hallOfFameChannel.SendMessageAsync(null!, lowerTierMessages[^1].Embeds[0]);

		return await hallOfFameChannel.GetMessageAsync(newTierMessageId);
	}

	private int GetTier(IDiscordMessage message)
	{
		string emoji = message.Embeds[0].Title.Replace(TierTitlePrefix, string.Empty);
		return Emoj.GetIndex(_discordMessageUtils.GetEmojiAsString(emoji));
	}

	public List<IDiscordMessage> GetTierMessages(int tier, IReadOnlyList<IDiscordMessage> messages)
	{
		string tierEmoji = _discordMessageUtils.GetDiscordEmoji(Emoj.GetName(tier))!.ToString();

		return [.. messages
			.Reverse()
			.Where(message => message.Embeds != null && message.Embeds.Count > 0 && message.Embeds[0].Title.Contains(tierEmoji))];
	}

	public List<Tuple<string, List<TankHof>>> ConvertHOFMessageToTupleListAsync(IDiscordMessage message, int TIER)
	{
		IDiscordEmbed? embed = message.Embeds?.FirstOrDefault(embed => embed.Fields != null && embed.Fields.Count > 0);

		if (embed == null)
		{
			return null!;
		}

		return [.. embed.Fields.Select(field => new Tuple<string, List<TankHof>>(field.Name, ParseField(field, TIER)))];
	}

	private static List<TankHof> ParseField(DiscordEmbedField field, int tier)
	{
		string tankName = field.Name.Replace("\\_", "_");
		string[] lines = field.Value.Split('\n');
		List<TankHof> entries = [];

		for (int i = 0; i < lines.Length; i++)
		{
			TankHof entry = ParseEntry(lines[i], tankName, tier);
			entry.Place = (short) (i + 1);
			entries.Add(entry);
		}

		return entries;
	}

	/// <summary>
	/// Parses one HOF line, formatted as <c>1. [player](replay link) `damage dmg`</c>.
	/// </summary>
	private static TankHof ParseEntry(string line, string tankName, int tier)
	{
		string[] parts = line.Split(" `");
		string[] playerAndLink = parts[0].Split(']');

		string player = string.Join(' ', playerAndLink[0].Split(' ').Skip(1)).Trim('[').Trim(']');
		// Older messages escaped the underscores of the link for markdown, which broke it.
		string link = playerAndLink[1].Trim('(').Trim(')').Replace("\\", string.Empty);
		string damage = parts.Length > 1 ? parts[^1].Replace(" dmg`", string.Empty).Trim('`') : string.Empty;

		return new TankHof(link, player.Replace("\\", string.Empty), tankName, Convert.ToInt32(damage), tier);
	}

	public async Task EditHOFMessage(IDiscordMessage message, List<Tuple<string, List<TankHof>>> tierHOF)
	{
		try
		{
			DiscordEmbedBuilder newDiscEmbedBuilder = new()
			{
				Color = Constants.HOF_COLOR,
				Description = string.Empty
			};

			int tier = 0;
			foreach (Tuple<string, List<TankHof>> item in tierHOF.Where(item => item.Item2.Count > 0))
			{
				List<TankHof> sortedTankHofList = SortByDamageDescending(item.Item2);
				StringBuilder sb = new();

				for (int i = 0; i < sortedTankHofList.Count; i++)
				{
					if (tier == 0)
					{
						tier = sortedTankHofList[i].Tier;
					}

					// Underscores in player names would be interpreted as markdown, so they are replaced by a look-alike.
					string player = sortedTankHofList[i].Speler.Replace("\\", string.Empty).Replace('_', Constants.UNDERSCORE_REPLACEMENT_CHAR);
					sb.AppendLine($"{i + 1}. [{player}]({sortedTankHofList[i].Link}) `{sortedTankHofList[i].Damage} dmg`");
				}

				// Not escaped for markdown: the player names have no underscores left, and the links must stay intact.
				newDiscEmbedBuilder.AddField(item.Item1, sb.ToString());
			}

			newDiscEmbedBuilder.Title = TierTitlePrefix + _discordMessageUtils.GetDiscordEmoji(Emoj.GetName(tier));

			IDiscordEmbed embed = new DiscordEmbedWrapper(newDiscEmbedBuilder.Build());
			await message.ModifyAsync(embed);
		}
		catch (Exception ex) when (ex is UnauthorizedException or UnauthorizedAccessException)
		{
			_logger.LogError(ex, "Hall of Fame message {MessageId} can't be edited because another bot posted it; run `nlbe migratehof`. Marked it with the maintenance reaction.", message.Id);
			await message.CreateReactionAsync(_discordMessageUtils.GetDiscordEmoji(Constants.MAINTENANCE_REACTION)!);
		}
		catch (Exception ex)
		{
			_logger.LogError(ex, "Error while editing Hall of Fame message {MessageId}; marked it with the maintenance reaction.", message.Id);
			await message.CreateReactionAsync(_discordMessageUtils.GetDiscordEmoji(Constants.MAINTENANCE_REACTION)!);
		}
	}

	public async Task<List<Tuple<string, List<TankHof>>>> GetTankHofsPerPlayer(IDiscordGuild guild)
	{
		List<Tuple<string, List<TankHof>>> players = [];

		if (Guard.ReturnIfNull(guild.GetChannel(_options.ChannelIds.HallOfFame), _logger, "Hall Of Fame channel", out IDiscordChannel hallOfFameChannel))
		{
			return players;
		}

		IReadOnlyList<IDiscordMessage> messages = await hallOfFameChannel.GetMessagesAsync(HofMessageHistoryLimit);

		if (messages == null || messages.Count == 0)
		{
			return players;
		}

		for (int tier = 1; tier <= 10; tier++)
		{
			foreach (IDiscordMessage tierMessage in GetTierMessages(tier, messages))
			{
				List<Tuple<string, List<TankHof>>>? tanks = ConvertHOFMessageToTupleListAsync(tierMessage, tier);

				foreach (TankHof entry in tanks?.SelectMany(tank => tank.Item2) ?? [])
				{
					Tuple<string, List<TankHof>>? player = players.Find(p => p.Item1.Equals(entry.Speler));

					if (player == null)
					{
						players.Add(new Tuple<string, List<TankHof>>(entry.Speler, [entry]));
					}
					else
					{
						player.Item2.Add(entry);
					}
				}
			}
		}

		return players;
	}

	public async Task<bool> CreateOrCleanHOFMessages(IDiscordChannel HOFchannel, List<Tuple<int, IDiscordMessage>> tiersFound)
	{
		tiersFound.Reverse();
		for (int i = 10; i >= 1; i--)
		{
			bool made = false;
			for (int j = 0; j < tiersFound.Count; j++)
			{
				if (tiersFound[j].Item1.Equals(i))
				{
					if (!made)
					{
						await tiersFound[j].Item2.ModifyAsync(CreateHOFResetEmbed(i));
						tiersFound[j] = new Tuple<int, IDiscordMessage>(i, tiersFound[j].Item2);
						made = true;
					}
					else
					{
						await tiersFound[j].Item2.DeleteAsync();
						tiersFound[j] = new Tuple<int, IDiscordMessage>(i, null!);
					}
				}
				else if (!made && tiersFound[j].Item1 < i)
				{
					await tiersFound[j].Item2.ModifyAsync(CreateHOFResetEmbed(i));
					tiersFound[j] = new Tuple<int, IDiscordMessage>(i, tiersFound[j].Item2);
					made = true;
					break;
				}
			}
			if (!made)
			{
				await HOFchannel.SendMessageAsync(null!, CreateHOFResetEmbed(i));
			}
		}
		return true;
	}

	public async Task<int?> MigrateHOFMessages(IDiscordGuild guild)
	{
		if (Guard.ReturnIfNull(guild.GetChannel(_options.ChannelIds.HallOfFame), _logger, "Hall Of Fame channel", out IDiscordChannel hallOfFameChannel))
		{
			return null;
		}

		IReadOnlyList<IDiscordMessage> messages = await hallOfFameChannel.GetMessagesAsync(HofMessageHistoryLimit) ?? [];

		// Oldest first, so the reposted messages keep the tier order.
		List<IDiscordMessage> hofMessages = [.. messages.Where(IsHOFMessage).Reverse()];
		int foreignCount = hofMessages.Count(message => !IsOwnMessage(message));

		if (foreignCount == 0)
		{
			_logger.LogInformation("Hall of Fame migration skipped: all {MessageCount} tier message(s) were posted by this bot.", hofMessages.Count);
			return 0;
		}

		// Every tier message is reposted, also the bot's own, because a message can only be added at the end of the channel.
		// The old messages are only deleted after all of them were reposted, so a failure never loses entries.
		foreach (IDiscordMessage message in hofMessages)
		{
			await hallOfFameChannel.SendMessageAsync(null!, message.Embeds[0]);
		}

		foreach (IDiscordMessage message in hofMessages)
		{
			await message.DeleteAsync();
		}

		_logger.LogInformation("Hall of Fame migrated: reposted {MessageCount} tier message(s), {ForeignCount} of them posted by another bot.", hofMessages.Count, foreignCount);
		return hofMessages.Count;
	}

	private static bool IsHOFMessage(IDiscordMessage message)
	{
		return message.Embeds != null && message.Embeds.Count > 0 && message.Embeds[0].Title?.StartsWith(TierTitlePrefix, StringComparison.Ordinal) == true;
	}

	private bool IsOwnMessage(IDiscordMessage message)
	{
		return message.Author?.Id == _options.BotUserId;
	}

	private IDiscordEmbed CreateHOFResetEmbed(int tier)
	{
		return _messageService.CreateStandardEmbed(TierTitlePrefix + _discordMessageUtils.GetDiscordEmoji(Emoj.GetName(tier)), "Nog geen replays aan deze tier toegevoegd.", Constants.HOF_COLOR);
	}

	public static TankHof InitializeTankHof(WotInspectorBattle battle, WotbVehicle vehicle)
	{
		return new TankHof(battle.DetailsUrl, battle.PlayerName, vehicle.Name, battle.DamageMade, vehicle.Tier);
	}

	/// <summary>
	/// Replaces the in-progress reaction on the uploaded replay with a thumbs up or down, and after a while shortens
	/// the result message. A result with text, or without a result message, means the replay was not processed.
	/// </summary>
	public async Task HofAfterUpload(Tuple<string, IDiscordMessage?> returnedTuple, IDiscordMessage uploadMessage)
	{
		await uploadMessage.DeleteReactionsEmojiAsync(_discordMessageUtils.GetDiscordEmoji(Constants.IN_PROGRESS_REACTION)!);
		IDiscordMessage? resultMessage = returnedTuple.Item2;

		if (!returnedTuple.Item1.Equals(string.Empty) || resultMessage == null)
		{
			await uploadMessage.CreateReactionAsync(_discordMessageUtils.GetDiscordEmoji(Constants.ERROR_REACTION)!);
			return;
		}

		(string description, string thumbnail, bool addedToHof) = ReadResultMessage(resultMessage);
		string reaction = addedToHof ? ":thumbsup:" : ":thumbsdown:";
		await uploadMessage.CreateReactionAsync(_discordMessageUtils.GetDiscordEmoji(reaction)!);

		// Give the player time to read the whole result before it is shortened.
		await Task.Delay(TimeSpan.FromSeconds(_options.HofWaitTimeInSeconds));

		try
		{
			IDiscordEmbed embed = new DiscordEmbedWrapper(new DiscordEmbedBuilder()
			{
				Title = "Resultaat",
				Description = RemoveIntroduction(description),
				Color = Constants.BOT_COLOR,
				Thumbnail = new()
				{
					Url = thumbnail
				}
			}.Build());
			await resultMessage.ModifyAsync(embed);
		}
		catch (Exception ex)
		{
			_logger.LogError(ex, "Error while shortening the replay result message {MessageId}.", resultMessage.Id);
		}
	}

	private static (string Description, string Thumbnail, bool AddedToHof) ReadResultMessage(IDiscordMessage resultMessage)
	{
		string description = string.Empty;
		string thumbnail = string.Empty;

		foreach (IDiscordEmbed embed in resultMessage.Embeds ?? [])
		{
			if (embed.Description != null)
			{
				description = embed.Description;

				if (embed.Thumbnail != null && embed.Thumbnail.Url.ToString().Length > 0)
				{
					thumbnail = embed.Thumbnail.Url.ToString();
				}
			}

			if (embed.Title.Contains("hoera", StringComparison.OrdinalIgnoreCase))
			{
				return (description, thumbnail, true);
			}
		}

		return (description, thumbnail, false);
	}

	/// <summary>
	/// Keeps the lines after the first empty line, or all lines when there is no empty line.
	/// </summary>
	private static string RemoveIntroduction(string description)
	{
		string[] lines = description.Split('\n');
		int firstEmptyLine = Array.IndexOf(lines, string.Empty);
		StringBuilder sb = new();

		foreach (string line in lines.Skip(firstEmptyLine + 1))
		{
			sb.AppendLine(line.Replace("\r", string.Empty));
		}

		return sb.ToString();
	}

	private async Task<string?> GetMapImageUrl(WotInspectorBattle battle)
	{
		Dictionary<string, MapInfo> maps = await _mapService.GetAllMaps();
		return maps.TryGetValue(battle.MapId.ToString(), out MapInfo? map) ? map.ImageUrl : null;
	}

	private static Tuple<string, IDiscordMessage?> ToResult(IDiscordMessage? message)
	{
		return new Tuple<string, IDiscordMessage?>(message?.Content ?? string.Empty, message);
	}
}
