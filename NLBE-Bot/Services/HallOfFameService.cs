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
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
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
								 IReplayService replayService,
								 IVehiclesRepository vehiclesRepository,
								 IHofBackupStore backupStore) : IHallOfFameService
{
	private const int MaxFieldsPerEmbed = 15;
	private const int HofMessageHistoryLimit = 100;
	internal const string RejectedResult = "The replay was rejected; the reason was posted in the channel.";
	internal const string RetryableResult = "The Hall of Fame could not be changed; the replay is checked again later.";
	private const string EmptyTierText = "Nog geen replays aan deze tier toegevoegd.";
	private const string HallOfFameChannelName = "Hall Of Fame channel";

	private readonly BotOptions _options = options?.Value ?? throw new ArgumentNullException(nameof(options));
	private readonly ILogger<HallOfFameService> _logger = logger ?? throw new ArgumentNullException(nameof(logger));
	private readonly IDiscordMessageUtils _discordMessageUtils = discordMessageUtils ?? throw new ArgumentNullException(nameof(discordMessageUtils));
	private readonly IMessageService _messageService = messageService ?? throw new ArgumentNullException(nameof(messageService));
	private readonly IReplayService _replayService = replayService ?? throw new ArgumentNullException(nameof(replayService));
	private readonly IVehiclesRepository _vehiclesRepository = vehiclesRepository ?? throw new ArgumentNullException(nameof(vehiclesRepository));
	private readonly IHofBackupStore _backupStore = backupStore ?? throw new ArgumentNullException(nameof(backupStore));

	/// <summary>
	/// The uploads being checked right now, by message ID.
	/// </summary>
	private readonly ConcurrentDictionary<ulong, byte> _uploadsInProgress = new();

	/// <summary>
	/// A change reads the tier messages, works out the new content and writes them back, so changes run one at a time (see
	/// <see cref="ChangeHallOfFame"/>): otherwise the last one would undo the others.
	/// </summary>
	private readonly SemaphoreSlim _changeLock = new(1, 1);

	/// <summary>
	/// Goes up with every write to the Hall of Fame, so a <see cref="HofSnapshot"/> read before it is recognized as outdated.
	/// Only used while a change runs.
	/// </summary>
	private long _version;

	public async Task<Tuple<string, IDiscordMessage?>> Handle(string title, IDiscordAttachment attachment, IDiscordChannel channel, IDiscordGuild guild, IDiscordMember member, IDiscordMessage lastCreatedDiscordMessage)
	{
		if (Guard.ReturnIfNull(guild.GetChannel(_options.ChannelIds.MasteryReplays), _logger, "Mastery Replays channel", out IDiscordChannel masteryReplaysChannel))
		{
			return new Tuple<string, IDiscordMessage?>("", null);
		}

		if (channel.Id != masteryReplaysChannel.Id)
		{
			return new Tuple<string, IDiscordMessage?>("Kanaal is niet geschikt voor HOF.", null);
		}

		WotInspectorBattle? replayInfo;

		try
		{
			replayInfo = await _replayService.GetReplayInfo(title, attachment, member);
		}
		catch (ReplayRefusedException ex)
		{
			// Logged by the attachment service; the member is told why.
			await _messageService.SendMessage(channel, member, guild.Name, ex.Message, MessageSeverity.Warning);
			return new Tuple<string, IDiscordMessage?>(ex.Message, null);
		}

		if (replayInfo == null)
		{
			_logger.LogWarning("Replay {FileName} of {Username} could not be read; Hall of Fame check skipped.", ReplayFile.CleanFileName(attachment.FileName), member.Username);
			await _messageService.SendMessage(channel, member, guild.Name, Constants.REPLAY_NOT_READ_MESSAGE, MessageSeverity.Error);
			return new Tuple<string, IDiscordMessage?>("Replayobject was null.", null);
		}

		return await GoHOFDetails(replayInfo, channel, member, guild, lastCreatedDiscordMessage);
	}

	private async Task<Tuple<string, IDiscordMessage?>> GoHOFDetails(WotInspectorBattle battle, IDiscordChannel channel, IDiscordMember member, IDiscordGuild guild, IDiscordMessage lastCreatedDiscordMessage)
	{
		if (battle.BattleType is not (0 or 1)) // 0 = encounter, 1 = supremacy
		{
			_logger.LogInformation("Replay {BattleId} of {PlayerName} rejected for the Hall of Fame: battle type {BattleType} is not a standard battle.", battle.Id, ReplayFile.CleanText(battle.PlayerName), battle.BattleType);
			IDiscordMessage? rejection = await _messageService.SaySomethingWentWrong(channel, member, guild.Name, "**Je mag enkel de standaardbattles gebruiken! (Geen speciale gamemodes)**", MessageSeverity.Warning);
			return await ShowReplayResult(guild, battle, channel, rejection);
		}

		if (battle.RoomType is not (1 or 4 or 5 or 7)) // 1 = normal, 4 = tournament, 5 = tournament, 7 = rating
		{
			if (battle.RoomTypeAsString.Length == 0)
			{
				_logger.LogWarning("Replay {BattleId} of {PlayerName} has unknown room type {RoomType}; add it to WotInspectorBattle.RoomTypeAsString.", battle.Id, ReplayFile.CleanText(battle.PlayerName), battle.RoomType);
			}

			_logger.LogInformation("Replay {BattleId} of {PlayerName} rejected for the Hall of Fame: room type {RoomType} is not allowed.", battle.Id, ReplayFile.CleanText(battle.PlayerName), battle.RoomTypeAsString);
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
			_ = await _messageService.SaySomethingWentWrong(channel, member, guild.Name, "**Er ging iets mis bij het controleren van de HOF!**", MessageSeverity.Error);
			_logger.LogError(ex, "Error while checking replay {BattleId} for the Hall of Fame.", battle.Id);
		}

		IDiscordMessage? specialReplayMessage = await _messageService.SendMessage(channel, member, guild.Name, "**Dit is een speciale replay waardoor de gegevens niet fatsoenlijk ingelezen konden worden!**", MessageSeverity.Warning);
		return ToRejectedResult(specialReplayMessage);
	}

	/// <summary>
	/// Shows the replay result without adding it to the HOF, after the replay was rejected.
	/// </summary>
	private async Task<Tuple<string, IDiscordMessage?>> ShowReplayResult(IDiscordGuild guild, WotInspectorBattle battle, IDiscordChannel channel, IDiscordMessage? rejection)
	{
		await _messageService.CreateEmbed(channel, await _replayService.GetReplayCard(guild, battle));
		return ToRejectedResult(rejection);
	}

	private async Task<Tuple<string, IDiscordMessage?>> ReplayHOF(IDiscordGuild guild, WotInspectorBattle battle, IDiscordChannel channel, IDiscordMember member, IDiscordMessage lastCreatedDiscordMessage)
	{
		// The clan ID of the player data matches the WotB API (e.g. 865); protagonist_clan carries a region offset (500000865).
		long? clanId = battle.ProtagonistPlayerData?.ClanId;

		if (clanId == null || !_options.ClanIds.Contains(clanId.Value))
		{
			_logger.LogInformation("Replay {BattleId} of {PlayerName} rejected for the Hall of Fame: clan {ClanId} is not an NLBE clan.", battle.Id, ReplayFile.CleanText(battle.PlayerName), clanId);
			return ToRejectedResult(await _messageService.SaySomethingWentWrong(channel, member, guild.Name, "**Enkel replays van NLBE-clanleden mogen gebruikt worden!**", MessageSeverity.Warning));
		}

		WotbVehicle? vehicle = await _vehiclesRepository.GetByIdAsync(battle.VehicleDescr);

		if (vehicle == null)
		{
			_logger.LogWarning("The vehicle {VehicleId} could not be found in the vehicles repository.", battle.VehicleDescr);
			return ToRejectedResult(await _messageService.SaySomethingWentWrong(channel, member, guild.Name, "**De tank van de replay kon niet gevonden worden!**", MessageSeverity.Error));
		}

		HofEntryResult result = await AddEntry(guild, InitializeTankHof(battle, vehicle), battle.Id);

		switch (result.Status)
		{
			case HofEntryStatus.AlreadyPresent:
				_logger.LogInformation("Replay {BattleId} of {PlayerName} is already in the Hall of Fame.", battle.Id, ReplayFile.CleanText(battle.PlayerName));
				return await SayReplayAlreadyAdded(guild, battle, channel);

			case HofEntryStatus.NotGoodEnough:
				_logger.LogInformation("Replay {BattleId} of {PlayerName} not added to the Hall of Fame: {Damage} damage in the {VehicleName} does not beat the lowest entry ({LowestDamage}).",
					battle.Id, ReplayFile.CleanText(battle.PlayerName), battle.DamageMade, vehicle.Name, result.LowestDamage);
				return ToResult(await ReplyWithReplayCard(guild, battle, channel, HofResultText.NotGoodEnough, lastCreatedDiscordMessage));

			case HofEntryStatus.Added:
				_logger.LogInformation("Replay {BattleId} of {PlayerName} added to the Hall of Fame of the {VehicleName}: position {Position} with {Damage} damage.",
					battle.Id, ReplayFile.CleanText(battle.PlayerName), vehicle.Name, result.Position, battle.DamageMade);
				return ToResult(await ReplyWithReplayCard(guild, battle, channel, HofResultText.Added(result.Position), lastCreatedDiscordMessage));

			case HofEntryStatus.EditFailed:
				// The reason was logged; the result must not report a position that is not in the Hall of Fame.
				return ToRetryableResult(await _messageService.SaySomethingWentWrong(channel, member, guild.Name, $"**De Hall Of Fame kon niet aangepast worden!{GetRetryNote(lastCreatedDiscordMessage)}**", MessageSeverity.Error));

			default:
				_logger.LogWarning("No Hall of Fame message found or created for tier {Tier} ({VehicleName}); replay {BattleId} not added.", vehicle.Tier, vehicle.Name, battle.Id);
				return ToRetryableResult(await _messageService.SaySomethingWentWrong(channel, member, guild.Name, $"**Het bericht van de tier van de replay kon niet gevonden worden!{GetRetryNote(lastCreatedDiscordMessage)}**", MessageSeverity.Error));
		}
	}

	/// <summary>
	/// Runs a change of the Hall of Fame, from reading the tier messages to writing them, while no other change runs. A change
	/// must not start another one: that would wait forever.
	/// </summary>
	private async Task<T> ChangeHallOfFame<T>(Func<Task<T>> change)
	{
		await _changeLock.WaitAsync();

		try
		{
			return await change();
		}
		finally
		{
			_changeLock.Release();
		}
	}

	/// <summary>
	/// Adds an entry to the Hall of Fame of its tank when the replay is not in it yet. A tank keeps at most
	/// <see cref="Constants.HOF_AMOUNT_PER_TANK"/> entries: when it has them all, the entry replaces the lowest one, but only
	/// with more damage. Used for new replays and to restore entries from earlier replay results.
	/// </summary>
	/// <param name="replayId">The WotInspector ID of the replay, to recognize it in the Hall of Fame.</param>
	/// <param name="snapshot">The Hall of Fame as read for a series of entries; <c>null</c> to read it for this entry only.</param>
	public Task<HofEntryResult> AddEntry(IDiscordGuild guild, TankHof entry, string replayId, HofSnapshot? snapshot = null)
	{
		snapshot ??= new HofSnapshot(isPreview: false);

		return ChangeHallOfFame(async () =>
		{
			// A preview is not written back, and reading again would lose the entries that were only added to the snapshot.
			if (!snapshot.IsPreview && snapshot.Version != _version)
			{
				snapshot.Invalidate();
			}

			HofEntryResult result = await AddEntryToTier(guild, entry, replayId, snapshot);
			snapshot.Version = _version; // Not after an exception: the snapshot may not match the messages then.
			return result;
		});
	}

	private async Task<HofEntryResult> AddEntryToTier(IDiscordGuild guild, TankHof entry, string replayId, HofSnapshot snapshot)
	{
		IDiscordMessage? message = await GetHOFMessage(guild, entry, snapshot);

		if (message == null && (!snapshot.IsPreview || snapshot.Messages == null))
		{
			return new HofEntryResult(HofEntryStatus.NoTierMessage);
		}

		// In a preview, a tank that fits in no tier message would get a new one.
		List<Tuple<string, List<TankHof>>> tierHOF = message == null ? [] : GetTanks(message, entry.Tier, snapshot);

		if (ContainsReplay(tierHOF, replayId))
		{
			return new HofEntryResult(HofEntryStatus.AlreadyPresent);
		}

		Tuple<string, List<TankHof>>? tank = FindTank(tierHOF, entry);

		if (tank == null)
		{
			tank = new Tuple<string, List<TankHof>>(entry.Tank, []);
			tierHOF.Add(tank);
		}

		bool isFull = tank.Item2.Count == Constants.HOF_AMOUNT_PER_TANK;

		if (isFull)
		{
			int lowestDamage = tank.Item2.Min(hof => hof.Damage);

			if (lowestDamage >= entry.Damage)
			{
				return new HofEntryResult(HofEntryStatus.NotGoodEnough, LowestDamage: lowestDamage);
			}
		}

		tank.Item2.Add(entry);
		List<TankHof> sortedEntries = SortByDamageDescending(tank.Item2);

		if (isFull)
		{
			sortedEntries.RemoveAt(sortedEntries.Count - 1);
		}

		tank.Item2.Clear();
		tank.Item2.AddRange(sortedEntries);
		int position = UpdatePlaces(tank.Item2, entry.Link);

		if (snapshot.IsPreview || message == null)
		{
			return new HofEntryResult(HofEntryStatus.Added, position);
		}

		if (!await EditHOFMessage(message, tierHOF))
		{
			snapshot.Invalidate(); // The tanks in the snapshot no longer match the message.
			return new HofEntryResult(HofEntryStatus.EditFailed);
		}

		return new HofEntryResult(HofEntryStatus.Added, position);
	}

	/// <summary>
	/// The tanks of a tier message: as kept in the snapshot, or read from the message (and then kept in the snapshot).
	/// </summary>
	private List<Tuple<string, List<TankHof>>> GetTanks(IDiscordMessage message, int tier, HofSnapshot snapshot)
	{
		if (!snapshot.TryGetTanks(message.Id, out List<Tuple<string, List<TankHof>>> tanks))
		{
			tanks = ConvertHOFMessageToTupleListAsync(message, tier) ?? [];
			snapshot.SetTanks(message.Id, tanks);
		}

		return tanks;
	}

	/// <summary>
	/// The tank of the entry, also when the Hall of Fame still has it under another name (which <c>nlbe updatehof</c> replaces).
	/// </summary>
	private static Tuple<string, List<TankHof>>? FindTank(List<Tuple<string, List<TankHof>>> tierHOF, TankHof entry)
	{
		return tierHOF.Find(tank => string.Equals(tank.Item1, entry.Tank, StringComparison.OrdinalIgnoreCase))
			?? tierHOF.Find(tank => entry.OtherTankNames.Contains(tank.Item1, StringComparer.OrdinalIgnoreCase));
	}

	private static bool ContainsReplay(List<Tuple<string, List<TankHof>>> tierHOF, string replayId)
	{
		return tierHOF.Any(tank => tank.Item2.Any(hof => GetReplayId(hof.Link) == replayId));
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

	private async Task<IDiscordMessage> ReplyWithReplayCard(IDiscordGuild guild, WotInspectorBattle battle, IDiscordChannel channel, string result, IDiscordMessage upload)
	{
		EmbedOptions card = await _replayService.GetReplayCard(guild, battle, result);
		card.IsForReplay = true;
		return await _messageService.CreateEmbed(channel, card, upload);
	}

	private async Task<Tuple<string, IDiscordMessage?>> SayReplayAlreadyAdded(IDiscordGuild guild, WotInspectorBattle battle, IDiscordChannel channel)
	{
		IDiscordMessage message = await _messageService.CreateEmbed(channel, await _replayService.GetReplayCard(guild, battle, HofResultText.AlreadyPresent));
		return new Tuple<string, IDiscordMessage?>(string.Empty, message); // Empty, so HofAfterUpload processes the result.
	}

	/// <summary>
	/// Numbers the (sorted) entries and returns the position of the entry with the given link, or 0 when it is not one of them.
	/// </summary>
	private static int UpdatePlaces(List<TankHof> sortedEntries, string link)
	{
		for (int i = 0; i < sortedEntries.Count; i++)
		{
			sortedEntries[i].Place = (short) (i + 1);
		}

		return sortedEntries.FindIndex(entry => entry.Link.Equals(link)) + 1;
	}

	/// <summary>
	/// Sorts on damage, highest first. On equal damage, the entry that was added last comes first.
	/// </summary>
	private static List<TankHof> SortByDamageDescending(IEnumerable<TankHof> entries)
	{
		return [.. entries.OrderBy(x => x.Damage).Reverse()];
	}

	private async Task<IDiscordMessage?> GetHOFMessage(IDiscordGuild guild, TankHof entry, HofSnapshot snapshot)
	{
		int tier = entry.Tier;

		if (Guard.ReturnIfNull(guild.GetChannel(_options.ChannelIds.HallOfFame), _logger, HallOfFameChannelName, out IDiscordChannel hallOfFameChannel))
		{
			return null;
		}

		snapshot.Messages ??= await hallOfFameChannel.GetMessagesAsync(HofMessageHistoryLimit);
		IReadOnlyList<IDiscordMessage>? messages = snapshot.Messages;

		if (messages == null)
		{
			return null;
		}

		// A preview runs before the migration, which reposts the messages of another bot.
		if (!snapshot.IsPreview && messages.Any(message => IsHOFMessage(message) && !IsOwnMessage(message)))
		{
			// Discord only lets a bot edit its own messages, e.g. after the bot application was replaced.
			_logger.LogError("The Hall of Fame channel contains tier messages posted by another bot, which this bot can't edit. Run `nlbe migratehof` to repost them.");
			return null;
		}

		List<IDiscordMessage> tierMessages = GetTierMessages(tier, messages);
		IDiscordMessage? tierMessage = tierMessages.Find(message => FindTank(GetTanks(message, tier, snapshot), entry) != null)
			?? tierMessages.Find(message => GetTanks(message, tier, snapshot).Count < MaxFieldsPerEmbed);

		if (tierMessage != null || snapshot.IsPreview)
		{
			return tierMessage;
		}

		// Creating a tier message moves the lower tiers down by copying their messages, so they are read again: the
		// snapshot's messages don't show the entries added since they were read.
		snapshot.Invalidate();
		return await CreateTierMessage(hallOfFameChannel, await hallOfFameChannel.GetMessagesAsync(HofMessageHistoryLimit), tier);
	}

	/// <summary>
	/// Creates a message for the tier by moving every lower tier one message down. Messages are ordered from the highest
	/// tier (oldest message) to the lowest tier (newest message).
	/// </summary>
	private async Task<IDiscordMessage> CreateTierMessage(IDiscordChannel hallOfFameChannel, IReadOnlyList<IDiscordMessage> messagesNewestFirst, int tier)
	{
		List<IDiscordMessage> lowerTierMessages = [.. messagesNewestFirst
			.Where(message => message.Embeds != null && message.Embeds.Count > 0)
			.TakeWhile(message => GetTierOrZero(message) < tier)
			.Reverse()];

		_version++;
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

	private int GetTierOrZero(IDiscordMessage message)
	{
		return message.Embeds is { Count: > 0 } ? TierText.ReadTitle(message.Embeds[0].Title, _discordMessageUtils) : 0;
	}

	public List<IDiscordMessage> GetTierMessages(int tier, IReadOnlyList<IDiscordMessage> messages)
	{
		return [.. messages.Reverse().Where(message => GetTierOrZero(message) == tier)];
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

	/// <summary>
	/// Writes the entries to a tier message. Only call this as part of a change (see <see cref="ChangeHallOfFame"/>).
	/// </summary>
	/// <returns><c>false</c> when the message could not be edited; the error is logged and the message gets the maintenance reaction.</returns>
	internal async Task<bool> EditHOFMessage(IDiscordMessage message, List<Tuple<string, List<TankHof>>> tierHOF)
	{
		_version++;

		try
		{
			DiscordEmbedBuilder newDiscEmbedBuilder = new()
			{
				Color = Constants.HOF_COLOR,
				Description = tierHOF.Exists(item => item.Item2.Count > 0) ? string.Empty : EmptyTierText
			};

			// The tier of the message itself, so a tier without entries keeps its title; the entries only decide when the title is unreadable.
			int tier = GetTierOrZero(message);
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
					string player = sortedTankHofList[i].Speler.Replace("\\", string.Empty).EscapeUserText().Replace('_', Constants.UNDERSCORE_REPLACEMENT_CHAR);
					sb.AppendLine($"{i + 1}. [{player}]({sortedTankHofList[i].Link}) `{sortedTankHofList[i].Damage} dmg`");
				}

				// Not escaped for markdown: the player names have no underscores left, and the links must stay intact.
				newDiscEmbedBuilder.AddField(item.Item1, sb.ToString());
			}

			newDiscEmbedBuilder.Title = TierText.Format(tier);

			IDiscordEmbed embed = new DiscordEmbedWrapper(newDiscEmbedBuilder.Build());
			await message.ModifyAsync(embed);
			return true;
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

		return false;
	}

	public async Task<List<Tuple<string, List<TankHof>>>> GetTankHofsPerPlayer(IDiscordGuild guild)
	{
		List<Tuple<string, List<TankHof>>> players = [];

		if (Guard.ReturnIfNull(guild.GetChannel(_options.ChannelIds.HallOfFame), _logger, HallOfFameChannelName, out IDiscordChannel hallOfFameChannel))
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

	public Task<List<int>> RemovePlayer(IDiscordChannel hallOfFameChannel, string playerName)
	{
		return EditTierMessages(hallOfFameChannel, "nlbe removeplayerhof", tanks =>
		{
			// A tank without entries left is removed from the message.
			int removed = tanks.Sum(tank => tank.Item2.RemoveAll(entry => entry.Speler.Equals(playerName)));
			return removed > 0;
		});
	}

	public Task<List<int>> RenamePlayer(IDiscordChannel hallOfFameChannel, string oldName, string newName)
	{
		return EditTierMessages(hallOfFameChannel, "nlbe renameplayerhof", tanks =>
		{
			List<TankHof> entries = [.. tanks.SelectMany(tank => tank.Item2).Where(entry => entry.Speler.Equals(oldName))];
			entries.ForEach(entry => entry.Speler = newName);
			return entries.Count > 0;
		});
	}

	public async Task<HofUpdateResult> UpdateTanksAndTitles(IDiscordGuild guild, bool preview = false)
	{
		if (Guard.ReturnIfNull(guild.GetChannel(_options.ChannelIds.HallOfFame), _logger, HallOfFameChannelName, out IDiscordChannel hallOfFameChannel))
		{
			return new HofUpdateResult { Problem = HofUpdateProblem.ChannelMissing };
		}

		// Not in the change: loading the tanks can be slow.
		IReadOnlyCollection<WotbVehicle> vehicles = await GetVehicles();

		if (!vehicles.Any(vehicle => vehicle.Aliases.Count > 0))
		{
			_logger.LogWarning("Hall of Fame not updated: the other names of the tanks are not known.");
			return new HofUpdateResult { Problem = HofUpdateProblem.TanksUnknown };
		}

		return await ChangeHallOfFame(() => UpdateTierMessages(hallOfFameChannel, vehicles, preview));
	}

	private async Task<HofUpdateResult> UpdateTierMessages(IDiscordChannel hallOfFameChannel, IReadOnlyCollection<WotbVehicle> vehicles, bool preview)
	{
		List<IDiscordMessage> messages = await ReadTierMessages(hallOfFameChannel);

		if (!messages.TrueForAll(IsOwnMessage))
		{
			return new HofUpdateResult { Problem = HofUpdateProblem.ForeignMessages };
		}

		HofUpdateResult result = new();
		List<TierMessageUpdate> changes = [];

		foreach (IDiscordMessage message in messages)
		{
			try
			{
				List<Tuple<string, List<TankHof>>> tanks = ConvertHOFMessageToTupleListAsync(message, GetTierOrZero(message)) ?? [];

				TierMessageUpdate update = UpdateTierMessage(message, tanks, messages, vehicles, result);

				if (update.HasOldTitle || update.Renames.Count > 0)
				{
					changes.Add(update);
				}
			}
			catch (Exception ex)
			{
				result.Failed++;
				_logger.LogError(ex, "Hall of Fame message {MessageId} ({Title}) could not be read and is not updated.", message.Id, message.Embeds[0].Title);
			}
		}

		if (preview || changes.Count == 0)
		{
			changes.ForEach(result.Add);
			return result;
		}

		await SaveBackup(messages, "nlbe updatehof");

		foreach (TierMessageUpdate change in changes)
		{
			if (await EditHOFMessage(change.Message, change.Tanks))
			{
				result.Add(change);
			}
			else
			{
				result.Failed++;
			}
		}

		foreach (HofTankRename rename in result.Renames)
		{
			_logger.LogInformation("Renamed the tank {OldName} of tier {Tier} in the Hall of Fame to {VehicleName}.", rename.OldName, rename.Tier, rename.NewName);
		}

		_logger.LogInformation("Hall of Fame updated: {MessageCount} message(s) edited, {RenameCount} tank(s) renamed, {TitleCount} title(s) changed, {FailedCount} failed.",
			result.Messages, result.Renames.Count, result.Titles, result.Failed);
		return result;
	}

	/// <summary>
	/// Updates the names in <paramref name="tanks"/>, without editing the message.
	/// </summary>
	private TierMessageUpdate UpdateTierMessage(IDiscordMessage message, List<Tuple<string, List<TankHof>>> tanks, List<IDiscordMessage> messages, IReadOnlyCollection<WotbVehicle> vehicles, HofUpdateResult result)
	{
		int tier = GetTierOrZero(message);
		TierMessageUpdate update = new(message, tanks, message.Embeds[0].Title != TierText.Format(tier));

		foreach (Tuple<string, List<TankHof>> tank in tanks.ToList())
		{
			string? name = TankNames.FindByName(vehicles, tank.Item1)?.Name;

			if (name == null || name == tank.Item1)
			{
				continue;
			}

			if (messages.Exists(other => other.Id != message.Id && GetTierOrZero(other) == tier && HasTank(other, name)))
			{
				result.NotRenamed.Add(new HofTankRename(tier, tank.Item1, name, IsMerged: false));
				continue;
			}

			update.Renames.Add(new HofTankRename(tier, tank.Item1, name, RenameTank(tanks, tank, name, update.DroppedEntries)));
		}

		return update;
	}

	private static bool HasTank(IDiscordMessage message, string name)
	{
		return message.Embeds.Any(embed => embed.Fields?.Any(field => string.Equals(field.Name, name, StringComparison.OrdinalIgnoreCase)) == true);
	}

	/// <summary>
	/// Gives the tank its new name. When the message has the tank under both names, the best entries of both are kept.
	/// </summary>
	/// <returns>Whether the message had the tank under both names.</returns>
	private static bool RenameTank(List<Tuple<string, List<TankHof>>> tanks, Tuple<string, List<TankHof>> tank, string name, List<TankHof> droppedEntries)
	{
		Tuple<string, List<TankHof>>? current = tanks.Find(other => other != tank && string.Equals(other.Item1, name, StringComparison.OrdinalIgnoreCase));

		if (current == null)
		{
			tanks[tanks.IndexOf(tank)] = new Tuple<string, List<TankHof>>(name, tank.Item2);
			return false;
		}

		List<TankHof> entries = SortByDamageDescending(current.Item2.Concat(tank.Item2).DistinctBy(entry => GetReplayId(entry.Link)));
		droppedEntries.AddRange(entries.Skip(Constants.HOF_AMOUNT_PER_TANK));
		tanks[tanks.IndexOf(current)] = new Tuple<string, List<TankHof>>(name, [.. entries.Take(Constants.HOF_AMOUNT_PER_TANK)]);
		tanks.Remove(tank);
		return true;
	}

	/// <summary>
	/// The tier messages, oldest first.
	/// </summary>
	private async Task<List<IDiscordMessage>> ReadTierMessages(IDiscordChannel hallOfFameChannel)
	{
		IReadOnlyList<IDiscordMessage> messages = await hallOfFameChannel.GetMessagesAsync(HofMessageHistoryLimit) ?? [];
		return [.. messages.Reverse().Where(message => GetTierOrZero(message) > 0)];
	}

	/// <summary>
	/// Saves the tier messages before a command changes them. Only call this as part of a change (see <see cref="ChangeHallOfFame"/>),
	/// so nothing changes in between. Without tier messages there is nothing to save: an empty backup would only hide the previous one.
	/// </summary>
	/// <param name="messages">The tier messages, oldest first.</param>
	/// <exception cref="HofBackupFailedException">The backup could not be saved; the change must not be made.</exception>
	private async Task SaveBackup(List<IDiscordMessage> messages, string reason)
	{
		if (messages.Count > 0 && !await _backupStore.SaveAsync(new HofBackup(DateTimeOffset.UtcNow, reason, [.. messages.Select(CreateBackup)])))
		{
			throw new HofBackupFailedException();
		}
	}

	private static HofBackupMessage CreateBackup(IDiscordMessage message)
	{
		IDiscordEmbed embed = message.Embeds[0];
		return new HofBackupMessage(message.Id, embed.Title, embed.Description ?? string.Empty,
			[.. (embed.Fields ?? []).Select(field => new HofBackupField(field.Name, field.Value, field.Inline))]);
	}

	public async Task<HofBackupResult> PreviewBackup(IDiscordGuild guild, int number = 0)
	{
		IReadOnlyList<HofBackup> backups = await _backupStore.ReadRecentAsync();

		if (backups.Count == 0)
		{
			return new HofBackupResult { Problem = HofUpdateProblem.NoBackup };
		}

		if (number < 0 || number > backups.Count)
		{
			return new HofBackupResult { Problem = HofUpdateProblem.UnknownBackup };
		}

		HofBackupResult result = await RestoreBackup(guild, backups[Math.Max(number - 1, 0)], preview: true);

		for (int i = 1; number == 0 && i < backups.Count && result.Problem == HofUpdateProblem.None && result.Messages == 0; i++)
		{
			result = await RestoreBackup(guild, backups[i], preview: true);
		}

		result.RecentBackups = backups;
		return result;
	}

	public async Task BackUpWhenChanged(IDiscordGuild guild)
	{
		if (Guard.ReturnIfNull(guild.GetChannel(_options.ChannelIds.HallOfFame), _logger, HallOfFameChannelName, out IDiscordChannel hallOfFameChannel))
		{
			return;
		}

		IReadOnlyList<HofBackup> backups = await _backupStore.ReadRecentAsync();
		HofBackup? newest = backups.Count > 0 ? backups[0] : null;

		await ChangeHallOfFame(async () =>
		{
			List<IDiscordMessage> messages = await ReadTierMessages(hallOfFameChannel);
			bool isChanged = newest == null || messages.Count != newest.Messages.Count ||
							 messages.Zip(newest.Messages).Any(pair => !HasSameContent(CreateBackup(pair.First), pair.Second));

			if (isChanged)
			{
				await SaveBackup(messages, HofBackup.DailyReason);
			}
			else
			{
				_logger.LogDebug("Hall of Fame not backed up: it did not change since the backup of {Created:u}.", newest!.Created);
			}

			return isChanged;
		});
	}

	public Task<HofBackupResult> RestoreBackup(IDiscordGuild guild, HofBackup backup)
	{
		return RestoreBackup(guild, backup, preview: false);
	}

	private async Task<HofBackupResult> RestoreBackup(IDiscordGuild guild, HofBackup backup, bool preview)
	{
		return Guard.ReturnIfNull(guild.GetChannel(_options.ChannelIds.HallOfFame), _logger, HallOfFameChannelName, out IDiscordChannel hallOfFameChannel)
			? new HofBackupResult { Problem = HofUpdateProblem.ChannelMissing }
			: await ChangeHallOfFame(() => RestoreTierMessages(hallOfFameChannel, backup, preview));
	}

	private async Task<HofBackupResult> RestoreTierMessages(IDiscordChannel hallOfFameChannel, HofBackup backup, bool preview)
	{
		List<IDiscordMessage> messages = await ReadTierMessages(hallOfFameChannel);

		if (!messages.TrueForAll(IsOwnMessage))
		{
			return new HofBackupResult { Problem = HofUpdateProblem.ForeignMessages };
		}

		HofBackupResult result = new() { Backup = backup };
		List<Func<Task>> changes = [];

		// By position and not by ID: a new tier message moves the content of the others, and nlbe migratehof posts them again.
		for (int i = 0; i < Math.Max(messages.Count, backup.Messages.Count); i++)
		{
			IDiscordMessage? message = i < messages.Count ? messages[i] : null;
			HofBackupMessage? saved = i < backup.Messages.Count ? backup.Messages[i] : null;

			if (saved == null)
			{
				changes.Add(message!.DeleteAsync);
			}
			else if (message == null)
			{
				changes.Add(() => hallOfFameChannel.SendMessageAsync(null!, CreateEmbed(saved)));
			}
			else if (!HasSameContent(CreateBackup(message), saved))
			{
				changes.Add(() => message.ModifyAsync(CreateEmbed(saved)));
			}
		}

		HashSet<string> savedReplays = [.. backup.Messages.SelectMany(ReadEntries).Select(entry => GetReplayId(entry.Link))];
		result.LostEntries.AddRange(messages.Select(CreateBackup).SelectMany(ReadEntries).Where(entry => !savedReplays.Contains(GetReplayId(entry.Link))));
		result.Messages = changes.Count;

		if (preview || changes.Count == 0)
		{
			return result;
		}

		await SaveBackup(messages, "nlbe restorehof");

		_version++;

		foreach (Func<Task> change in changes)
		{
			try
			{
				await change();
			}
			catch (Exception ex)
			{
				result.Failed++;
				result.Messages--;
				_logger.LogError(ex, "A Hall of Fame message could not be put back from the backup of {Created:u}.", backup.Created);
			}
		}

		_logger.LogInformation("Hall of Fame put back from the backup of {Created:u}: {MessageCount} message(s) changed, {LostCount} newer score(s) removed, {FailedCount} failed.",
			backup.Created, result.Messages, result.LostEntries.Count, result.Failed);
		return result;
	}

	private static bool HasSameContent(HofBackupMessage current, HofBackupMessage saved)
	{
		return current.Title == saved.Title && current.Description == saved.Description && current.Fields.SequenceEqual(saved.Fields);
	}

	private static DiscordEmbedWrapper CreateEmbed(HofBackupMessage saved)
	{
		DiscordEmbedBuilder builder = new()
		{
			Color = Constants.HOF_COLOR,
			Title = saved.Title,
			Description = saved.Description
		};

		foreach (HofBackupField field in saved.Fields)
		{
			builder.AddField(field.Name, field.Value, field.Inline);
		}

		return new DiscordEmbedWrapper(builder.Build());
	}

	/// <summary>
	/// The entries of a tier message, to compare them. A message that cannot be read has none.
	/// </summary>
	private List<TankHof> ReadEntries(HofBackupMessage saved)
	{
		try
		{
			int tier = TierText.ReadTitle(saved.Title, _discordMessageUtils);
			return [.. CreateEmbed(saved).Fields.SelectMany(field => ParseField(field, tier))];
		}
		catch (Exception ex)
		{
			_logger.LogWarning(ex, "The entries of Hall of Fame message {MessageId} ({Title}) could not be compared with the backup.", saved.Id, saved.Title);
			return [];
		}
	}

	/// <summary>
	/// Reads every tier message and writes back the ones that <paramref name="change"/> changed, after saving a backup.
	/// </summary>
	/// <param name="reason">The command that makes the change, for the backup.</param>
	/// <param name="change">Changes the tanks of a tier message; returns whether there was anything to change.</param>
	/// <returns>The tier of every changed message.</returns>
	private Task<List<int>> EditTierMessages(IDiscordChannel hallOfFameChannel, string reason, Func<List<Tuple<string, List<TankHof>>>, bool> change)
	{
		return ChangeHallOfFame(async () =>
		{
			List<(int Tier, IDiscordMessage Message, List<Tuple<string, List<TankHof>>> Tanks)> changes = [];
			List<IDiscordMessage> messages = await ReadTierMessages(hallOfFameChannel);

			for (int tier = 1; tier <= 10; tier++)
			{
				foreach (IDiscordMessage message in GetTierMessages(tier, messages))
				{
					List<Tuple<string, List<TankHof>>> tanks = ConvertHOFMessageToTupleListAsync(message, tier) ?? [];

					if (change(tanks))
					{
						changes.Add((tier, message, tanks));
					}
				}
			}

			if (changes.Count > 0)
			{
				await SaveBackup(messages, reason);
			}

			foreach ((_, IDiscordMessage message, List<Tuple<string, List<TankHof>>> tanks) in changes)
			{
				await EditHOFMessage(message, tanks);
			}

			return changes.ConvertAll(item => item.Tier);
		});
	}

	public async Task<List<Tuple<int, IDiscordMessage>>> FindTierMessages(IDiscordChannel hallOfFameChannel)
	{
		IReadOnlyList<IDiscordMessage> messages = await hallOfFameChannel.GetMessagesAsync(HofMessageHistoryLimit);
		return [.. messages
			.Where(message => !message.Pinned)
			.Select(message => new Tuple<int, IDiscordMessage>(GetTierOrZero(message), message))
			.Where(tierMessage => tierMessage.Item1 > 0)];
	}

	public Task<bool> CreateOrCleanHOFMessages(IDiscordChannel HOFchannel)
	{
		return ChangeHallOfFame(() => ResetTierMessages(HOFchannel));
	}

	private async Task<bool> ResetTierMessages(IDiscordChannel HOFchannel)
	{
		// Read here and not by the caller: messages can be added or moved while the caller waits for a confirmation.
		List<Tuple<int, IDiscordMessage>> tiersFound = await FindTierMessages(HOFchannel);
		await SaveBackup(await ReadTierMessages(HOFchannel), "nlbe resethof");
		_version++;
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

	public async Task<HofMigrationPreview?> PreviewMigration(IDiscordGuild guild)
	{
		if (Guard.ReturnIfNull(guild.GetChannel(_options.ChannelIds.HallOfFame), _logger, HallOfFameChannelName, out IDiscordChannel hallOfFameChannel))
		{
			return null;
		}

		IReadOnlyList<IDiscordMessage> messages = await hallOfFameChannel.GetMessagesAsync(HofMessageHistoryLimit) ?? [];
		List<IDiscordMessage> hofMessages = [.. messages.Where(IsHOFMessage)];
		return new HofMigrationPreview(hofMessages.Count, hofMessages.Count(message => !IsOwnMessage(message)));
	}

	public Task<int?> MigrateHOFMessages(IDiscordGuild guild)
	{
		return ChangeHallOfFame(() => RepostHOFMessages(guild));
	}

	private async Task<int?> RepostHOFMessages(IDiscordGuild guild)
	{
		if (Guard.ReturnIfNull(guild.GetChannel(_options.ChannelIds.HallOfFame), _logger, HallOfFameChannelName, out IDiscordChannel hallOfFameChannel))
		{
			return null;
		}

		IReadOnlyList<IDiscordMessage> messages = await hallOfFameChannel.GetMessagesAsync(HofMessageHistoryLimit) ?? [];

		// Oldest first, so the reposted messages keep the tier order.
		List<IDiscordMessage> hofMessages = [.. messages.Where(IsHOFMessage).Reverse()];
		int foreignCount = hofMessages.Count(message => !IsOwnMessage(message));

		// Also when nothing is reposted: the command then only adds missing entries.
		await SaveBackup(hofMessages, "nlbe migratehof");

		if (foreignCount == 0)
		{
			_logger.LogInformation("Hall of Fame migration skipped: all {MessageCount} tier message(s) were posted by this bot.", hofMessages.Count);
			return 0;
		}

		_version++;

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

	public async Task<HofRestoreResult?> RestoreMissingEntries(IDiscordGuild guild, bool preview = false)
	{
		if (Guard.ReturnIfNull(guild.GetChannel(_options.ChannelIds.MasteryReplays), _logger, "Mastery Replays channel", out IDiscordChannel masteryReplaysChannel) ||
			Guard.ReturnIfNull(guild.CurrentMember, _logger, "bot's own server member", out IDiscordMember botMember))
		{
			return null;
		}

		// The bot only posted results and missed uploads since it joined the server; before that, another bot handled them.
		DateTimeOffset since = botMember.JoinedAt;
		List<IDiscordMessage> messages = await ReadMessagesSince(masteryReplaysChannel, since);
		_logger.LogInformation("{Action} the Hall of Fame from {MessageCount} message(s) in {ChannelName} since {Since:yyyy-MM-dd}.",
			preview ? "Previewing the restore of" : "Restoring", messages.Count, masteryReplaysChannel.Name, since);

		HofRestoreResult result = new();
		HofSnapshot snapshot = new(preview);
		HashSet<string> handledReactions = GetHandledUploadReactions();
		IReadOnlyCollection<WotbVehicle> vehicles = await GetVehicles();

		foreach (IDiscordMessage message in messages)
		{
			try
			{
				if (IsOwnMessage(message))
				{
					await RestoreResult(guild, message, result, snapshot, vehicles);
				}
				else if (IsMissedUpload(message, handledReactions))
				{
					await ProcessMissedUpload(guild, masteryReplaysChannel, message, result, snapshot);
				}
			}
			catch (Exception ex)
			{
				result.Failed++;
				_logger.LogError(ex, "Error while restoring the Hall of Fame from message {MessageId}.", message.Id);
			}
		}

		_logger.LogInformation("{Action}: {Restored} result(s) added, {AlreadyPresent} already present, {NotGoodEnough} no longer good enough, {Failed} failed; {UploadsProcessed} missed upload(s) checked, {UploadsSkipped} skipped.",
			preview ? "Hall of Fame restore preview" : "Hall of Fame restored",
			result.Restored, result.AlreadyPresent, result.NotGoodEnough, result.Failed, result.UploadsProcessed, result.UploadsSkipped);
		return result;
	}

	public async Task<HofRestoreResult?> ProcessMissedUploads(IDiscordGuild guild, DateTimeOffset since, DateTimeOffset until)
	{
		if (Guard.ReturnIfNull(guild.GetChannel(_options.ChannelIds.MasteryReplays), _logger, "Mastery Replays channel", out IDiscordChannel masteryReplaysChannel))
		{
			return null;
		}

		HofMigrationPreview? migration = await PreviewMigration(guild);

		if (migration == null)
		{
			return null;
		}

		if (migration.ForeignMessages > 0)
		{
			// The bot can only edit its own messages, so the replays could not be added to the Hall of Fame.
			_logger.LogError("Missed replay uploads not checked: {ForeignCount} Hall of Fame tier message(s) were posted by another bot. Run nlbe migratehof first.", migration.ForeignMessages);
			return null;
		}

		List<IDiscordMessage> messages = await ReadMessagesSince(masteryReplaysChannel, since);
		HofRestoreResult result = new();
		HofSnapshot snapshot = new(false);
		HashSet<string> handledReactions = GetHandledUploadReactions();

		// Uploads posted after the check started are handled as they come in.
		foreach (IDiscordMessage message in messages.Where(message => message.CreationTimestamp < until && IsMissedUpload(message, handledReactions)))
		{
			try
			{
				await ProcessMissedUpload(guild, masteryReplaysChannel, message, result, snapshot);
			}
			catch (Exception ex)
			{
				result.Failed++;
				_logger.LogError(ex, "Error while checking missed replay upload {MessageId}.", message.Id);
			}
		}

		_logger.LogInformation("Checked {MessageCount} message(s) in {ChannelName} since {Since:yyyy-MM-dd HH:mm} for missed replay uploads: {UploadsProcessed} checked, {UploadsSkipped} skipped, {Failed} failed.",
			messages.Count, masteryReplaysChannel.Name, since, result.UploadsProcessed, result.UploadsSkipped, result.Failed);
		return result;
	}

	/// <summary>
	/// Reads the channel history in pages, back to the given moment.
	/// </summary>
	/// <returns>The messages posted since then, oldest first.</returns>
	internal static async Task<List<IDiscordMessage>> ReadMessagesSince(IDiscordChannel channel, DateTimeOffset since)
	{
		List<IDiscordMessage> messages = [];
		IReadOnlyList<IDiscordMessage> page = await channel.GetMessagesAsync(HofMessageHistoryLimit) ?? [];

		while (page.Count > 0)
		{
			messages.AddRange(page.Where(message => message.CreationTimestamp >= since));
			IDiscordMessage oldest = page[^1];

			if (page.Count < HofMessageHistoryLimit || oldest.CreationTimestamp < since)
			{
				break;
			}

			page = await channel.GetMessagesBeforeAsync(oldest.Id, HofMessageHistoryLimit) ?? [];
		}

		return [.. messages.OrderBy(message => message.CreationTimestamp)];
	}

	/// <summary>
	/// The tanks, to find the current name of a tank in an older message. Without them, the tanks keep the names in the messages.
	/// </summary>
	private async Task<IReadOnlyCollection<WotbVehicle>> GetVehicles()
	{
		Exception? exception = null;

		try
		{
			if (await _vehiclesRepository.GetAllAsync() is { } vehicles)
			{
				return vehicles.Values;
			}
		}
		catch (Exception ex)
		{
			exception = ex;
		}

		_logger.LogWarning(exception, "The list of tanks could not be loaded; the tanks in the Hall of Fame keep the names they have.");
		return [];
	}

	/// <summary>
	/// The entry with the current name of its tank.
	/// </summary>
	private static TankHof WithCurrentTankName(TankHof entry, IReadOnlyCollection<WotbVehicle> vehicles)
	{
		return TankNames.FindByName(vehicles, entry.Tank) is { } vehicle
			? new TankHof(entry.Link, entry.Speler, vehicle.Name, entry.Damage, entry.Tier) { OtherTankNames = vehicle.Aliases }
			: entry;
	}

	/// <summary>
	/// Adds the entry of a result that reports a Hall of Fame position to the Hall of Fame, when it is not in it.
	/// </summary>
	private async Task RestoreResult(IDiscordGuild guild, IDiscordMessage message, HofRestoreResult result, HofSnapshot snapshot, IReadOnlyCollection<WotbVehicle> vehicles)
	{
		ParsedReplayResult? parsed = (message.Embeds ?? [])
			.Select(embed => ReplayResultParser.Parse(embed.Title, embed.Description, tier => TierText.Read(tier, _discordMessageUtils)))
			.FirstOrDefault(parsedResult => parsedResult != null);

		if (parsed == null)
		{
			return; // Not a result with a Hall of Fame position.
		}

		if (parsed.Entry == null)
		{
			result.Failed++;
			_logger.LogWarning("Result {MessageId} reports Hall of Fame position {Position}, but its link, player, tank, tier or damage could not be read.", message.Id, parsed.Position);
			return;
		}

		TankHof entry = WithCurrentTankName(parsed.Entry, vehicles);
		HofEntryResult entryResult = await AddEntry(guild, entry, GetReplayId(entry.Link), snapshot);

		switch (entryResult.Status)
		{
			case HofEntryStatus.Added:
				result.Restored++;
				result.RestoredEntries.Add(new HofRestoredEntry(entry, entryResult.Position));

				if (snapshot.IsPreview)
				{
					_logger.LogDebug("Preview: result {MessageId} of {PlayerName} in the {VehicleName} would be restored at position {Position}.", message.Id, entry.Speler, entry.Tank, entryResult.Position);
				}
				else
				{
					_logger.LogInformation("Restored the Hall of Fame entry of {PlayerName} in the {VehicleName} ({Damage} damage) from result {MessageId}: position {Position}.",
						entry.Speler, entry.Tank, entry.Damage, message.Id, entryResult.Position);
				}

				break;
			case HofEntryStatus.AlreadyPresent:
				result.AlreadyPresent++;
				_logger.LogDebug("Result {MessageId} of {PlayerName} is already in the Hall of Fame.", message.Id, entry.Speler);
				break;
			case HofEntryStatus.NotGoodEnough:
				result.NotGoodEnough++;
				_logger.LogInformation("Result {MessageId} of {PlayerName} in the {VehicleName} not restored: {Damage} damage no longer beats the lowest entry ({LowestDamage}).",
					message.Id, entry.Speler, entry.Tank, entry.Damage, entryResult.LowestDamage);
				break;
			default:
				result.Failed++;
				_logger.LogWarning("Result {MessageId} of {PlayerName} in the {VehicleName} not restored: {Status}.", message.Id, entry.Speler, entry.Tank, entryResult.Status);
				break;
		}
	}

	/// <summary>
	/// The reactions the bot leaves on an upload once it is done with it (see <see cref="HofAfterUpload"/>).
	/// </summary>
	private HashSet<string> GetHandledUploadReactions()
	{
		return [.. new[] { ":thumbsup:", ":thumbsdown:", Constants.ERROR_REACTION }
			.Select(name => _discordMessageUtils.GetDiscordEmoji(name)?.Name)
			.OfType<string>()];
	}

	/// <summary>
	/// A replay upload by a member that the bot never finished, for example because it was offline or hung: it has
	/// none of the reactions the bot leaves when done. Uploads that only have the in-progress reaction count too.
	/// </summary>
	internal static bool IsMissedUpload(IDiscordMessage message, HashSet<string> handledReactions)
	{
		return message.Author?.IsBot == false &&
			   message.Attachments?.Any(ReplayFile.IsReplay) == true &&
			   !(message.Reactions ?? []).Any(reaction => handledReactions.Contains(reaction.Emoji.Name));
	}

	private async Task ProcessMissedUpload(IDiscordGuild guild, IDiscordChannel channel, IDiscordMessage message, HofRestoreResult result, HofSnapshot snapshot)
	{
		IDiscordMember? member = await guild.GetMemberAsync(message.Author.Id);

		// Compare IDs: the wrappers are created on every access, so two wrappers of the same role are different objects.
		if (member == null || !member.Roles.Any(role => role.Id == _options.RoleIds.Nlbe || role.Id == _options.RoleIds.Nlbe2))
		{
			result.UploadsSkipped++;
			_logger.LogInformation("Missed replay upload {MessageId} of {Username} skipped: the author is no longer an NLBE member.", message.Id, message.Author.Username);
			return;
		}

		string fileName = ReplayFile.CleanFileName(message.Attachments.First(ReplayFile.IsReplay).FileName);
		result.UploadsProcessed++;
		result.MissedUploads.Add(new HofMissedUpload(InGameName.Of(member), message.CreationTimestamp, fileName));

		if (snapshot.IsPreview)
		{
			// Whether the replay makes it into the Hall of Fame is only known after WotInspector has read it.
			_logger.LogDebug("Preview: missed replay upload {MessageId} of {Username} would be checked for the Hall of Fame.", message.Id, member.Username);
			return;
		}

		_logger.LogInformation("Checking missed replay upload {MessageId} of {Username} from {Posted:yyyy-MM-dd HH:mm} for the Hall of Fame.", message.Id, member.Username, message.CreationTimestamp);
		await ProcessUpload(guild, channel, message, member);
		// The upload went through the normal flow, which may have changed the Hall of Fame.
		snapshot.Invalidate();
	}

	private static bool IsHOFMessage(IDiscordMessage message)
	{
		return message.Embeds != null && message.Embeds.Count > 0 && TierText.HasLabel(message.Embeds[0].Title);
	}

	private bool IsOwnMessage(IDiscordMessage message)
	{
		return message.Author?.Id == _options.BotUserId;
	}

	private IDiscordEmbed CreateHOFResetEmbed(int tier)
	{
		return _messageService.CreateStandardEmbed(TierText.Format(tier), EmptyTierText, Constants.HOF_COLOR);
	}

	public static TankHof InitializeTankHof(WotInspectorBattle battle, WotbVehicle vehicle)
	{
		return new TankHof(battle.DetailsUrl, battle.PlayerName, vehicle.Name, battle.DamageMade, vehicle.Tier)
		{
			OtherTankNames = vehicle.Aliases
		};
	}

	/// <summary>
	/// Checks a replay uploaded by a clan member for the Hall of Fame: posts the result as a reply to the upload and
	/// reacts on the upload when done.
	/// </summary>
	/// <returns><c>false</c> when the message has no replay.</returns>
	public async Task<bool> ProcessUpload(IDiscordGuild guild, IDiscordChannel channel, IDiscordMessage message, IDiscordMember member)
	{
		IDiscordAttachment? replayAttachment = message.Attachments?.FirstOrDefault(ReplayFile.IsReplay);

		if (replayAttachment == null)
		{
			return false;
		}

		string fileName = ReplayFile.CleanFileName(replayAttachment.FileName);

		if (!_uploadsInProgress.TryAdd(message.Id, 0))
		{
			// For example a missed upload found after a reconnect, while the check that started before it is still running.
			_logger.LogDebug("Replay {FileName} from {Username} is already being checked; not checked again.", fileName, member.Username);
			return true;
		}

		try
		{
			_logger.LogInformation("Replay {FileName} from {Username} received in {ChannelName}; checking it for the Hall of Fame.", fileName, member.Username, channel.Name);
			await _messageService.ConfirmCommandExecuting(message);
			Tuple<string, IDiscordMessage?> returnedTuple = await Handle(string.Empty, replayAttachment, channel, guild, member, message);
			_logger.LogInformation("Hall of Fame check of replay {FileName} finished: {Result}", fileName, string.IsNullOrEmpty(returnedTuple.Item1) ? "no message" : returnedTuple.Item1);
			await HofAfterUpload(returnedTuple, message);
			return true;
		}
		finally
		{
			_uploadsInProgress.TryRemove(message.Id, out _);
		}
	}

	/// <summary>
	/// Replaces the in-progress reaction on the uploaded replay with a thumbs up or down. The result message stays as it
	/// is, so the congratulations stay visible. A result with text, or without a result message, means the replay was not
	/// processed.
	/// </summary>
	public async Task HofAfterUpload(Tuple<string, IDiscordMessage?> returnedTuple, IDiscordMessage uploadMessage)
	{
		await uploadMessage.DeleteReactionsEmojiAsync(_discordMessageUtils.GetDiscordEmoji(Constants.IN_PROGRESS_REACTION)!);
		IDiscordMessage? resultMessage = returnedTuple.Item2;

		if (returnedTuple.Item1 == RetryableResult)
		{
			IDiscordEmoji retryEmoji = _discordMessageUtils.GetDiscordEmoji(Constants.RETRY_REACTION)!;

			if (!HasRetryReaction(uploadMessage))
			{
				// The first failure: the next catch-up or restore checks the upload once more.
				_logger.LogWarning("The Hall of Fame could not be changed for upload {MessageId}; marked it to be checked again.", uploadMessage.Id);
				await uploadMessage.CreateReactionAsync(retryEmoji);
				return;
			}

			// Failed again after the retry: this is final, so there is no retry loop.
			_logger.LogError("The Hall of Fame could not be changed for upload {MessageId} on the second attempt either; it is not checked again.", uploadMessage.Id);
			await uploadMessage.DeleteReactionsEmojiAsync(retryEmoji);
		}

		if (!returnedTuple.Item1.Equals(string.Empty) || resultMessage == null)
		{
			await uploadMessage.CreateReactionAsync(_discordMessageUtils.GetDiscordEmoji(Constants.ERROR_REACTION)!);
			return;
		}

		string reaction = IsAddedToHof(resultMessage) ? ":thumbsup:" : ":thumbsdown:";
		await uploadMessage.CreateReactionAsync(_discordMessageUtils.GetDiscordEmoji(reaction)!);
	}

	/// <summary>
	/// Whether the result message says the replay was added: its card has a position (see <see cref="HofResultText.Added"/>), or in a result of an older version the title is "Hoera!".
	/// </summary>
	private static bool IsAddedToHof(IDiscordMessage resultMessage)
	{
		return (resultMessage.Embeds ?? []).Any(embed => HofResultText.ReadPosition(embed.Description) > 0 || embed.Title?.Contains("hoera", StringComparison.OrdinalIgnoreCase) == true);
	}

	/// <summary>
	/// What the member is told after a failed Hall of Fame change: the first time the bot tries again later, after that
	/// (the upload has the retry reaction) the member has to act.
	/// </summary>
	private string GetRetryNote(IDiscordMessage upload)
	{
		return HasRetryReaction(upload)
			? " Vraag een moderator om hulp of plaats de replay later opnieuw."
			: " De bot probeert het later nog een keer.";
	}

	private bool HasRetryReaction(IDiscordMessage upload)
	{
		string? retryEmojiName = _discordMessageUtils.GetDiscordEmoji(Constants.RETRY_REACTION)?.Name;
		return (upload.Reactions ?? []).Any(reaction => reaction.Emoji.Name == retryEmojiName);
	}

	/// <summary>
	/// The result of a replay that could not be added because the Hall of Fame could not be changed (now): <see cref="HofAfterUpload"/>
	/// marks the upload to be checked again by the next catch-up or <c>nlbe migratehof</c>.
	/// </summary>
	private static Tuple<string, IDiscordMessage?> ToRetryableResult(IDiscordMessage? message)
	{
		return new Tuple<string, IDiscordMessage?>(RetryableResult, message);
	}

	/// <summary>
	/// The result of a replay that was rejected; <paramref name="message"/> tells the member why.
	/// </summary>
	private static Tuple<string, IDiscordMessage?> ToRejectedResult(IDiscordMessage? message)
	{
		return new Tuple<string, IDiscordMessage?>(RejectedResult, message);
	}

	/// <summary>
	/// The result of a replay that was compared with the Hall of Fame; <paramref name="message"/> tells whether it was added.
	/// </summary>
	private static Tuple<string, IDiscordMessage?> ToResult(IDiscordMessage? message)
	{
		return new Tuple<string, IDiscordMessage?>(string.Empty, message);
	}
}
