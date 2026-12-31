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

	/// <summary>
	/// Returns the member's nickname with the clan tag in line with their clan role. With the <c>Nlbe</c> or <c>Nlbe2</c> role the tag
	/// becomes that role's name (<c>[NLBE2] Player</c>), also when the tag was missing, different or missed a bracket. Without a
	/// clan role an NLBE tag is emptied (<c>[] Player</c>), since only a Discord admin gives the clan role. Any other nickname is returned
	/// unchanged, without trailing spaces.
	/// </summary>
	public string GetNicknameMatchingClanRole(IDiscordMember member);

	/// <summary>
	/// Applies the rule of <see cref="GetNicknameMatchingClanRole"/> to <paramref name="nickname"/> instead of the member's current
	/// nickname, for example to the nickname the WoTB API expects: the clan role decides the NLBE tags, so the bot does not set a
	/// nickname that its own clan role check would undo.
	/// </summary>
	public string ApplyClanRole(IDiscordMember member, string nickname);

	public WotbPlayerNameInfo GetWotbPlayerNameFromDisplayName(string displayName);

	/// <summary>Returns the nickname the server rules require for the WoTB player with exactly this name (<c>[CLAN] PlayerName</c>), or <c>null</c> when no such player exists.</summary>
	public Task<string?> GetExpectedNicknameAsync(string playerName);

	public Task ShowMemberInfo(IDiscordChannel channel, object gebruiker);

	public Task<List<EmbedField>> ListInPlayerEmbed(int columns, List<WotbClanMember> memberList, string searchTerm, IDiscordGuild guild);

	public List<EmbedField> ListInMemberEmbed(int columns, List<IDiscordMember> memberList, string searchTerm);

	public Task<WotbAccountInfo?> SearchPlayer(IDiscordChannel channel, IDiscordMember member, IDiscordUser user, string guildName, string naam);
}
