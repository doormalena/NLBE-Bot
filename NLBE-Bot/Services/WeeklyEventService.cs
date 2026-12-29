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
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using WorldOfTanksBlitzApi.Interfaces;
using WorldOfTanksBlitzApi.Models;

internal class WeeklyEventService(IUserService userService,
								  IBotState botState,
								  ILogger<WeeklyEventService> _logger,
								  IOptions<BotOptions> options,
								  IVehiclesRepository vehiclesRepository,
								  ITankCardService tankCardService) : IWeeklyEventService
{
	private readonly ILogger<WeeklyEventService> _logger = _logger ?? throw new ArgumentNullException(nameof(_logger));
	private readonly IBotState _botState = botState ?? throw new ArgumentNullException(nameof(botState));
	private readonly IUserService _userService = userService ?? throw new ArgumentNullException(nameof(userService));
	private readonly BotOptions _options = options?.Value ?? throw new ArgumentNullException(nameof(options));
	private readonly IVehiclesRepository _vehiclesRepository = vehiclesRepository ?? throw new ArgumentNullException(nameof(vehiclesRepository));
	private readonly ITankCardService _tankCardService = tankCardService ?? throw new ArgumentNullException(nameof(tankCardService));

	/// <summary>
	/// The local time of day (server time) at which the bot picks a random tank when the winner has not chosen.
	/// </summary>
	internal const int ChoiceDeadlineHour = 8;

	/// <summary>
	/// The minimum time the winner gets to choose before the deadline.
	/// </summary>
	internal static readonly TimeSpan MinimumChoiceTime = TimeSpan.FromHours(8);

	private static readonly CultureInfo Dutch = CultureInfo.GetCultureInfo("nl-NL");

	/// <summary>
	/// The moment (local time) the bot picks a random tank for a winner who was asked at <paramref name="askedAt"/>:
	/// the first 08:00 that is at least 8 hours after the winner was asked.
	/// </summary>
	internal static DateTime GetChoiceDeadline(DateTime askedAt)
	{
		DateTime asked = ToLocal(askedAt);
		DateTime deadline = asked.Date.AddHours(ChoiceDeadlineHour);

		while (deadline - asked < MinimumChoiceTime)
		{
			deadline = deadline.AddDays(1);
		}

		return deadline;
	}

	/// <summary>
	/// Whether the winner, asked at <paramref name="askedAt"/>, has run out of time at <paramref name="now"/>.
	/// </summary>
	internal static bool IsChoiceTimeOver(DateTime askedAt, DateTime now)
	{
		return ToLocal(now) >= GetChoiceDeadline(askedAt);
	}

	private static DateTime ToLocal(DateTime value)
	{
		return value.Kind == DateTimeKind.Utc ? value.ToLocalTime() : value;
	}

	/// <summary>
	/// A weekly event report for the Bot Notifications channel: an embed in the information colour, or the warning colour when a
	/// moderator has to act.
	/// </summary>
	internal static IDiscordEmbed CreateReport(string title, string description, bool warning = false)
	{
		return MessageStyle.CreateEmbed(warning ? MessageSeverity.Warning : MessageSeverity.Information, title, description);
	}

	private static async Task PostReportAsync(IDiscordChannel? botNotificationsChannel, IDiscordEmbed report, ILogger logger)
	{
		if (botNotificationsChannel == null)
		{
			return;
		}

		try
		{
			await botNotificationsChannel.SendMessageAsync(report);
		}
		catch (Exception ex)
		{
			logger.LogWarning(ex, "Could not post the weekly event report in the Bot Notifications channel.");
		}
	}

	// The tanks of this many last weekly events are not picked at random.
	private const int RecentEventsToSkip = 4;
	private const int RecentMessagesToSearch = 20;

	public IDiscordMessage? DiscordMessage
	{
		get; set;
	} //The last message in Weekly events

	public WeeklyEvent? WeeklyEvent
	{
		get; set;
	}

	/// <summary>
	/// Congratulates the winner in the General channel and asks them by private message to choose the next tank.
	/// </summary>
	/// <returns>Whether the winner was asked to choose the next tank; if not, the bot has to pick one itself.</returns>
	public async Task<bool> WeHaveAWinner(IDiscordGuild guild, WeeklyEventItem weeklyEventItemMostDMG, string tank)
	{
		if (Guard.ReturnIfNull(guild.GetChannel(_options.ChannelIds.BotNotifications), _logger, "Bot Notifications channel", out IDiscordChannel botNotificationsChannel) ||
			Guard.ReturnIfNull(guild.GetChannel(_options.ChannelIds.General), _logger, "General channel", out IDiscordChannel generalChannel))
		{
			return false;
		}

		if (string.IsNullOrEmpty(weeklyEventItemMostDMG.Player))
		{
			return false;
		}

		IDiscordMember? winner = await FindWinnerAsync(guild, weeklyEventItemMostDMG.Player);

		if (winner == null)
		{
			_logger.LogWarning("No server member matches weekly event winner {PlayerName}; the next tank is picked at random.", weeklyEventItemMostDMG.Player);
			return false;
		}

		_logger.LogInformation("Weekly event winner {PlayerName} matched to server member {Username}.", weeklyEventItemMostDMG.Player, winner.Username);
		DateTime now = DateTime.UtcNow;
		// The tag of the nickname: it is current, and the score has none when it was read from a message of an older version.
		string clanTag = InGameName.ClanTagOf(winner.DisplayName);
		string player = InGameName.Format(clanTag, weeklyEventItemMostDMG.Player);
		bool privateMessageSent = await AskWinnerToChooseAsync(winner, weeklyEventItemMostDMG, clanTag, tank, now);

		try
		{
			string announcement = "🏆 **" + player + "** heeft het wekelijkse event met de **" + tank + "** gewonnen met maar liefst `" + weeklyEventItemMostDMG.Value + "` damage. Gefeliciteerd! 🎉" +
												  (privateMessageSent ? "\n\nDe winnaar mag nu de tank voor volgende week kiezen. Spannend!" : string.Empty);
			await generalChannel.SendMessageAsync(new DiscordEmbedWrapper(new DiscordEmbedBuilder { Description = announcement, Color = Constants.WEEKLY_EVENT_COLOR }.Build()));
		}
		catch (Exception ex)
		{
			_logger.LogError(ex, "Could not announce the weekly event winner in the General channel.");
		}

		if (privateMessageSent)
		{
			await PostReportAsync(botNotificationsChannel, CreateReport("Wekelijks event afgelopen: " + tank,
				"Winnaar: **" + player + "** (" + winner.Mention + ") met `" + weeklyEventItemMostDMG.Value + "` damage.\n" +
				"Ik heb de winnaar gevraagd de tank voor volgende week te kiezen, uiterlijk " + GetChoiceDeadline(now).ToString("dddd d MMMM HH:mm", Dutch) + "."), _logger);
		}

		_logger.LogInformation("Weekly event winner {Username} found; private message asking for the next tank sent: {PrivateMessageSent}.", winner.Username, privateMessageSent);
		return privateMessageSent;
	}

	private async Task<IDiscordMember?> FindWinnerAsync(IDiscordGuild guild, string winnerPlayerName)
	{
		string winnerName = NormalizePlayerName(winnerPlayerName);
		IReadOnlyCollection<IDiscordMember> members = await guild.GetAllMembersAsync();

		foreach (IDiscordMember member in members)
		{
			if (!member.IsBot && NormalizePlayerName(_userService.GetWotbPlayerNameFromDisplayName(member.DisplayName).PlayerName) == winnerName)
			{
				return member;
			}
		}

		return null;
	}

	private static string NormalizePlayerName(string playerName)
	{
		return playerName.Replace("\\", string.Empty).Replace(Constants.UNDERSCORE_REPLACEMENT_CHAR, '_').ToLower();
	}

	private async Task<bool> AskWinnerToChooseAsync(IDiscordMember winner, WeeklyEventItem weeklyEventItemMostDMG, string clanTag, string tank, DateTime now)
	{
		try
		{
			await winner.SendMessageAsync("Hoi " + InGameName.Format(clanTag, weeklyEventItemMostDMG.Player) + "! 🎉\n\n" +
										  "Gefeliciteerd, je hebt het wekelijkse event met de **" + tank + "** gewonnen met maar liefst **" + weeklyEventItemMostDMG.Value + "** damage!\n" +
										  "Als winnaar mag jij de tank voor het volgende wekelijkse event kiezen. Stuur me gewoon de naam van de tank. Kan ik hem niet vinden, dan help ik je op weg.\n" +
										  "Kies wel een tank die de afgelopen weken nog niet aan de beurt was.\n\n" +
										  "Je hebt tot " + GetChoiceDeadline(now).ToString("dddd HH:mm", Dutch) + " de tijd; daarna kies ik zelf een willekeurige tier VIII-, IX- of X-tank. Succes met kiezen!");
			_botState.WeeklyEventWinner = new WeeklyEventWinner { UserId = winner.Id, LastEventDate = now, PlayerName = weeklyEventItemMostDMG.Player, ClanTag = clanTag };
			return true;
		}
		catch (Exception ex)
		{
			_logger.LogWarning(ex, "Could not send the private message to weekly event winner {Username}; the next tank is picked at random.", winner.Username);
			return false;
		}
	}

	/// <summary>
	/// Starts a new weekly event with a random tier VIII, IX or X tech tree tank that was not used in the last weekly events,
	/// and announces it in the General channel. A winner who was asked to choose a tank can no longer do so. The report in
	/// the Bot Notifications channel names <paramref name="endedTank"/>, the tank of the weekly event that just ended, if given.
	/// </summary>
	/// <returns>Whether the new weekly event was started.</returns>
	public async Task<bool> StartRandomWeeklyEvent(IDiscordGuild guild, RandomTankReason reason, string? endedTank = null)
	{
		string reportTitle = endedTank != null ? "Wekelijks event afgelopen: " + endedTank : "Nieuw wekelijks event";
		WeeklyEventWinner? winner = _botState.WeeklyEventWinner;
		_botState.WeeklyEventWinner = null; // Picked once: a failure is reported instead of retried on every heartbeat.
		IDiscordChannel? botNotificationsChannel = guild.GetChannel(_options.ChannelIds.BotNotifications);

		if (Guard.ReturnIfNull(guild.GetChannel(_options.ChannelIds.WeeklyEvent), _logger, "Weekly Event channel", out IDiscordChannel weeklyEventChannel) ||
			Guard.ReturnIfNull(guild.GetChannel(_options.ChannelIds.General), _logger, "General channel", out IDiscordChannel generalChannel))
		{
			return false;
		}

		string? tank = await PickRandomTankAsync(weeklyEventChannel);

		if (tank == null || !await CreateNewWeeklyEvent(tank, weeklyEventChannel))
		{
			_logger.LogError("No new weekly event started with a random tank ({Reason}); start one with the weekly command.", reason);

			await PostReportAsync(botNotificationsChannel, CreateReport(reportTitle,
				GetRandomTankReasonText(reason) + "\nIk kon geen nieuw wekelijks event met een willekeurige tank starten. Start er een met `" + Constants.Prefix + "weekly <tank>`.",
				warning: true), _logger);
			return false;
		}

		_logger.LogInformation("New weekly event started with the random tank {TankName} ({Reason}).", tank, reason);

		await AnnounceAsync(generalChannel, tank, "\uD83C\uDFB2", GetRandomTankReasonText(reason) + " Daarom heb ik zelf een tank gekozen.");

		await PostReportAsync(botNotificationsChannel, CreateReport(reportTitle,
			GetRandomTankReasonText(reason) + "\nNieuw wekelijks event gestart met een willekeurige tank: **" + tank + "**."), _logger);

		if (reason == RandomTankReason.WinnerDidNotChoose && winner != null)
		{
			await TellWinnerAboutRandomTankAsync(guild, winner.UserId, tank);
		}

		return true;
	}

	/// <summary>
	/// Announces a new weekly event whose tank was chosen by the winner or by a moderator in the General channel. A choice of
	/// the winner is also reported in the Bot Notifications channel. <paramref name="playerName"/> is the winner's in-game name; null
	/// when unknown (a winner asked by an older version), and then the winner is not named. <paramref name="clanTag"/> is shown in
	/// front of it when there is one.
	/// </summary>
	public async Task AnnounceNewWeeklyEventAsync(IDiscordGuild guild, string tank, WeeklyEventChoice choice, string? playerName = null, string? clanTag = null)
	{
		string chooser = choice == WeeklyEventChoice.Winner && !string.IsNullOrEmpty(playerName) ? "**" + InGameName.Format(clanTag, playerName) + "**" : string.Empty;

		if (!Guard.ReturnIfNull(guild.GetChannel(_options.ChannelIds.General), _logger, "General channel", out IDiscordChannel generalChannel))
		{
			string introduction = choice switch
			{
				WeeklyEventChoice.Moderator => "Een moderator heeft deze tank gekozen.",
				_ when chooser.Length > 0 => chooser + " heeft deze tank gekozen als winnaar van vorige week.",
				_ => "De winnaar van vorige week heeft deze tank gekozen."
			};

			if (await AnnounceAsync(generalChannel, tank, "🎉", introduction))
			{
				_logger.LogInformation("New weekly event with the chosen tank {TankName} announced in the General channel.", tank);
			}
		}

		if (choice == WeeklyEventChoice.Winner)
		{
			await PostReportAsync(guild.GetChannel(_options.ChannelIds.BotNotifications), CreateReport("Nieuw wekelijks event: " + tank,
				(chooser.Length > 0 ? chooser : "De winnaar") + " heeft de **" + tank + "** gekozen. Het nieuwe wekelijkse event is gestart."), _logger);
		}
	}

	/// <summary>
	/// One message in the General channel: an embed with the tank card, who chose the tank, what wins and where to go.
	/// </summary>
	/// <returns>Whether the message was posted.</returns>
	private async Task<bool> AnnounceAsync(IDiscordChannel generalChannel, string tank, string emoji, string introduction)
	{
		try
		{
			TankCard card = await GetCardOrUnknownAsync(tank);
			string text = introduction + "\n" +
						  "De speler met de meeste damage in één battle wint en mag de tank van volgende week kiezen.\n" +
						  GetChannelLinksText();
			await generalChannel.SendMessageAsync(card.ToAnnouncement(emoji, text));
			return true;
		}
		catch (Exception ex)
		{
			_logger.LogError(ex, "Could not announce the new weekly event with the tank {TankName} in the General channel.", tank);
			return false;
		}
	}

	/// <summary>
	/// Where to post replays and where to follow the scores, as channel links. A link is left out when its channel is not configured.
	/// </summary>
	private string GetChannelLinksText()
	{
		ulong replayResults = _options.ChannelIds.ReplayResults;
		ulong weeklyEvent = _options.ChannelIds.WeeklyEvent;
		List<string> parts = [];

		if (replayResults != 0)
		{
			parts.Add("Stuur je replays in via <#" + replayResults + ">");
		}

		if (weeklyEvent != 0)
		{
			parts.Add((parts.Count > 0 ? "volg" : "Volg") + " de stand in <#" + weeklyEvent + ">");
		}

		return (parts.Count > 0 ? string.Join(" en ", parts) + ". " : string.Empty) + "Veel succes! \uD83D\uDCAA";
	}

	private async Task<string?> PickRandomTankAsync(IDiscordChannel weeklyEventChannel)
	{
		Dictionary<string, WotbVehicle>? vehicles = await _vehiclesRepository.GetAllAsync();

		if (vehicles == null)
		{
			_logger.LogWarning("No random tank picked for the weekly event: the WoTB vehicle list could not be loaded.");
			return null;
		}

		HashSet<string> recentTanks = await GetRecentTanksAsync(weeklyEventChannel);
		List<string> candidates = vehicles.Values
			.Where(vehicle => vehicle.Tier is >= 8 and <= 10 && !vehicle.IsPremium && !vehicle.IsCollector && !string.IsNullOrEmpty(vehicle.Name) && !IsRecent(vehicle, recentTanks))
			.Select(vehicle => vehicle.Name)
			.Distinct()
			.ToList();

		if (candidates.Count == 0)
		{
			_logger.LogWarning("No random tank picked for the weekly event: no tier VIII, IX or X tech tree tank is available.");
			return null;
		}

		return candidates[RandomNumberGenerator.GetInt32(candidates.Count)];
	}

	/// <summary>
	/// Whether <paramref name="tank"/> was one of the last weekly events.
	/// </summary>
	public async Task<bool> IsRecentWeeklyEventTankAsync(WotbVehicle tank, IDiscordChannel weeklyEventChannel)
	{
		return IsRecent(tank, await GetRecentTanksAsync(weeklyEventChannel));
	}

	private static bool IsRecent(WotbVehicle vehicle, HashSet<string> recentTanks)
	{
		return recentTanks.Any(recentTank => TankNames.IsNameOf(vehicle, recentTank));
	}

	private async Task<HashSet<string>> GetRecentTanksAsync(IDiscordChannel weeklyEventChannel)
	{
		HashSet<string> recentTanks = [with(StringComparer.OrdinalIgnoreCase)];

		try
		{
			IReadOnlyList<IDiscordMessage> messages = await weeklyEventChannel.GetMessagesAsync(RecentEventsToSkip);

			foreach (IDiscordMessage message in messages.Where(message => message.Embeds.Count > 0))
			{
				recentTanks.Add(message.Embeds[0].Title);
			}
		}
		catch (Exception ex)
		{
			_logger.LogWarning(ex, "Could not read the recent weekly events; the random tank may be one that was used recently.");
		}

		return recentTanks;
	}

	private async Task TellWinnerAboutRandomTankAsync(IDiscordGuild guild, ulong userId, string tank)
	{
		try
		{
			IDiscordMember? member = await guild.GetMemberAsync(userId);

			if (member != null)
			{
				await member.SendMessageAsync("Hoi " + InGameName.Format(member) + "! Je hebt niet op tijd een tank gekozen, dus heb ik er zelf een uitgekozen: de **" + tank + "**. " +
											  "Geen zorgen, volgende keer beter! Veel plezier met het nieuwe event. 🎉");
			}
		}
		catch (Exception ex)
		{
			_logger.LogWarning(ex, "Could not tell the weekly event winner {UserId} that the tank {TankName} was picked at random.", userId, tank);
		}
	}

	private static string GetRandomTankReasonText(RandomTankReason reason)
	{
		return reason switch
		{
			RandomTankReason.WinnerDidNotChoose => "De winnaar heeft niet op tijd een tank gekozen.",
			RandomTankReason.NoParticipants => "Vorige week heeft helaas niemand meegedaan aan het wekelijkse event.",
			RandomTankReason.WinnerNotReachable => "De winnaar van vorige week kon ik helaas niet bereiken.",
			_ => "Het wekelijkse event lag een tijdje stil, maar het is terug!"
		};
	}

	public async Task<List<WeeklyEventType>> CheckAndHandleWeeklyEvent(WotInspectorBattle battle)
	{
		return (await ScoreBattleAsync(battle)).Types;
	}

	/// <summary>
	/// The records a replay set, and the place it took in the top 10 for most damage (when the top 10 changed).
	/// </summary>
	private readonly record struct WeeklyScore(List<WeeklyEventType> Types, int? Place);

	private async Task<WeeklyScore> ScoreBattleAsync(WotInspectorBattle battle)
	{
		List<WeeklyEventType> weeklyEventTypes = [];

		if (WeeklyEvent == null)
		{
			_logger.LogError("No weekly event loaded; the replay score of {PlayerName} was not checked.", ReplayFile.CleanText(battle.PlayerName));
			return new WeeklyScore(weeklyEventTypes, null);
		}

		WotbVehicle? vehicle = await _vehiclesRepository.GetByIdAsync(battle.VehicleDescr);

		if (vehicle == null)
		{
			_logger.LogWarning("Vehicle {VehicleId} of replay {BattleId} not found in the vehicles repository; weekly event score not checked.", battle.VehicleDescr, battle.Id);
			return new WeeklyScore(weeklyEventTypes, null);
		}

		if (TankNames.IsNameOf(vehicle, WeeklyEvent.Tank))
		{
			WotInspectorPlayerData? protagonistPlayerData = battle.ProtagonistPlayerData;

			if (protagonistPlayerData == null)
			{
				_logger.LogWarning("Replay {BattleId} has no player data; only damage, experience and credits are checked for the weekly event.", battle.Id);
			}

			UpdateBestScore(weeklyEventTypes, 0, WeeklyEventType.Most_damage, battle.DamageMade, battle);
			UpdateBestScore(weeklyEventTypes, 1, WeeklyEventType.Most_exp, battle.ExpBase, battle);
			UpdateBestScore(weeklyEventTypes, 2, WeeklyEventType.Most_credits, battle.CreditsBase, battle);
			UpdateBestScore(weeklyEventTypes, 4, WeeklyEventType.Most_assist_damage, protagonistPlayerData?.DamageAssistedCombined, battle);
			UpdateBestScore(weeklyEventTypes, 3, WeeklyEventType.Most_damage_bounced, protagonistPlayerData?.DamageBlocked, battle);
			UpdateBestScore(weeklyEventTypes, 5, WeeklyEventType.Most_destroyed, protagonistPlayerData?.EnemiesDestroyed, battle);
			UpdateBestScore(weeklyEventTypes, 6, WeeklyEventType.Most_hits, protagonistPlayerData?.ShotsPen, battle);

			int? place = WeeklyEvent.UpdateTopDamage(battle.DamageMade, battle.PlayerName, battle.DetailsUrl, GetClanTag(battle));

			if (place.HasValue)
			{
				_logger.LogInformation("{PlayerName} is number {Place} in the weekly event top 10 for most damage with {Damage} damage.", ReplayFile.CleanText(battle.PlayerName), place.Value, battle.DamageMade);
			}

			if (weeklyEventTypes.Count > 0)
			{
				_logger.LogInformation("New weekly event best score(s) by {PlayerName}: {Categories}.", ReplayFile.CleanText(battle.PlayerName), string.Join(", ", weeklyEventTypes));
			}
			else
			{
				_logger.LogInformation("Replay of {PlayerName} in the weekly event tank did not beat any best score.", ReplayFile.CleanText(battle.PlayerName));
			}

			await RefreshCardAsync(vehicle);
			await UpdateLastWeeklyEvent();
			return new WeeklyScore(weeklyEventTypes, place);
		}

		return new WeeklyScore(weeklyEventTypes, null);
	}

	/// <summary>
	/// Updates the tank card of the event from the tank of the replay, so a message in the earlier format gets the card and a message that
	/// is edited keeps it. The event is never blocked by it.
	/// </summary>
	private async Task RefreshCardAsync(WotbVehicle vehicle)
	{
		try
		{
			WeeklyEvent!.Card = await _tankCardService.GetCardAsync(vehicle);
		}
		catch (Exception ex)
		{
			_logger.LogWarning(ex, "The tank card of {TankName} could not be built; the weekly event message keeps the card it had.", vehicle.Name);
		}
	}

	/// <summary>
	/// Replaces the best score at <paramref name="index"/> when <paramref name="value"/> beats it.
	/// </summary>
	private void UpdateBestScore(List<WeeklyEventType> weeklyEventTypes, int index, WeeklyEventType type, int? value, WotInspectorBattle battle)
	{
		if (value.HasValue && WeeklyEvent!.WeeklyEventItems[index].Value < value.Value)
		{
			weeklyEventTypes.Add(type);
			WeeklyEvent.WeeklyEventItems[index] = new WeeklyEventItem(value.Value, battle.PlayerName, battle.DetailsUrl, type, GetClanTag(battle));
		}
	}

	/// <summary>
	/// The clan tag of the player in the replay; empty without a clan or without player data.
	/// </summary>
	private static string GetClanTag(WotInspectorBattle battle)
	{
		return battle.ProtagonistPlayerData?.ClanTag ?? string.Empty;
	}

	public async Task<string> GetStringForWeeklyEvent(IDiscordGuild guild, WotInspectorBattle battle)
	{
		if (!_options.Features.WeeklyEvent)
		{
			_logger.LogDebug("Weekly event is disabled; replay {BattleId} is not scored.", battle.Id);
			return string.Empty;
		}

		await ReadWeeklyEvent(guild);
		WotbVehicle? vehicle = await _vehiclesRepository.GetByIdAsync(battle.VehicleDescr);

		if (vehicle == null)
		{
			_logger.LogWarning("Vehicle {VehicleId} of replay {BattleId} not found in the vehicles repository; weekly event score not checked.", battle.VehicleDescr, battle.Id);
			return string.Empty;
		}

		if (!CountsForWeeklyEvent(battle, vehicle))
		{
			_logger.LogDebug("Replay {BattleId} does not count for the weekly event (event loaded: {EventLoaded}, tank {VehicleName}, room type {RoomType}, started {BattleStartTime}).",
				battle.Id, WeeklyEvent != null && DiscordMessage != null, vehicle.Name, battle.RoomType, battle.BattleStartTime);
			return string.Empty;
		}

		WeeklyScore score = await ScoreBattleAsync(battle);
		return string.Join('\n', new[] { FormatPlace(score.Place), FormatRecords(score.Types) }.Where(line => line.Length > 0));
	}

	/// <summary>
	/// A replay counts when it was played in the tank of the weekly event, in a counted room type, during the week of the event.
	/// </summary>
	private bool CountsForWeeklyEvent(WotInspectorBattle battle, WotbVehicle vehicle)
	{
		return WeeklyEvent != null &&
			   DiscordMessage != null &&
			   TankNames.IsNameOf(vehicle, WeeklyEvent.Tank) &&
			   battle.RoomType is 1 or 5 or 7 or 4 &&
			   WeeklyEvent.StartDate < battle.BattleStartTime &&
			   WeeklyEvent.StartDate.AddDays(7) > battle.BattleStartTime;
	}

	/// <summary>
	/// The place in the top 10 for damage, which decides the winner of the event.
	/// </summary>
	private static string FormatPlace(int? place)
	{
		if (!place.HasValue)
		{
			return string.Empty;
		}

		string start = place == 1 ? "\uD83C\uDF89 Gefeliciteerd, je" : "Je";
		return start + " staat nu op **plek " + place + "** in de top 10 van het wekelijkse event!";
	}

	/// <summary>
	/// The other best scores, which do not count for the winner.
	/// </summary>
	private static string FormatRecords(List<WeeklyEventType> weeklyEventTypes)
	{
		string[] records = [.. weeklyEventTypes.Where(type => type != WeeklyEventType.Most_damage).Select(WeeklyEventItem.GetRecordLabel)];
		return records.Length > 0 ? WeeklyEvent.RecordsFieldName + ": " + string.Join(TankCard.DetailsSeparator, records) : string.Empty;
	}

	private bool IsEventMessage(IDiscordMessage? message)
	{
		return message != null && message.Author.Id == _options.BotUserId && message.Embeds.Count > 0;
	}

	public async Task ReadWeeklyEvent(IDiscordGuild guild)
	{
		if (Guard.ReturnIfNull(guild.GetChannel(_options.ChannelIds.WeeklyEvent), _logger, "Weekly Event channel", out IDiscordChannel weeklyEventChannel))
		{
			return;
		}

		try
		{
			IReadOnlyList<IDiscordMessage> msgs = await weeklyEventChannel.GetMessagesAsync(1);

			if (msgs.Count == 0)
			{
				_logger.LogWarning("The weekly event channel has no messages; no weekly event loaded.");
				return;
			}

			IDiscordMessage? message = msgs[0];

			if (!IsEventMessage(message))
			{
				// Someone posted in the channel: the event is the latest message of the bot with an embed.
				_logger.LogWarning("The last message in the weekly event channel is not the weekly event; looking for it in the last {MessageCount} messages.", RecentMessagesToSearch);
				IReadOnlyList<IDiscordMessage> recentMessages = await weeklyEventChannel.GetMessagesAsync(RecentMessagesToSearch);
				message = recentMessages.FirstOrDefault(IsEventMessage);

				if (message == null)
				{
					_logger.LogError("No weekly event message found in the last {MessageCount} messages of the weekly event channel; no weekly event loaded.", RecentMessagesToSearch);
					return;
				}
			}

			WeeklyEvent = new WeeklyEvent(message);
			DiscordMessage = message; // After reading it, so the event and its message always belong together.
		}
		catch (NotFoundException ex)
		{
			_logger.LogWarning(ex, "The last message in the weekly event channel was not found; no weekly event loaded.");
		}
		catch (Exception ex)
		{
			_logger.LogError(ex, "Error while reading the weekly event from the last message in the weekly event channel.");
		}
	}

	public async Task UpdateLastWeeklyEvent()
	{
		if (DiscordMessage == null || WeeklyEvent == null)
		{
			_logger.LogError("No weekly event loaded; the weekly event message was not updated.");
			return;
		}

		try
		{
			await DiscordMessage.ModifyAsync(WeeklyEvent.GenerateEmbed());
		}
		catch (Exception ex)
		{
			_logger.LogError(ex, "Error while updating the last message in weekly event channel.");
		}
	}

	public async Task<bool> CreateNewWeeklyEvent(string tank, IDiscordChannel weeklyEventChannel)
	{
		List<WeeklyEventItem> weeklyEventItems = [];

		foreach (WeeklyEventType type in Enum.GetValues<WeeklyEventType>())
		{
			weeklyEventItems.Add(new WeeklyEventItem(type));
		}

		TankCard card = await GetCardOrUnknownAsync(tank);
		WeeklyEvent weeklyEvent = new(tank, weeklyEventItems, card);

		try
		{
			await weeklyEventChannel.SendMessageAsync(weeklyEvent.GenerateEmbed());
			_logger.LogInformation("New weekly event with tank {TankName} posted in {ChannelName}.", tank, weeklyEventChannel.Name);
			return true;
		}
		catch (Exception ex)
		{
			_logger.LogError(ex, "Could not post the new weekly event with tank {TankName} in {ChannelName}; the event was not started. Start it with the weekly command.", tank, weeklyEventChannel.Name);
			return false;
		}
	}

	/// <summary>
	/// The tank card, or a card with only the name when it could not be built: the event is never blocked by it.
	/// </summary>
	private async Task<TankCard> GetCardOrUnknownAsync(string tank)
	{
		try
		{
			return await _tankCardService.GetCardAsync(tank);
		}
		catch (Exception ex)
		{
			_logger.LogWarning(ex, "The tank card of {TankName} could not be built; the weekly event message only shows the name.", tank);
			return TankCard.Unknown(tank);
		}
	}
}
