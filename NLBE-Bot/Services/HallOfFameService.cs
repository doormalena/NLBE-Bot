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
	/// A message of a tier with its tanks, which a change adapts before it writes them.
	/// </summary>
	private sealed record TierMessage(IDiscordMessage Message, List<Tuple<string, List<TankHof>>> Tanks);

	/// <summary>
	/// A tank to move from a tier to the one it has now.
	/// </summary>
	/// <param name="Names">The name of the tank and its other names, without those that another tank has too.</param>
	private sealed record TankMove(int OldTier, WotbVehicle Vehicle, string[] Names)
	{
		/// <summary>The lists under the old tier, with their messages.</summary>
		public List<(TierMessageUpdate Update, Tuple<string, List<TankHof>> Tank)> Sources { get; } = [];

		/// <summary>The scores that are not in the best ones of all lists together.</summary>
		public List<TankHof> DroppedEntries { get; } = [];

		public bool IsMerged
		{
			get; set;
		}

		public bool IsListOfTank(Tuple<string, List<TankHof>> tank)
		{
			return Names.Contains(tank.Item1, StringComparer.OrdinalIgnoreCase);
		}
	}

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

	public async Task<Tuple<string, IDiscordMessage?>> Handle(string title, ReplaySource replay, IDiscordChannel channel, IDiscordGuild guild, IDiscordMember member, IDiscordMessage lastCreatedDiscordMessage)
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
			replayInfo = await _replayService.GetReplayInfo(title, replay, member);
		}
		catch (ReplayRefusedException ex)
		{
			// Logged by the attachment service; the member is told why.
			await _messageService.SendMessage(channel, member, guild.Name, ex.Message, MessageSeverity.Warning);
			return new Tuple<string, IDiscordMessage?>(ex.Message, null);
		}

		if (replayInfo == null)
		{
			_logger.LogWarning("Replay {FileName} of {Username} could not be read; Hall of Fame check skipped.", replay.Name, member.Username);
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

		// Only for new replays, so not in AddEntry: scores from before this rule are restored without looking at the battle.
		if (!IsGoodEnoughBattle(battle))
		{
			_logger.LogInformation("Replay {BattleId} of {PlayerName} rejected for the Hall of Fame: no mastery badge and not the most damage in this battle.", battle.Id, ReplayFile.CleanText(battle.PlayerName));
			IDiscordMessage? rejection = await _messageService.SaySomethingWentWrong(channel, member, guild.Name, "**Deze replay telt niet mee voor de Hall Of Fame. Je hebt in de battle minstens een mastery badge van de 3e klasse nodig, of de meeste damage van alle spelers. Plaats een replay die daaraan voldoet.**", MessageSeverity.Warning);
			return await ShowReplayResult(guild, battle, channel, rejection);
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
	/// Whether the player earned a mastery badge or did the most damage of all players. A tournament battle always counts, because
	/// players can't earn a mastery badge in it. When WotInspector does not say which badge
	/// was earned, the battle counts, so a change at WotInspector does not refuse every replay.
	/// </summary>
	private bool IsGoodEnoughBattle(WotInspectorBattle battle)
	{
		if (battle.IsTournament || battle.HasMostDamage)
		{
			return true;
		}

		if (battle.EarnedMasteryBadge == null)
		{
			_logger.LogWarning("WotInspector does not say which mastery badge the player earned in replay {BattleId}; it is checked for the Hall of Fame without it.", battle.Id);
			return true;
		}

		return battle.EarnedMasteryBadge >= MasteryBadge.ThirdClass;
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
		if (Guard.ReturnIfNull(guild.GetChannel(_options.ChannelIds.HallOfFame), _logger, HallOfFameChannelName, out IDiscordChannel hallOfFameChannel) ||
			await ReadTier(hallOfFameChannel, entry.Tier, snapshot) is not { } currentTierMessages)
		{
			return new HofEntryResult(HofEntryStatus.NoTierMessage);
		}

		Dictionary<int, List<TierMessage>> tiers = ReadOtherTiers(entry.Tier, snapshot);
		tiers.Add(entry.Tier, currentTierMessages);
		int tier = FindListedTier(tiers, entry);
		List<TierMessage> tierMessages = tiers[tier];

		if (!snapshot.IsPreview && !await RemoveDoubleTanks(tier, tierMessages))
		{
			snapshot.Invalidate();
			return new HofEntryResult(HofEntryStatus.EditFailed);
		}

		if (tiers.Values.Any(messages => messages.Exists(message => ContainsReplay(message.Tanks, replayId))))
		{
			return new HofEntryResult(HofEntryStatus.AlreadyPresent);
		}

		TierMessage? target = tierMessages.Find(message => FindTank(message.Tanks, entry) != null);
		Tuple<string, List<TankHof>> tank = target == null ? new(entry.Tank, []) : FindTank(target.Tanks, entry)!;

		// The scores under another tier count too: nlbe updatehof puts them together later.
		List<TankHof> allEntries = SortByDamageDescending(DistinctReplays(tank.Item2.Concat(GetEntriesInOtherTiers(tiers, tier, entry))));

		if (allEntries.Count >= Constants.HOF_AMOUNT_PER_TANK)
		{
			int lowestDamage = allEntries[Constants.HOF_AMOUNT_PER_TANK - 1].Damage;

			if (lowestDamage >= entry.Damage)
			{
				return new HofEntryResult(HofEntryStatus.NotGoodEnough, LowestDamage: lowestDamage);
			}
		}

		List<TankHof> sortedEntries = [.. SortByDamageDescending(tank.Item2.Append(entry)).Take(Constants.HOF_AMOUNT_PER_TANK)];
		tank.Item2.Clear();
		tank.Item2.AddRange(sortedEntries);
		int position = UpdatePlaces(SortByDamageDescending(allEntries.Append(entry)), entry.Link);

		target ??= await AddTank(hallOfFameChannel, tier, tank, tierMessages, snapshot);

		if (snapshot.IsPreview)
		{
			return new HofEntryResult(HofEntryStatus.Added, position); // A tank that fits in no tier message would get a new one.
		}

		if (target == null)
		{
			return new HofEntryResult(HofEntryStatus.NoTierMessage);
		}

		if (!await WriteTanks(hallOfFameChannel, tier, target, tierMessages, tank))
		{
			snapshot.Invalidate(); // The tanks in the snapshot no longer match the messages.
			return new HofEntryResult(HofEntryStatus.EditFailed);
		}

		return new HofEntryResult(HofEntryStatus.Added, position);
	}

	/// <summary>
	/// The tier that lists the tank of the entry: normally its current one. When the game moved the tank and only an old tier lists it,
	/// that one, so the tank keeps one list until <c>nlbe updatehof</c> moves it.
	/// </summary>
	private static int FindListedTier(Dictionary<int, List<TierMessage>> tiers, TankHof entry)
	{
		return tiers[entry.Tier].Exists(message => FindTank(message.Tanks, entry) != null)
			? entry.Tier
			: tiers.Where(tier => tier.Value.Exists(message => message.Tanks.Exists(tank => IsTankOf(tank, entry)))).Select(tier => tier.Key).FirstOrDefault(entry.Tier);
	}

	private static IEnumerable<TankHof> GetEntriesInOtherTiers(Dictionary<int, List<TierMessage>> tiers, int listedTier, TankHof entry)
	{
		return tiers.Where(tier => tier.Key != listedTier)
			.SelectMany(tier => tier.Value)
			.SelectMany(message => message.Tanks)
			.Where(tank => IsTankOf(tank, entry))
			.SelectMany(tank => tank.Item2);
	}

	/// <summary>
	/// Whether a list in another tier is of the tank of the entry. Only by its current name: two tanks can have the same other name.
	/// </summary>
	private static bool IsTankOf(Tuple<string, List<TankHof>> tank, TankHof entry)
	{
		return string.Equals(tank.Item1, entry.Tank, StringComparison.OrdinalIgnoreCase);
	}

	/// <summary>
	/// Adds a new tank to the first message of the tier that has room for it, or to a new message. Does not write its tanks yet.
	/// </summary>
	/// <returns><c>null</c> when there is no room in a preview, or when no message could be created.</returns>
	private async Task<TierMessage?> AddTank(IDiscordChannel hallOfFameChannel, int tier, Tuple<string, List<TankHof>> tank, List<TierMessage> tierMessages, HofSnapshot snapshot)
	{
		TierMessage? target = tierMessages.Find(message => HasRoomFor(message, tank, tier));

		if (target == null && !snapshot.IsPreview)
		{
			target = await CreateTierMessage(hallOfFameChannel, tier);
			snapshot.Invalidate(); // The lower tiers were moved, so the messages in the snapshot are outdated.
		}

		target?.Tanks.Add(tank);
		return target;
	}

	/// <summary>
	/// The messages of a tier with their tanks, oldest first; <c>null</c> when the channel cannot be read or changed.
	/// </summary>
	private async Task<List<TierMessage>?> ReadTier(IDiscordChannel hallOfFameChannel, int tier, HofSnapshot snapshot)
	{
		snapshot.Messages ??= await hallOfFameChannel.GetMessagesAsync(HofMessageHistoryLimit);

		if (snapshot.Messages == null)
		{
			return null;
		}

		// A preview runs before the migration, which reposts the messages of another bot.
		if (!snapshot.IsPreview && snapshot.Messages.Any(message => IsHOFMessage(message) && !IsOwnMessage(message)))
		{
			// Discord only lets a bot edit its own messages, e.g. after the bot application was replaced.
			_logger.LogError("The Hall of Fame channel contains tier messages posted by another bot, which this bot can't edit. Run `nlbe migratehof` to repost them.");
			return null;
		}

		return [.. GetTierMessages(tier, snapshot.Messages).Select(message => new TierMessage(message, GetTanks(message, tier, snapshot)))];
	}

	/// <summary>
	/// The messages of the other tiers, as read by <see cref="ReadTier"/>. A message that cannot be read is left out, so it only stops
	/// changes of its own tier.
	/// </summary>
	private Dictionary<int, List<TierMessage>> ReadOtherTiers(int currentTier, HofSnapshot snapshot)
	{
		Dictionary<int, List<TierMessage>> tiers = [];

		foreach (IDiscordMessage message in snapshot.Messages!)
		{
			int tier = GetTierOrZero(message);

			if (tier == 0 || tier == currentTier)
			{
				continue;
			}

			try
			{
				TierMessage tierMessage = new(message, GetTanks(message, tier, snapshot));

				if (!tiers.TryAdd(tier, [tierMessage]))
				{
					tiers[tier].Insert(0, tierMessage); // The oldest one first.
				}
			}
			catch (Exception ex)
			{
				_logger.LogWarning(ex, "Hall of Fame message {MessageId} of tier {Tier} could not be read; a score is not compared with the ones in it.", message.Id, tier);
			}
		}

		return tiers;
	}

	/// <summary>
	/// Removes a tank that is in two messages of the tier (see <see cref="TakeOutDoubleTanks"/>) from one of them.
	/// </summary>
	/// <returns><c>false</c> when a message could not be edited. It is not known then whether it still has the tank, so nothing else
	/// may be changed until the messages are read again.</returns>
	private async Task<bool> RemoveDoubleTanks(int tier, List<TierMessage> tierMessages)
	{
		foreach ((TierMessage message, List<Tuple<string, List<TankHof>>> doubles) in TakeOutDoubleTanks(tier, tierMessages))
		{
			if (!await EditHOFMessage(message.Message, message.Tanks))
			{
				return false;
			}

			_logger.LogInformation("Removed {TankCount} tank(s) from Hall of Fame message {MessageId} that another message of tier {Tier} has too.", doubles.Count, message.Message.Id, tier);
		}

		return true;
	}

	/// <summary>
	/// Takes a tank that is in two messages of the tier out of one of them, without editing the message. That happens when moving
	/// it to another message failed halfway. Only takes out the one whose scores the other one has too, or that no longer get a
	/// place next to the others.
	/// </summary>
	/// <param name="getName">Gives the current name of a tank, to find one that the messages have under different names; without it, only the same name counts.</param>
	/// <returns>The messages that changed, with the tanks that were taken out.</returns>
	private static List<(TierMessage Message, List<Tuple<string, List<TankHof>>> Doubles)> TakeOutDoubleTanks(int tier, List<TierMessage> tierMessages, Func<string, string>? getName = null)
	{
		List<(TierMessage Message, List<Tuple<string, List<TankHof>>> Doubles)> changed = [];

		// The fullest message first, so it gets room; otherwise the newest one, which is the copy.
		foreach (TierMessage message in tierMessages.AsEnumerable().Reverse().OrderByDescending(message => GetLength(tier, message.Tanks)).ToList())
		{
			List<Tuple<string, List<TankHof>>> doubles = message.Tanks.FindAll(tank => IsInAnotherMessage(tank, message, tierMessages, getName));

			if (doubles.Count > 0)
			{
				message.Tanks.RemoveAll(doubles.Contains);
				changed.Add((message, doubles));
			}
		}

		return changed;
	}

	/// <summary>
	/// Whether another message of the tier has the tank too, with scores that make this one redundant.
	/// </summary>
	private static bool IsInAnotherMessage(Tuple<string, List<TankHof>> tank, TierMessage message, List<TierMessage> tierMessages, Func<string, string>? getName = null)
	{
		return tierMessages.Exists(other => other != message && other.Tanks.Exists(otherTank => HasSameName(otherTank, tank, getName) && MakesRedundant(otherTank.Item2, tank.Item2)));
	}

	private static bool HasSameName(Tuple<string, List<TankHof>> first, Tuple<string, List<TankHof>> second, Func<string, string>? getName = null)
	{
		return string.Equals(getName?.Invoke(first.Item1) ?? first.Item1, getName?.Invoke(second.Item1) ?? second.Item1, StringComparison.OrdinalIgnoreCase);
	}

	/// <summary>
	/// Whether <paramref name="copy"/> has nothing to add to <paramref name="entries"/>.
	/// </summary>
	private static bool MakesRedundant(List<TankHof> entries, List<TankHof> copy)
	{
		bool isFull = entries.Count >= Constants.HOF_AMOUNT_PER_TANK;
		return copy.TrueForAll(entry => ContainsReplay(entries, GetReplayId(entry.Link)) || (isFull && entries.TrueForAll(other => other.Damage >= entry.Damage)));
	}

	/// <summary>
	/// Writes the tanks of a tier message. When they don't fit, some of them move to other messages of the tier. These are written first,
	/// so a failure never loses a score: at worst a tank is in both messages, until <see cref="RemoveDoubleTanks"/> removes one.
	/// </summary>
	/// <param name="tierMessages">All messages of the tier, with their tanks as they are or will be; a new message is added to it.</param>
	/// <param name="changedTank">A tank that must not move: when something fails, its new score is in no message instead of in one of the two.</param>
	private async Task<bool> WriteTanks(IDiscordChannel hallOfFameChannel, int tier, TierMessage target, List<TierMessage> tierMessages, Tuple<string, List<TankHof>>? changedTank = null)
	{
		target.Tanks.RemoveAll(tank => tank.Item2.Count == 0);
		List<Tuple<string, List<TankHof>>> remaining = [.. target.Tanks];

		while (GetLength(tier, remaining) > EmbedLength.Max && remaining.FindLast(tank => tank != changedTank) is { } tank)
		{
			_logger.LogInformation("Hall of Fame message {MessageId} of tier {Tier} would get {Length} of {MaxLength} characters; moving the {VehicleName} to another message.",
				target.Message.Id, tier, GetLength(tier, remaining), EmbedLength.Max, tank.Item1);

			if (!await MoveTank(hallOfFameChannel, tier, tank, target, tierMessages))
			{
				return false;
			}

			remaining.Remove(tank);
		}

		if (!await EditHOFMessage(target.Message, remaining))
		{
			return false;
		}

		target.Tanks.Clear();
		target.Tanks.AddRange(remaining);
		return true;
	}

	/// <summary>
	/// Adds the tank to another message of the tier that has room for it, or to a new one. Does not remove it from <paramref name="source"/>.
	/// </summary>
	private async Task<bool> MoveTank(IDiscordChannel hallOfFameChannel, int tier, Tuple<string, List<TankHof>> tank, TierMessage source, List<TierMessage> tierMessages)
	{
		if (IsInAnotherMessage(tank, source, tierMessages))
		{
			return true; // Moved before, but it could not be removed from the source then.
		}

		TierMessage? destination = tierMessages.Find(message => message != source && !message.Tanks.Exists(other => HasSameName(other, tank)) && HasRoomFor(message, tank, tier));

		if (destination == null)
		{
			destination = await CreateTierMessage(hallOfFameChannel, tier);

			if (destination == null)
			{
				return false;
			}

			tierMessages.Add(destination);
		}

		destination.Tanks.Add(tank);

		if (await EditHOFMessage(destination.Message, destination.Tanks))
		{
			return true;
		}

		destination.Tanks.Remove(tank);
		return false;
	}

	private static bool HasRoomFor(TierMessage message, Tuple<string, List<TankHof>> tank, int tier)
	{
		return message.Tanks.Count < MaxFieldsPerEmbed && GetLength(tier, [.. message.Tanks, tank]) <= EmbedLength.Max;
	}

	/// <summary>
	/// The length of a tier message with these tanks, as Discord counts it.
	/// </summary>
	private static int GetLength(int tier, List<Tuple<string, List<TankHof>>> tanks)
	{
		return EmbedLength.Of([TierText.Format(tier), .. tanks.SelectMany(tank => new[] { tank.Item1, FormatEntries(tank.Item2) })]);
	}

	/// <summary>
	/// The tanks of a tier message: as kept in the snapshot, or read from the message (and then kept in the snapshot).
	/// </summary>
	private static List<Tuple<string, List<TankHof>>> GetTanks(IDiscordMessage message, int tier, HofSnapshot snapshot)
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
		return tierHOF.Exists(tank => ContainsReplay(tank.Item2, replayId));
	}

	private static bool ContainsReplay(List<TankHof> entries, string replayId)
	{
		return entries.Exists(entry => GetReplayId(entry.Link) == replayId);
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

	private static IEnumerable<TankHof> DistinctReplays(IEnumerable<TankHof> entries)
	{
		return entries.DistinctBy(entry => GetReplayId(entry.Link));
	}

	/// <summary>
	/// Creates an empty message for the tier, below the ones it has.
	/// </summary>
	/// <returns><c>null</c> when that failed; the error is logged.</returns>
	private async Task<TierMessage?> CreateTierMessage(IDiscordChannel hallOfFameChannel, int tier)
	{
		_version++;

		try
		{
			// Read again: the messages that were read before don't show what was changed since.
			IReadOnlyList<IDiscordMessage> messages = await hallOfFameChannel.GetMessagesAsync(HofMessageHistoryLimit);
			return new TierMessage(await InsertTierMessage(hallOfFameChannel, messages, tier), []);
		}
		catch (Exception ex)
		{
			_logger.LogError(ex, "Error while creating a Hall of Fame message for tier {Tier}. No scores are lost, but a lower tier can be in the channel twice.", tier);
			return null;
		}
	}

	/// <summary>
	/// Creates a message for the tier by moving every lower tier one message down. Messages are ordered from the highest
	/// tier (oldest message) to the lowest tier (newest message).
	/// </summary>
	private async Task<IDiscordMessage> InsertTierMessage(IDiscordChannel hallOfFameChannel, IReadOnlyList<IDiscordMessage> messagesNewestFirst, int tier)
	{
		List<IDiscordMessage> lowerTierMessages = [.. messagesNewestFirst
			.Where(message => GetTierOrZero(message) > 0) // Not the rules or a message of someone else: those stay where they are.
			.TakeWhile(message => GetTierOrZero(message) < tier)
			.Reverse()];

		_logger.LogInformation("Creating a Hall of Fame message for tier {Tier}; moving {MessageCount} lower tier message(s) down.", tier, lowerTierMessages.Count);

		if (lowerTierMessages.Count == 0)
		{
			// The tier is lower than every tier in the channel, so its message belongs at the end.
			return await hallOfFameChannel.SendMessageAsync(null!, CreateHOFResetEmbed(tier));
		}

		await MoveContentDown(hallOfFameChannel, lowerTierMessages);

		// The highest lower tier message becomes the new tier message.
		await lowerTierMessages[0].ModifyAsync(CreateHOFResetEmbed(tier));
		return await hallOfFameChannel.GetMessageAsync(lowerTierMessages[0].Id);
	}

	/// <summary>
	/// Moves the content of tier messages one message down, so the first one can be replaced. The last one gets a new message at the end
	/// of the channel. From the bottom up, so the content of a message is always copied before it is replaced: a failure halfway loses nothing.
	/// </summary>
	/// <param name="tierMessages">The messages, oldest first.</param>
	private static async Task MoveContentDown(IDiscordChannel hallOfFameChannel, List<IDiscordMessage> tierMessages)
	{
		await hallOfFameChannel.SendMessageAsync(null!, tierMessages[^1].Embeds[0]);
		await MoveContentDown(tierMessages, tierMessages.Count - 1);
	}

	/// <summary>
	/// Moves the content of the messages above <paramref name="last"/> one message down, which replaces the content of that one.
	/// </summary>
	private static async Task MoveContentDown(List<IDiscordMessage> tierMessages, int last)
	{
		for (int i = last; i > 0; i--)
		{
			await tierMessages[i].ModifyAsync(null!, tierMessages[i - 1].Embeds[0]);
		}
	}

	private int GetTierOrZero(IDiscordMessage message)
	{
		return message.Embeds is { Count: > 0 } ? TierText.ReadTitle(message.Embeds[0].Title, _discordMessageUtils) : 0;
	}

	public List<IDiscordMessage> GetTierMessages(int tier, IReadOnlyList<IDiscordMessage> messages)
	{
		return [.. messages.Reverse().Where(message => GetTierOrZero(message) == tier)];
	}

	public static List<Tuple<string, List<TankHof>>> ConvertHOFMessageToTupleListAsync(IDiscordMessage message, int TIER)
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
		List<Tuple<string, List<TankHof>>> tanks = [.. tierHOF.Where(item => item.Item2.Count > 0)];

		// The tier of the message itself, so a tier without entries keeps its title; the entries only decide when the title is unreadable.
		int tier = GetTierOrZero(message);

		if (tier == 0 && tanks.Count > 0)
		{
			tier = tanks[0].Item2[0].Tier;
		}

		int length = GetLength(tier, tanks);

		try
		{
			DiscordEmbedBuilder newDiscEmbedBuilder = new()
			{
				Color = Constants.HOF_COLOR,
				Description = tanks.Count > 0 ? string.Empty : EmptyTierText,
				Title = TierText.Format(tier)
			};

			foreach (Tuple<string, List<TankHof>> tank in tanks)
			{
				newDiscEmbedBuilder.AddField(tank.Item1, FormatEntries(tank.Item2));
			}

			await message.ModifyAsync(new DiscordEmbedWrapper(newDiscEmbedBuilder.Build()));

			if (length >= EmbedLength.AlmostFull)
			{
				_logger.LogInformation("Hall of Fame message {MessageId} of tier {Tier} is almost full: {Length} of {MaxLength} characters.", message.Id, tier, length, EmbedLength.Max);
			}

			return true;
		}
		catch (Exception ex) when (ex is UnauthorizedException or UnauthorizedAccessException)
		{
			_logger.LogError(ex, "Hall of Fame message {MessageId} can't be edited because another bot posted it; run `nlbe migratehof`. Marked it with the maintenance reaction.", message.Id);
		}
		catch (Exception ex)
		{
			_logger.LogError(ex, "Error while editing Hall of Fame message {MessageId} of tier {Tier} ({Length} of {MaxLength} characters); marked it with the maintenance reaction.",
				message.Id, tier, length, EmbedLength.Max);
		}

		await AddMaintenanceReaction(message);
		return false;
	}

	/// <summary>
	/// Marks a message that could not be edited. A failure is only logged: the caller still has to report the failed edit.
	/// </summary>
	private async Task AddMaintenanceReaction(IDiscordMessage message)
	{
		try
		{
			await message.CreateReactionAsync(_discordMessageUtils.GetDiscordEmoji(Constants.MAINTENANCE_REACTION)!);
		}
		catch (Exception ex)
		{
			_logger.LogWarning(ex, "Hall of Fame message {MessageId} could not be marked with the maintenance reaction.", message.Id);
		}
	}

	/// <summary>
	/// The lines of a tank, highest damage first.
	/// </summary>
	private static string FormatEntries(List<TankHof> entries)
	{
		// Underscores in player names would be interpreted as markdown, so they are replaced by a look-alike.
		// The rest is not escaped for markdown: the links must stay intact.
		return string.Join('\n', SortByDamageDescending(entries).Select((entry, index) =>
			$"{index + 1}. [{entry.Speler.Replace("\\", string.Empty).EscapeUserText().Replace('_', Constants.UNDERSCORE_REPLACEMENT_CHAR)}]({entry.Link}) `{entry.Damage} dmg`"));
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

		// A score can be in two messages for a while, also of two tiers, when moving its tank failed halfway.
		HashSet<(string, string, string)> scores = [];

		for (int tier = 1; tier <= 10; tier++)
		{
			foreach (IDiscordMessage tierMessage in GetTierMessages(tier, messages))
			{
				List<Tuple<string, List<TankHof>>>? tanks = ConvertHOFMessageToTupleListAsync(tierMessage, tier);

				foreach (TankHof entry in (tanks?.SelectMany(tank => tank.Item2) ?? []).Where(entry => scores.Add((entry.Tank, entry.Speler, entry.Link))))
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

	public async Task<HofRulesResult> GetRules(IDiscordGuild guild)
	{
		if (Guard.ReturnIfNull(guild.GetChannel(_options.ChannelIds.HallOfFame), _logger, HallOfFameChannelName, out IDiscordChannel hallOfFameChannel))
		{
			return new HofRulesResult(HofRulesStatus.ChannelMissing);
		}

		IReadOnlyList<IDiscordMessage> messages = await hallOfFameChannel.GetMessagesAsync(HofMessageHistoryLimit) ?? [];

		if (!GetTierMessages(messages).TrueForAll(IsOwnMessage))
		{
			return new HofRulesResult(HofRulesStatus.ForeignMessages);
		}

		return FindOwnRules(messages) is { } rules
			? new HofRulesResult(HofRulesStatus.Found, rules.Embeds[0].Description ?? string.Empty)
			: new HofRulesResult(HofRulesStatus.Missing);
	}

	public async Task<HofRulesResult> SetRules(IDiscordGuild guild, string text)
	{
		return Guard.ReturnIfNull(guild.GetChannel(_options.ChannelIds.HallOfFame), _logger, HallOfFameChannelName, out IDiscordChannel hallOfFameChannel)
			? new HofRulesResult(HofRulesStatus.ChannelMissing)
			: new HofRulesResult(await ChangeHallOfFame(() => WriteRules(hallOfFameChannel, text)));
	}

	private async Task<HofRulesStatus> WriteRules(IDiscordChannel hallOfFameChannel, string text)
	{
		IReadOnlyList<IDiscordMessage> messages = await hallOfFameChannel.GetMessagesAsync(HofMessageHistoryLimit) ?? [];
		List<IDiscordMessage> tierMessages = GetTierMessages(messages);

		if (!tierMessages.TrueForAll(IsOwnMessage))
		{
			return HofRulesStatus.ForeignMessages;
		}

		IDiscordMessage? rules = FindOwnRules(messages);

		if (rules == null)
		{
			await SaveBackup(tierMessages, "nlbe hofrules");
			_version++;
		}

		try
		{
			if (rules != null)
			{
				await rules.ModifyAsync(HofRulesText.CreatePost(text));
				_logger.LogInformation("Changed the text of the Hall of Fame rules in message {MessageId}.", rules.Id);
				return HofRulesStatus.Changed;
			}

			await InsertRules(hallOfFameChannel, tierMessages, HofRulesText.CreatePost(text));
			return HofRulesStatus.Placed;
		}
		catch (Exception ex)
		{
			_logger.LogError(ex, "Error while writing the Hall of Fame rules. No scores are lost. When the post had to be placed, a tier can be in the channel twice until `nlbe hofrules` runs again.");
			return rules == null ? HofRulesStatus.PlaceFailed : HofRulesStatus.ChangeFailed;
		}
	}

	/// <summary>
	/// Places the rules above the highest tier, by moving every tier one message down.
	/// </summary>
	/// <param name="tierMessages">The tier messages, oldest first.</param>
	private async Task InsertRules(IDiscordChannel hallOfFameChannel, List<IDiscordMessage> tierMessages, IDiscordEmbed rules)
	{
		if (tierMessages.Count == 0)
		{
			await hallOfFameChannel.SendMessageAsync(null!, rules);
			_logger.LogInformation("Placed the Hall of Fame rules; there are no tier messages.");
			return;
		}

		// When an earlier attempt failed halfway, a tier is in the channel twice. Moving down to that message finishes it.
		int spare = tierMessages.FindIndex(message => IsSpare(message, tierMessages));

		if (spare < 0)
		{
			await MoveContentDown(hallOfFameChannel, tierMessages);
		}
		else
		{
			await MoveContentDown(tierMessages, spare);
		}

		await tierMessages[0].ModifyAsync(rules);
		_logger.LogInformation("Placed the Hall of Fame rules above {MessageCount} tier message(s).", tierMessages.Count);
	}

	/// <summary>
	/// Whether the content of a tier message is not needed: the next message has the same, or it is empty while its tier has another message.
	/// </summary>
	private bool IsSpare(IDiscordMessage message, List<IDiscordMessage> tierMessages)
	{
		int next = tierMessages.IndexOf(message) + 1;
		HofBackupMessage content = CreateBackup(message);

		return (next < tierMessages.Count && HasSameContent(content, CreateBackup(tierMessages[next]))) ||
			   (content.Fields.Count == 0 && tierMessages.Exists(other => other != message && GetTierOrZero(other) == GetTierOrZero(message)));
	}

	/// <summary>
	/// The post with the rules that this bot placed: recognized by its title, because its text can be anything.
	/// </summary>
	private IDiscordMessage? FindOwnRules(IReadOnlyList<IDiscordMessage> messages)
	{
		return messages.LastOrDefault(message => IsRulesMessage(message) && IsOwnMessage(message)); // The oldest one, at the top.
	}

	private static bool IsRulesMessage(IDiscordMessage message)
	{
		return message.Embeds is { Count: > 0 } && message.Embeds[0].Title == HofRulesText.Title;
	}

	public Task<HofPlayerChange> RemovePlayer(IDiscordChannel hallOfFameChannel, string playerName)
	{
		return EditTierMessages(hallOfFameChannel, "nlbe removeplayerhof", tanks =>
		{
			// A tank without entries left is removed from the message.
			int removed = tanks.Sum(tank => tank.Item2.RemoveAll(entry => entry.Speler.Equals(playerName)));
			return removed > 0;
		});
	}

	public Task<HofPlayerChange> RenamePlayer(IDiscordChannel hallOfFameChannel, string oldName, string newName)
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

	public async Task<HofTierCheckResult> MoveTanksToCurrentTier(IDiscordGuild guild, IReadOnlyCollection<WotbVehicle> vehicles, int maxTanks)
	{
		return Guard.ReturnIfNull(guild.GetChannel(_options.ChannelIds.HallOfFame), _logger, HallOfFameChannelName, out IDiscordChannel hallOfFameChannel)
			? new HofTierCheckResult()
			: await ChangeHallOfFame(() => CheckTiers(hallOfFameChannel, vehicles, maxTanks));
	}

	private async Task<HofTierCheckResult> CheckTiers(IDiscordChannel hallOfFameChannel, IReadOnlyCollection<WotbVehicle> vehicles, int maxTanks)
	{
		List<IDiscordMessage> messages = await ReadTierMessages(hallOfFameChannel);
		List<(int Tier, TierMessage Message)> tierMessages = ParseTierMessages(messages, out int unreadable, LogLevel.Warning);
		List<HofListedTank> tanks = FindTanksToCheck(tierMessages, vehicles);

		if (!tanks.Exists(tank => tank.IsInWrongTier && tank.HasCertainTier))
		{
			_logger.LogDebug("No tank of the Hall of Fame has to move to another tier; the tier of {Count} tank(s) is not certain.", tanks.Count);
			return new HofTierCheckResult { NotMoved = tanks };
		}

		if (!messages.TrueForAll(IsOwnMessage))
		{
			return new HofTierCheckResult { Status = HofTierCheckStatus.ForeignMessages, NotMoved = tanks };
		}

		if (unreadable > 0)
		{
			return new HofTierCheckResult { Status = HofTierCheckStatus.UnreadableMessages, NotMoved = tanks };
		}

		if (tanks.Where(tank => tank.IsInWrongTier).DistinctBy(tank => tank.Tank).Count() > maxTanks)
		{
			return new HofTierCheckResult { Status = HofTierCheckStatus.TooManyTanks, NotMoved = tanks };
		}

		try
		{
			await SaveBackup(messages, HofBackup.TierMoveReason);
		}
		catch (HofBackupFailedException)
		{
			// Logged by the backup store.
			return new HofTierCheckResult { Status = HofTierCheckStatus.BackupFailed, NotMoved = tanks };
		}

		HofTierCheckResult result = await MoveTanksWithCertainTier(hallOfFameChannel, tierMessages, vehicles);
		result.NotMoved.AddRange(tanks.Where(tank => !tank.HasCertainTier));
		return result;
	}

	/// <summary>
	/// The tanks that are not in their current tier, and those for which Wargaming and BlitzKit have a different tier.
	/// </summary>
	private static List<HofListedTank> FindTanksToCheck(List<(int Tier, TierMessage Message)> tierMessages, IReadOnlyCollection<WotbVehicle> vehicles)
	{
		return [.. tierMessages
			.SelectMany(item => item.Message.Tanks, (item, tank) => (item.Tier, Vehicle: TankNames.FindOnlyMatch(vehicles, tank.Item1)))
			.Where(item => item.Vehicle != null)
			.Select(item => new HofListedTank(item.Vehicle!.Name, item.Tier, item.Vehicle.WargamingTier, item.Vehicle.BlitzKitTier))
			.Where(tank => tank.IsInWrongTier || (tank.WargamingTier != null && tank.BlitzKitTier != null && !tank.HasCertainTier))
			.Distinct()];
	}

	/// <summary>
	/// Moves the tanks as <c>nlbe updatehof</c> does, and leaves everything else in the tier messages as it is.
	/// </summary>
	private async Task<HofTierCheckResult> MoveTanksWithCertainTier(IDiscordChannel hallOfFameChannel, List<(int Tier, TierMessage Message)> tierMessages, IReadOnlyCollection<WotbVehicle> vehicles)
	{
		HofUpdateResult writes = new();
		List<TierMessageUpdate> updates = [.. tierMessages.Select(item => new TierMessageUpdate(item.Message.Message, item.Message.Tanks, HasOldTitle: false))];
		List<(int Tier, Tuple<string, List<TankHof>> Tank)> tanksWithoutRoom = [];
		List<TankMove> moves = PlanMoves(tierMessages, updates, vehicles, tanksWithoutRoom, vehicle => vehicle.WargamingTier != null && vehicle.WargamingTier == vehicle.BlitzKitTier);

		await WriteTierMessages(hallOfFameChannel, tierMessages, [.. updates.Where(update => update.HasMovedTanks).Select(update => update.Message)], tanksWithoutRoom, writes);
		List<TankMove> completed = await RemoveMovedTanks(hallOfFameChannel, moves, writes);

		HofTierCheckResult result = new()
		{
			Moves = [.. completed.Select(CreateResult)],
			FailedMoves = [.. moves.Except(completed).Select(CreateResult)],
			DroppedEntries = await FindDroppedEntries(hallOfFameChannel, moves)
		};
		LogMoves(result.Moves, result.DroppedEntries);
		return result;
	}

	/// <summary>
	/// The scores of the moves that are not in the Hall of Fame any more. That is also the case when a move is only complete later: the
	/// next one does not find these scores then.
	/// </summary>
	private async Task<List<TankHof>> FindDroppedEntries(IDiscordChannel hallOfFameChannel, List<TankMove> moves)
	{
		List<TankHof> dropped = [.. DistinctReplays(moves.SelectMany(move => move.DroppedEntries))];

		if (dropped.Count > 0)
		{
			List<(int Tier, TierMessage Message)> tierMessages = ParseTierMessages(await ReadTierMessages(hallOfFameChannel), out _, LogLevel.Warning);
			dropped.RemoveAll(entry => tierMessages.Exists(item => ContainsReplay(item.Message.Tanks, GetReplayId(entry.Link))));
		}

		return dropped;
	}

	private static HofTankMove CreateResult(TankMove move)
	{
		return new HofTankMove(move.OldTier, move.Vehicle.Tier, move.Vehicle.Name, move.IsMerged);
	}

	private void LogMoves(List<HofTankMove> moves, List<TankHof> droppedEntries)
	{
		foreach (HofTankMove move in moves)
		{
			_logger.LogInformation("Moved the tank {VehicleName} in the Hall of Fame from tier {OldTier} to tier {NewTier}.", move.Tank, move.OldTier, move.NewTier);
		}

		foreach (TankHof entry in droppedEntries)
		{
			_logger.LogInformation("Dropped a score of the {VehicleName} from the Hall of Fame, because it is not in the best {MaxCount} of the tank: {PlayerName}, {Damage} damage, {Link}.",
				entry.Tank, Constants.HOF_AMOUNT_PER_TANK, entry.Speler, entry.Damage, entry.Link);
		}
	}

	private async Task<HofUpdateResult> UpdateTierMessages(IDiscordChannel hallOfFameChannel, IReadOnlyCollection<WotbVehicle> vehicles, bool preview)
	{
		List<IDiscordMessage> messages = await ReadTierMessages(hallOfFameChannel);

		if (!messages.TrueForAll(IsOwnMessage))
		{
			return new HofUpdateResult { Problem = HofUpdateProblem.ForeignMessages };
		}

		HofUpdateResult result = new();
		List<(int Tier, TierMessage Message)> tierMessages = ParseTierMessages(messages, out int unreadable);
		result.Failed = unreadable;
		List<TierMessageUpdate> updates = [.. tierMessages.Select(item =>
			new TierMessageUpdate(item.Message.Message, item.Message.Tanks, item.Message.Message.Embeds[0].Title != TierText.Format(item.Tier)))];
		List<(int Tier, Tuple<string, List<TankHof>> Tank)> tanksWithoutRoom = [];

		AddDoubleTanks(tierMessages, updates, vehicles); // Before the renames: a double tank can keep the other one from getting its current name.
		List<TankMove> moves = PlanMoves(tierMessages, updates, vehicles, tanksWithoutRoom);
		updates.ForEach(update => RenameTanks(update, updates, messages, vehicles, moves, result));
		List<TierMessageUpdate> changes = updates.FindAll(update => update.HasChanges);

		if (preview || (changes.Count == 0 && moves.Count == 0))
		{
			changes.ForEach(result.Add);
			AddMoves(result, moves, changes);
			return result;
		}

		await SaveBackup(messages, "nlbe updatehof");

		HashSet<IDiscordMessage> failed = await WriteTierMessages(hallOfFameChannel, tierMessages, [.. changes.Select(change => change.Message)], tanksWithoutRoom, result);
		List<TierMessageUpdate> written = changes.FindAll(change => !failed.Contains(change.Message));
		written.ForEach(result.Add);
		result.Failed += failed.Count;

		// Only now, so every score is in its new place before it disappears from the old one.
		AddMoves(result, await RemoveMovedTanks(hallOfFameChannel, moves, result), written);

		foreach (HofTankRename rename in result.Renames)
		{
			_logger.LogInformation("Renamed the tank {OldName} of tier {Tier} in the Hall of Fame to {VehicleName}.", rename.OldName, rename.Tier, rename.NewName);
		}

		foreach (HofDoubleTank tank in result.DoubleTanks)
		{
			_logger.LogInformation("Removed the double tank {VehicleName} of tier {Tier} from one of its two Hall of Fame messages.", tank.Tank, tank.Tier);
		}

		LogMoves(result.Moves, result.DroppedEntries);
		_logger.LogInformation("Hall of Fame updated: {MessageCount} message(s) edited, {MoveCount} tank(s) moved to another tier, {RenameCount} tank(s) renamed, {DoubleCount} double tank(s) removed, {TitleCount} title(s) changed, {FailedCount} failed.",
			result.Messages, result.Moves.Count, result.Renames.Count, result.DoubleTanks.Count, result.Titles, result.Failed);
		return result;
	}

	/// <summary>
	/// Reads the tanks of the tier messages. A message that cannot be read is logged and left out.
	/// </summary>
	/// <param name="level">How to log it. An error is also posted in Bot Notifications.</param>
	private List<(int Tier, TierMessage Message)> ParseTierMessages(List<IDiscordMessage> messages, out int unreadable, LogLevel level = LogLevel.Error)
	{
		List<(int Tier, TierMessage Message)> tierMessages = [];
		unreadable = 0;

		foreach (IDiscordMessage message in messages)
		{
			try
			{
				int tier = GetTierOrZero(message);
				tierMessages.Add((tier, new TierMessage(message, ConvertHOFMessageToTupleListAsync(message, tier) ?? [])));
			}
			catch (Exception ex)
			{
				unreadable++;
				_logger.Log(level, ex, "Hall of Fame message {MessageId} ({Title}) could not be read and is not updated.", message.Id, message.Embeds[0].Title);
			}
		}

		return tierMessages;
	}

	/// <summary>
	/// Adds the tanks that the game moved to another tier to the messages of that tier, without editing them. They stay in their old
	/// message too: <see cref="RemoveMovedTanks"/> removes them there, after they were written to the new one.
	/// </summary>
	/// <param name="tanksWithoutRoom">Gets the tanks for which their new tier has no message with room.</param>
	/// <param name="canMove">Which tanks can move; without it, all of them.</param>
	private static List<TankMove> PlanMoves(List<(int Tier, TierMessage Message)> tierMessages, List<TierMessageUpdate> updates, IReadOnlyCollection<WotbVehicle> vehicles, List<(int Tier, Tuple<string, List<TankHof>> Tank)> tanksWithoutRoom, Func<WotbVehicle, bool>? canMove = null)
	{
		List<TankMove> moves = [];

		foreach ((int tier, TierMessage message) in tierMessages)
		{
			foreach (Tuple<string, List<TankHof>> tank in message.Tanks.ToList())
			{
				if (TankNames.FindOnlyMatch(vehicles, tank.Item1) is not { Tier: >= 1 and <= 10 } vehicle || vehicle.Tier == tier || canMove?.Invoke(vehicle) == false)
				{
					continue;
				}

				TankMove? move = moves.Find(item => item.OldTier == tier && item.Vehicle == vehicle);

				if (move == null)
				{
					move = new TankMove(tier, vehicle, [vehicle.Name, .. vehicle.Aliases.Where(name => TankNames.FindOnlyMatch(vehicles, name) == vehicle)]);
					moves.Add(move);
				}

				move.Sources.Add((updates.First(update => update.Message == message.Message), tank));
				AddToNewTier(move, tank.Item2, tierMessages, updates, tanksWithoutRoom);
			}
		}

		return moves;
	}

	/// <summary>
	/// Adds the scores to the list of the tank in its new tier, or adds the tank when that tier does not have it.
	/// </summary>
	private static void AddToNewTier(TankMove move, List<TankHof> entries, List<(int Tier, TierMessage Message)> tierMessages, List<TierMessageUpdate> updates, List<(int Tier, Tuple<string, List<TankHof>> Tank)> tanksWithoutRoom)
	{
		int newTier = move.Vehicle.Tier;
		List<TierMessage> messagesOfTier = [.. tierMessages.Where(item => item.Tier == newTier).Select(item => item.Message)];
		TierMessage? target = messagesOfTier.Find(message => message.Tanks.Exists(move.IsListOfTank));
		Tuple<string, List<TankHof>>? listed = target?.Tanks.Find(move.IsListOfTank)
			?? tanksWithoutRoom.Find(item => item.Tier == newTier && item.Tank.Item1 == move.Vehicle.Name).Tank;
		bool isChanged = true;

		if (listed != null)
		{
			move.IsMerged = true;
			isChanged = MergeEntries(listed.Item2, entries, move.DroppedEntries);
		}
		else
		{
			Tuple<string, List<TankHof>> tank = new(move.Vehicle.Name, [.. entries]);
			target = messagesOfTier.Find(message => HasRoomFor(message, tank, newTier));

			if (target == null)
			{
				tanksWithoutRoom.Add((newTier, tank));
			}
			else
			{
				target.Tanks.Add(tank);
			}
		}

		if (target != null && isChanged)
		{
			updates.First(update => update.Message == target.Message).HasMovedTanks = true;
		}
	}

	/// <summary>
	/// Keeps the best entries of both lists in <paramref name="entries"/>, each replay once.
	/// </summary>
	/// <returns>Whether <paramref name="entries"/> changed.</returns>
	private static bool MergeEntries(List<TankHof> entries, List<TankHof> others, List<TankHof> droppedEntries)
	{
		List<TankHof> all = SortByDamageDescending(DistinctReplays(entries.Concat(others)));
		List<TankHof> best = [.. all.Take(Constants.HOF_AMOUNT_PER_TANK)];
		bool isChanged = best.Count != entries.Count || best.Exists(entry => !entries.Contains(entry));

		droppedEntries.AddRange(all.Skip(Constants.HOF_AMOUNT_PER_TANK));
		entries.Clear();
		entries.AddRange(best);
		return isChanged;
	}

	/// <summary>
	/// Adds the moves to the result, with the messages that only lose a tank.
	/// </summary>
	/// <param name="changes">The messages that are in the result already.</param>
	private static void AddMoves(HofUpdateResult result, List<TankMove> moves, List<TierMessageUpdate> changes)
	{
		result.Messages += moves.SelectMany(move => move.Sources).Select(source => source.Update).Distinct().Except(changes).Count();
		result.Moves.AddRange(moves.Select(CreateResult));
		result.DroppedEntries.AddRange(DistinctReplays(moves.SelectMany(move => move.DroppedEntries)));
	}

	/// <summary>
	/// Removes the moved tanks from their old tier. Reads the messages again, because a new message for a tier moves the content of the
	/// lower ones, and only removes a tank when its new tier really has its scores (or better ones).
	/// </summary>
	/// <returns>The moves that are complete.</returns>
	private async Task<List<TankMove>> RemoveMovedTanks(IDiscordChannel hallOfFameChannel, List<TankMove> moves, HofUpdateResult result)
	{
		if (moves.Count == 0)
		{
			return [];
		}

		List<(int Tier, TierMessage Message)> tierMessages = ParseTierMessages(await ReadTierMessages(hallOfFameChannel), out _);
		HashSet<TankMove> incomplete = [];

		foreach ((int tier, TierMessage message) in tierMessages)
		{
			List<(TankMove Move, Tuple<string, List<TankHof>> Tank)> toRemove = [.. moves.Where(move => move.OldTier == tier)
				.SelectMany(move => message.Tanks.Where(tank => move.Sources.Exists(source => HasSameName(source.Tank, tank))).Select(tank => (move, tank)))];
			List<(TankMove Move, Tuple<string, List<TankHof>> Tank)> waiting = toRemove.FindAll(item => !IsInNewTier(item.Move, item.Tank, tierMessages));
			toRemove.RemoveAll(waiting.Contains);
			incomplete.UnionWith(waiting.Select(item => item.Move));

			if (toRemove.Count > 0 && !await EditHOFMessage(message.Message, [.. message.Tanks.Except(toRemove.Select(item => item.Tank))]))
			{
				result.Failed++;
				incomplete.UnionWith(toRemove.Select(item => item.Move));
			}
		}

		return moves.FindAll(move => !incomplete.Contains(move));
	}

	private static bool IsInNewTier(TankMove move, Tuple<string, List<TankHof>> tank, List<(int Tier, TierMessage Message)> tierMessages)
	{
		return tierMessages.Exists(item => item.Tier == move.Vehicle.Tier &&
										   item.Message.Tanks.Exists(other => move.IsListOfTank(other) && MakesRedundant(other.Item2, tank.Item2)));
	}

	/// <summary>
	/// Takes the tanks that are in two messages of a tier out of one of them, and adds them to the update of that message.
	/// </summary>
	private static void AddDoubleTanks(List<(int Tier, TierMessage Message)> tierMessages, List<TierMessageUpdate> updates, IReadOnlyCollection<WotbVehicle> vehicles)
	{
		// Looked up once: every tank is compared with the others of its tier.
		Dictionary<string, string> names = updates.SelectMany(update => update.Tanks).Select(tank => tank.Item1).Distinct()
			.ToDictionary(name => name, name => TankNames.FindByName(vehicles, name)?.Name ?? name);

		foreach (IGrouping<int, TierMessage> tier in tierMessages.GroupBy(item => item.Tier, item => item.Message))
		{
			List<TierMessage> messagesOfTier = [.. tier];

			foreach ((TierMessage message, List<Tuple<string, List<TankHof>>> doubles) in TakeOutDoubleTanks(tier.Key, messagesOfTier, name => names[name]))
			{
				TierMessageUpdate update = updates.First(update => update.Message == message.Message);
				update.DoubleTanks.AddRange(doubles.Select(tank => new HofDoubleTank(tier.Key, names[tank.Item1])));
				update.DroppedEntries.AddRange(doubles.SelectMany(tank => tank.Item2)
					.Where(entry => !messagesOfTier.Exists(other => ContainsReplay(other.Tanks, GetReplayId(entry.Link)))));
			}
		}
	}

	/// <summary>
	/// Writes the changed messages, the lowest tier first: a tier that needs another message moves the content of the lower tiers.
	/// </summary>
	/// <param name="tierMessages">All tier messages with their tier, also the ones without changes: tanks can move to them.</param>
	/// <param name="tanksWithoutRoom">Tanks to add to a tier, which need another message.</param>
	/// <returns>The messages that could not be changed.</returns>
	private async Task<HashSet<IDiscordMessage>> WriteTierMessages(IDiscordChannel hallOfFameChannel, List<(int Tier, TierMessage Message)> tierMessages, HashSet<IDiscordMessage> changed, List<(int Tier, Tuple<string, List<TankHof>> Tank)> tanksWithoutRoom, HofUpdateResult result)
	{
		HashSet<IDiscordMessage> failed = [];

		foreach (int tier in tierMessages.Select(item => item.Tier).Concat(tanksWithoutRoom.Select(item => item.Tier)).Distinct().Order())
		{
			List<TierMessage> messagesOfTier = [.. tierMessages.Where(item => item.Tier == tier).Select(item => item.Message)];

			if (!await AddTanks(hallOfFameChannel, tier, [.. tanksWithoutRoom.Where(item => item.Tier == tier).Select(item => item.Tank)], messagesOfTier, changed))
			{
				result.Failed++;
			}

			foreach (TierMessage message in messagesOfTier.FindAll(message => changed.Contains(message.Message)))
			{
				if (!await WriteTanks(hallOfFameChannel, tier, message, messagesOfTier))
				{
					failed.Add(message.Message);
				}
			}
		}

		return failed;
	}

	/// <summary>
	/// Adds the tanks to new messages of the tier, without writing them yet. Adds these messages to <paramref name="messagesOfTier"/>
	/// and <paramref name="changed"/>.
	/// </summary>
	/// <returns><c>false</c> when a message could not be created; the tanks that are left stay in their old tier then.</returns>
	private async Task<bool> AddTanks(IDiscordChannel hallOfFameChannel, int tier, List<Tuple<string, List<TankHof>>> tanks, List<TierMessage> messagesOfTier, HashSet<IDiscordMessage> changed)
	{
		foreach (Tuple<string, List<TankHof>> tank in tanks)
		{
			TierMessage? target = messagesOfTier.Find(message => HasRoomFor(message, tank, tier));

			if (target == null)
			{
				target = await CreateTierMessage(hallOfFameChannel, tier);

				if (target == null)
				{
					return false;
				}

				messagesOfTier.Add(target);
			}

			target.Tanks.Add(tank);
			changed.Add(target.Message);
		}

		return true;
	}

	/// <summary>
	/// Gives the tanks of the update their current names, without editing the message. A tank that moves to another tier gets it there.
	/// </summary>
	private void RenameTanks(TierMessageUpdate update, List<TierMessageUpdate> updates, List<IDiscordMessage> messages, IReadOnlyCollection<WotbVehicle> vehicles, List<TankMove> moves, HofUpdateResult result)
	{
		(IDiscordMessage message, List<Tuple<string, List<TankHof>>> tanks, _) = update;
		int tier = GetTierOrZero(message);

		foreach (Tuple<string, List<TankHof>> tank in tanks.ToList())
		{
			string? name = TankNames.FindByName(vehicles, tank.Item1)?.Name;

			if (name == null || name == tank.Item1 || moves.Exists(move => move.Sources.Exists(source => source.Tank == tank)))
			{
				continue;
			}

			if (messages.Exists(other => other.Id != message.Id && GetTierOrZero(other) == tier && HasTank(other, name) && !IsTakenOut(other, name)))
			{
				result.NotRenamed.Add(new HofTankRename(tier, tank.Item1, name, IsMerged: false));
				continue;
			}

			update.Renames.Add(new HofTankRename(tier, tank.Item1, name, RenameTank(tanks, tank, name, update.DroppedEntries)));
		}

		bool IsTakenOut(IDiscordMessage other, string name)
		{
			return updates.Find(item => item.Message == other)?.DoubleTanks.Exists(tank => tank.Tank == name) == true;
		}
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

		List<TankHof> entries = SortByDamageDescending(DistinctReplays(current.Item2.Concat(tank.Item2)));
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
		return GetTierMessages(await hallOfFameChannel.GetMessagesAsync(HofMessageHistoryLimit) ?? []);
	}

	/// <summary>
	/// The tier messages, oldest first.
	/// </summary>
	/// <param name="messages">The messages of the channel, newest first.</param>
	private List<IDiscordMessage> GetTierMessages(IReadOnlyList<IDiscordMessage> messages)
	{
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

		HofBackupResult result = new()
		{
			Backup = backup
		};
		List<(HofBackupMessage Saved, Func<Task> Change)> changes = [];

		// By position and not by ID: a new tier message moves the content of the others, and nlbe migratehof posts them again.
		for (int i = 0; i < Math.Max(messages.Count, backup.Messages.Count); i++)
		{
			IDiscordMessage? message = i < messages.Count ? messages[i] : null;
			HofBackupMessage? saved = i < backup.Messages.Count ? backup.Messages[i] : null;

			if (saved == null)
			{
				changes.Add((CreateBackup(message!), message!.DeleteAsync));
			}
			else if (message == null)
			{
				changes.Add((saved, () => hallOfFameChannel.SendMessageAsync(null!, CreateEmbed(saved))));
			}
			else if (!HasSameContent(CreateBackup(message), saved))
			{
				changes.Add((saved, () => message.ModifyAsync(CreateEmbed(saved))));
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

		foreach ((HofBackupMessage saved, Func<Task> change) in changes)
		{
			try
			{
				await change();
			}
			catch (Exception ex)
			{
				result.Failed++;
				result.Messages--;
				int length = EmbedLength.Of([saved.Title, saved.Description, .. saved.Fields.SelectMany(field => new[] { field.Name, field.Value })]);
				_logger.LogError(ex, "A Hall of Fame message could not be put back from the backup of {Created:u} ({Title}, {Length} of {MaxLength} characters).",
					backup.Created, saved.Title, length, EmbedLength.Max);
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
	/// <returns>The tiers that were changed, and those with a message that could not be.</returns>
	private Task<HofPlayerChange> EditTierMessages(IDiscordChannel hallOfFameChannel, string reason, Func<List<Tuple<string, List<TankHof>>>, bool> change)
	{
		return ChangeHallOfFame(async () =>
		{
			List<(int Tier, List<TierMessage> Messages, List<TierMessage> Changed)> tiers = [];
			List<IDiscordMessage> messages = await ReadTierMessages(hallOfFameChannel);

			// The lowest tier first: a tier that needs another message moves the content of the lower tiers.
			for (int tier = 1; tier <= 10; tier++)
			{
				List<TierMessage> tierMessages = [.. GetTierMessages(tier, messages)
					.Select(message => new TierMessage(message, ConvertHOFMessageToTupleListAsync(message, tier) ?? []))];
				List<TierMessage> changed = tierMessages.FindAll(message => change(message.Tanks));

				if (changed.Count > 0)
				{
					tiers.Add((tier, tierMessages, changed));
				}
			}

			if (tiers.Count > 0)
			{
				await SaveBackup(messages, reason);
			}

			List<int> changedTiers = [];
			List<int> failedTiers = [];

			foreach ((int tier, List<TierMessage> tierMessages, List<TierMessage> changed) in tiers)
			{
				bool isChanged = true;

				foreach (TierMessage message in changed)
				{
					isChanged &= await WriteTanks(hallOfFameChannel, tier, message, tierMessages);
				}

				(isChanged ? changedTiers : failedTiers).Add(tier);
			}

			return new HofPlayerChange(changedTiers, failedTiers);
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
		// The rules come first, to stay on top. There can be two posts with them after such a failure; the newest one is posted again.
		List<IDiscordMessage> rules = [.. messages.Where(message => IsRulesMessage(message) && message.Author?.IsBot == true)];

		foreach (IDiscordMessage message in rules.Take(1).Concat(hofMessages))
		{
			await hallOfFameChannel.SendMessageAsync(null!, message.Embeds[0]);
		}

		foreach (IDiscordMessage message in rules.Concat(hofMessages))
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
	/// The entry with the current name and tier of its tank.
	/// </summary>
	private static TankHof WithCurrentTank(TankHof entry, IReadOnlyCollection<WotbVehicle> vehicles)
	{
		if (TankNames.FindByName(vehicles, entry.Tank) is not { } vehicle)
		{
			return entry;
		}

		int tier = TankNames.FindOnlyMatch(vehicles, entry.Tank) is { Tier: >= 1 and <= 10 } ? vehicle.Tier : entry.Tier;
		return new TankHof(entry.Link, entry.Speler, vehicle.Name, entry.Damage, tier) { OtherTankNames = vehicle.Aliases };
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

		TankHof entry = WithCurrentTank(parsed.Entry, vehicles);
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
			   ReplaySource.Find(message) != null &&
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

		string fileName = ReplaySource.Find(message)!.Name;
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
		ReplaySource? replay = ReplaySource.Find(message);

		if (replay == null)
		{
			return false;
		}

		string fileName = replay.Name;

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
			Tuple<string, IDiscordMessage?> returnedTuple = await Handle(string.Empty, replay, channel, guild, member, message);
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
