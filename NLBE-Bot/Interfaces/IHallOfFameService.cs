namespace NLBE_Bot.Interfaces;

using NLBE_Bot.Models;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

internal interface IHallOfFameService
{
	public Task<Tuple<string, IDiscordMessage?>> Handle(string title, IDiscordAttachment attachment, IDiscordChannel channel, IDiscordGuild guild, IDiscordMember member, IDiscordMessage lastCreatedDiscordMessage);

	public Task<bool> CreateOrCleanHOFMessages(IDiscordChannel HOFchannel, List<Tuple<int, IDiscordMessage>> tiersFound);

	public Task EditHOFMessage(IDiscordMessage message, List<Tuple<string, List<TankHof>>> tierHOF);

	public Task<List<Tuple<string, List<TankHof>>>> GetTankHofsPerPlayer(IDiscordGuild guild);

	public List<Tuple<string, List<TankHof>>> ConvertHOFMessageToTupleListAsync(IDiscordMessage message, int TIER);

	public List<IDiscordMessage> GetTierMessages(int tier, IReadOnlyList<IDiscordMessage> messages);

	/// <summary>
	/// Reposts the Hall of Fame tier messages as this bot when another bot posted any of them, and deletes the old ones.
	/// </summary>
	/// <returns>The number of reposted messages, 0 when there was nothing to migrate, or null when the channel is missing.</returns>
	public Task<int?> MigrateHOFMessages(IDiscordGuild guild);

	public Task HofAfterUpload(Tuple<string, IDiscordMessage?> returnedTuple, IDiscordMessage uploadMessage);

}
