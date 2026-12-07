namespace NLBE_Bot.Services;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NLBE_Bot.Configuration;
using NLBE_Bot.Helpers;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Models;
using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using WorldOfTanksBlitzApi.Interfaces;
using WorldOfTanksBlitzApi.Models;

internal class WeeklyEventService(IUserService userService,
								  IBotState botState,
								  ILogger<WeeklyEventService> _logger,
								  IOptions<BotOptions> options,
								  IVehiclesRepository vehiclesRepository) : IWeeklyEventService
{
	private readonly ILogger<WeeklyEventService> _logger = _logger ?? throw new ArgumentNullException(nameof(_logger));
	private readonly IBotState _botState = botState ?? throw new ArgumentNullException(nameof(botState));
	private readonly IUserService _userService = userService ?? throw new ArgumentNullException(nameof(userService));
	private readonly BotOptions _options = options?.Value ?? throw new ArgumentNullException(nameof(options));
	private readonly IVehiclesRepository _vehiclesRepository = vehiclesRepository ?? throw new ArgumentNullException(nameof(vehiclesRepository));

	public IDiscordMessage? DiscordMessage
	{
		get; set;
	} //The last message in Weekly events

	public WeeklyEvent? WeeklyEvent
	{
		get; set;
	}

	public async Task WeHaveAWinner(IDiscordGuild guild, WeeklyEventItem weeklyEventItemMostDMG, string tank)
	{
		if (Guard.ReturnIfNull(guild.GetChannel(_options.ChannelIds.BotTest), _logger, "Bot Test channel", out IDiscordChannel botTestChannel) ||
			Guard.ReturnIfNull(guild.GetChannel(_options.ChannelIds.General), _logger, "General channel", out IDiscordChannel generalChannel))
		{
			return;
		}

		bool userNotFound = true;
		IReadOnlyCollection<IDiscordMember> members = await guild.GetAllMembersAsync();

		if (weeklyEventItemMostDMG.Player != null)
		{
			string weeklyEventItemMostDMGPlayer = weeklyEventItemMostDMG.Player
				.Replace("\\", string.Empty)
				.Replace(Constants.UNDERSCORE_REPLACEMENT_CHAR, '_')
				.ToLower();

			foreach (IDiscordMember member in members)
			{
				if (!member.IsBot)
				{
					WotbPlayerNameInfo playerInfo = _userService.GetWotbPlayerNameFromDisplayName(member.DisplayName);
					string x = playerInfo.PlayerName
						.Replace("\\", string.Empty)
						.Replace(Constants.UNDERSCORE_REPLACEMENT_CHAR, '_')
						.ToLower();

					if (x == weeklyEventItemMostDMGPlayer)
					{
						userNotFound = false;
						_logger.LogInformation("Weekly event winner {PlayerName} matched to server member {Username}.", weeklyEventItemMostDMG.Player, member.Username);

						_botState.WeeklyEventWinner = new WeeklyEventWinner { UserId = member.Id, LastEventDate = DateTime.Now };

						try
						{
							await member.SendMessageAsync("Hallo " + member.Mention + ",\n\nProficiat! Je hebt het wekelijkse event gewonnen van de **" + tank + "** met **" + weeklyEventItemMostDMG.Value + "** damage.\n" +
														  "Dit wilt zeggen dat jij de tank voor het wekelijkse event mag kiezen.\n" +
														  "Je kan je keuze maken door enkel de naam van de tank naar mij te sturen. Indien ik de tank niet kan vinden dan zal ik je voorthelpen.\n" +
														  "De enige voorwaarde is wel dat je niet een recent gekozen tank opnieuw kiest."
														  + "\n\nSucces met je keuze!");
						}
						catch (Exception ex)
						{
							_logger.LogError(ex, "Could not send the private message to weekly event winner {Username}; they cannot choose the next tank. Start the next event with the weekly command.", member.Username);
						}
						try
						{
							await generalChannel.SendMessageAsync("Feliciteer **" + weeklyEventItemMostDMG.Player.Replace(Constants.UNDERSCORE_REPLACEMENT_CHAR, '_').AdaptToChat() + "** want hij heeft het wekelijkse event gewonnen! **Proficiat!**" +
																	"\n" +
																	"`" + tank + "` met `" + weeklyEventItemMostDMG.Value + "` damage" +
																	"\n\n" +
																	"We wachten nu af tot de winnaar een nieuwe tank kiest.");
						}
						catch (Exception ex)
						{
							_logger.LogError(ex, "Could not announce the weekly event winner in the General channel.");
						}
						break;
					}
				}
			}
		}
		else
		{
			_logger.LogInformation("Weekly event finished without participants.");
			await generalChannel.SendMessageAsync("Het wekelijkse event is gedaan, helaas heeft er __niemand__ deelgenomen en is er dus geen winnaar.");
		}

		if (userNotFound)
		{
			string message = "Een weekly event winnaar was niet gevonden. Je zal handmatig een nieuw weekly event moeten aanmaken middels het `weekly` commando.";
			await botTestChannel.SendMessageAsync(message);

			_logger.LogWarning("No server member matches weekly event winner {PlayerName}; start the next weekly event manually with the weekly command.", weeklyEventItemMostDMG.Player);
		}
		else
		{
			string message = "Weekly event winnaar gevonden!";
			await botTestChannel.SendMessageAsync(message);

			_logger.LogInformation("Weekly event winner found and notified.");
		}
	}

	public async Task<List<WeeklyEventType>> CheckAndHandleWeeklyEvent(WotInspectorBattle battle)
	{
		List<WeeklyEventType> weeklyEventTypes = [];

		if (WeeklyEvent == null)
		{
			_logger.LogError("No weekly event loaded; the replay score of {PlayerName} was not checked.", battle.PlayerName);
			return weeklyEventTypes;
		}

		WotbVehicle? vehicle = await _vehiclesRepository.GetByIdAsync(battle.VehicleDescr);

		if (vehicle == null)
		{
			_logger.LogWarning("Vehicle {VehicleId} of replay {BattleId} not found in the vehicles repository; weekly event score not checked.", battle.VehicleDescr, battle.Id);
			return weeklyEventTypes;
		}

		if (string.Equals(WeeklyEvent.Tank, vehicle.Name, StringComparison.OrdinalIgnoreCase))
		{
			WotInspectorPlayerData? protagonistPlayerData = battle.ProtagonistPlayerData;

			if (protagonistPlayerData == null)
			{
				_logger.LogWarning("Replay {BattleId} has no player data; only damage, experience and credits are checked for the weekly event.", battle.Id);
			}

			//TODO: refactor into a switch statement

			if (WeeklyEvent.WeeklyEventItems[0].Value < battle.DamageMade)
			{
				weeklyEventTypes.Add(WeeklyEventType.Most_damage);
				WeeklyEvent.WeeklyEventItems[0] = new WeeklyEventItem(battle.DamageMade, battle.PlayerName, battle.DetailsUrl, weeklyEventTypes[weeklyEventTypes.Count - 1]);
			}

			if (WeeklyEvent.WeeklyEventItems[1].Value < battle.ExpBase)
			{
				weeklyEventTypes.Add(WeeklyEventType.Most_exp);
				WeeklyEvent.WeeklyEventItems[1] = new WeeklyEventItem(battle.ExpBase, battle.PlayerName, battle.DetailsUrl, weeklyEventTypes[weeklyEventTypes.Count - 1]);
			}

			if (WeeklyEvent.WeeklyEventItems[2].Value < battle.CreditsBase)
			{
				weeklyEventTypes.Add(WeeklyEventType.Most_credits);
				WeeklyEvent.WeeklyEventItems[2] = new WeeklyEventItem(battle.CreditsBase, battle.PlayerName, battle.DetailsUrl, weeklyEventTypes[weeklyEventTypes.Count - 1]);
			}

			if (WeeklyEvent.WeeklyEventItems[4].Value < protagonistPlayerData?.DamageAssistedCombined)
			{
				weeklyEventTypes.Add(WeeklyEventType.Most_assist_damage);
				WeeklyEvent.WeeklyEventItems[4] = new WeeklyEventItem(protagonistPlayerData.DamageAssistedCombined, battle.PlayerName, battle.DetailsUrl, weeklyEventTypes[weeklyEventTypes.Count - 1]);
			}

			if (WeeklyEvent.WeeklyEventItems[3].Value < protagonistPlayerData?.DamageBlocked)
			{
				weeklyEventTypes.Add(WeeklyEventType.Most_damage_bounced);
				WeeklyEvent.WeeklyEventItems[3] = new WeeklyEventItem(protagonistPlayerData.DamageBlocked, battle.PlayerName, battle.DetailsUrl, weeklyEventTypes[weeklyEventTypes.Count - 1]);
			}

			if (WeeklyEvent.WeeklyEventItems[5].Value < protagonistPlayerData?.EnemiesDestroyed)
			{
				weeklyEventTypes.Add(WeeklyEventType.Most_destroyed);
				WeeklyEvent.WeeklyEventItems[5] = new WeeklyEventItem(protagonistPlayerData.EnemiesDestroyed, battle.PlayerName, battle.DetailsUrl, weeklyEventTypes[weeklyEventTypes.Count - 1]);
			}

			if (WeeklyEvent.WeeklyEventItems[6].Value < protagonistPlayerData?.ShotsPen)
			{
				weeklyEventTypes.Add(WeeklyEventType.Most_hits);
				WeeklyEvent.WeeklyEventItems[6] = new WeeklyEventItem(protagonistPlayerData.ShotsPen, battle.PlayerName, battle.DetailsUrl, weeklyEventTypes[weeklyEventTypes.Count - 1]);
			}

			if (weeklyEventTypes.Count > 0)
			{
				_logger.LogInformation("New weekly event best score(s) by {PlayerName}: {Categories}.", battle.PlayerName, string.Join(", ", weeklyEventTypes));
			}
			else
			{
				_logger.LogInformation("Replay of {PlayerName} in the weekly event tank did not beat any best score.", battle.PlayerName);
			}

			await UpdateLastWeeklyEvent();
		}

		return weeklyEventTypes;
	}

	public async Task<string> GetStringForWeeklyEvent(IDiscordGuild guild, WotInspectorBattle battle)
	{
		string content = string.Empty;
		await ReadWeeklyEvent(guild);
		WotbVehicle? vehicle = await _vehiclesRepository.GetByIdAsync(battle.VehicleDescr);

		if (vehicle == null)
		{
			_logger.LogWarning("Vehicle {VehicleId} of replay {BattleId} not found in the vehicles repository; weekly event score not checked.", battle.VehicleDescr, battle.Id);
			return content;
		}

		if (WeeklyEvent != null &&
			DiscordMessage != null &&
			string.Equals(WeeklyEvent.Tank, vehicle.Name, StringComparison.OrdinalIgnoreCase) &&
			battle.RoomType is 1 or 5 or 7 or 4 &&
			WeeklyEvent.StartDate < battle.BattleStartTime &&
			WeeklyEvent.StartDate.AddDays(7) > battle.BattleStartTime)
		{
			List<WeeklyEventType> weeklyEventTypes = await CheckAndHandleWeeklyEvent(battle);

			if (weeklyEventTypes.Count > 0)
			{
				if (weeklyEventTypes.Count > 1)
				{
					StringBuilder sb = new();
					sb.Append("Proficiat, je hebt de beste score voor meerdere onderdelen van het wekelijkse event:\n");
					foreach (WeeklyEventType weeklyEventType in weeklyEventTypes)
					{
						sb.Append("• ");
						sb.Append(weeklyEventType.ToString().Replace('_', ' '));
						sb.Append('\n');
					}
					content = sb.ToString();
				}
				else
				{
					content = "Proficiat, je hebt de beste score voor `" + weeklyEventTypes[0].ToString().Replace('_', ' ').ToLower() + "` van het wekelijkse event.";
				}
			}
		}

		else
		{
			_logger.LogDebug("Replay {BattleId} does not count for the weekly event (event loaded: {EventLoaded}, tank {VehicleName}, room type {RoomType}, started {BattleStartTime}).",
				battle.Id, WeeklyEvent != null && DiscordMessage != null, vehicle.Name, battle.RoomType, battle.BattleStartTime);
		}

		return content + (content.Length > 0 ? Environment.NewLine : string.Empty);
	}

	public async Task ReadWeeklyEvent(IDiscordGuild guild)
	{
		if (Guard.ReturnIfNull(guild.GetChannel(_options.ChannelIds.BotTest), _logger, "Bot Test channel (used for the weekly event)", out IDiscordChannel weeklyEventChannel))
		{
			return;
		}

		try
		{
			IReadOnlyList<IDiscordMessage> msgs = await weeklyEventChannel.GetMessagesAsync(1);

			if (msgs.Count > 0)
			{
				//hier lastmessage bij dm
				IDiscordMessage message = msgs[0];

				if (message != null)
				{
					DiscordMessage = message;
					WeeklyEvent = new WeeklyEvent(message);
				}
				else
				{
					_logger.LogError("The last message in the weekly event channel could not be read.");
				}
			}
			else
			{
				_logger.LogWarning("The weekly event channel has no messages; no weekly event loaded.");
			}
		}
		catch (Exception ex)
		{
			if (ex.Message != "Not found: 404")
			{
				_logger.LogError(ex, "Error while reading the weekly event from the last message in the weekly event channel.");
			}
			else
			{
				_logger.LogWarning(ex, "The last message in the weekly event channel was not found; no weekly event loaded.");
			}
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

	public async Task CreateNewWeeklyEvent(string tank, IDiscordChannel weeklyEventChannel)
	{
		List<WeeklyEventItem> weeklyEventItems = [];

		foreach (WeeklyEventType type in Enum.GetValues<WeeklyEventType>())
		{
			weeklyEventItems.Add(new WeeklyEventItem(type));
		}

		WeeklyEvent weeklyEvent = new(tank, weeklyEventItems);

		try
		{
			await weeklyEventChannel.SendMessageAsync(weeklyEvent.GenerateEmbed());
			_logger.LogInformation("New weekly event with tank {TankName} posted in {ChannelName}.", tank, weeklyEventChannel.Name);
		}
		catch (Exception ex)
		{
			_logger.LogError(ex, "Could not post the new weekly event with tank {TankName}.", tank);
		}
	}
}
