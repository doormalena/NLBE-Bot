namespace NLBE_Bot.Interfaces;

using NLBE_Bot.Models;
using System.Collections.Generic;
using System.Threading.Tasks;
using WorldOfTanksBlitzApi.Models;

internal interface IUserService
{
	public Task<IDiscordMember?> GetDiscordMember(IDiscordGuild guild, ulong userID);

	/// <summary>Changes the nickname; returns false when it failed. Throws <see cref="System.UnauthorizedAccessException"/> when the bot lacks permission.</summary>
	public Task<bool> ChangeMemberNickname(IDiscordMember member, string nickname);

	public string UpdateName(IDiscordMember member, string oldName);

	public WotbPlayerNameInfo GetWotbPlayerNameFromDisplayName(string displayName);

	/// <summary>Returns the nickname the server rules require for the WoTB player with exactly this name (<c>[CLAN] PlayerName</c>), or <c>null</c> when no such player exists.</summary>
	public Task<string?> GetExpectedNicknameAsync(string playerName);

	public Task ShowMemberInfo(IDiscordChannel channel, object gebruiker);

	public Task<List<DEF>> ListInPlayerEmbed(int columns, List<WotbClanMember> memberList, string searchTerm, IDiscordGuild guild);

	public List<DEF> ListInMemberEmbed(int columns, List<IDiscordMember> memberList, string searchTerm);

	public Task<WotbAccountInfo?> SearchPlayer(IDiscordChannel channel, IDiscordMember member, IDiscordUser user, string guildName, string naam);
}
