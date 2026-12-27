namespace NLBE_Bot.Helpers;

using NLBE_Bot.Interfaces;
using NLBE_Bot.Services;
using System;
using System.Text.RegularExpressions;

/// <summary>
/// Names a member in the messages of the bot: by their in-game (WoTB) player name with their clan tag in front of it, never by
/// their Discord username. The clan tag is only shown: players are always matched by <see cref="PlayerNameOf"/>.
/// </summary>
internal static class InGameName
{
	// Wargaming allows 2 to 5 letters, digits, hyphens and underscores.
	public const string ClanTagExpression = "[A-Za-z0-9_-]{1,5}";
	private static readonly Regex ClanTagPattern = new("^" + ClanTagExpression + @"\z", RegexOptions.Compiled, TimeSpan.FromSeconds(1));

	/// <summary>
	/// The player name in a server display name, with the clan tag in front of it when there is one (<c>[NLBE] Player</c>);
	/// the display name itself when it holds no player name. Not escaped: use it where Discord shows no markdown (the author of
	/// an embed), and <c>Format</c> everywhere else.
	/// </summary>
	public static string FromDisplayName(string displayName)
	{
		string playerName = UserService.ParseDisplayName(displayName).PlayerName;
		return playerName.Length > 0 ? WithClanTag(ClanTagOf(displayName), playerName) : displayName;
	}

	/// <inheritdoc cref="FromDisplayName"/>
	public static string Of(IDiscordMember member)
	{
		return FromDisplayName(member.DisplayName);
	}

	/// <summary>
	/// The player name in a server display name without the clan tag, to recognise a player: a player can change clans. The
	/// display name itself when it holds no player name.
	/// </summary>
	public static string PlayerNameOf(string displayName)
	{
		string playerName = UserService.ParseDisplayName(displayName).PlayerName;
		return playerName.Length > 0 ? playerName : displayName;
	}

	/// <summary>
	/// The clan tag in a server display name, without brackets; empty when there is none.
	/// </summary>
	public static string ClanTagOf(string displayName)
	{
		return UserService.ParseDisplayName(displayName).ClanTag.Trim('[', ']', ' ');
	}

	/// <summary>
	/// The clan tag in a replay, or empty when it is not a clan tag: a replay is untrusted.
	/// </summary>
	public static string ValidClanTag(string? clanTag)
	{
		return clanTag != null && ClanTagPattern.IsMatch(clanTag) ? clanTag : string.Empty;
	}

	/// <summary>
	/// The clan tag and the player name, without brackets when there is no clan tag. Not escaped.
	/// </summary>
	public static string WithClanTag(string? clanTag, string playerName)
	{
		return string.IsNullOrWhiteSpace(clanTag) ? playerName : $"[{clanTag}] {playerName}";
	}

	/// <summary>
	/// A player name with the clan tag in front of it when there is one, ready to show in a message.
	/// </summary>
	public static string Format(string? clanTag, string playerName)
	{
		return Format(WithClanTag(clanTag, playerName));
	}

	/// <summary>
	/// A player name, ready to show in a message: underscores restored, markdown escaped, no mentions.
	/// </summary>
	public static string Format(string playerName)
	{
		return playerName.Replace(Constants.UNDERSCORE_REPLACEMENT_CHAR, '_').EscapeUserText().AdaptToChat();
	}

	/// <summary>
	/// The in-game name of a member, ready to show in a message.
	/// </summary>
	public static string Format(IDiscordMember member)
	{
		return Format(Of(member));
	}

	/// <summary>
	/// The in-game name of a member, ready to show in a message. Someone who left the server has no display name, so they are
	/// shown by <paramref name="userId"/>.
	/// </summary>
	public static string Format(IDiscordMember? member, ulong userId)
	{
		return member != null ? Format(member) : Format($"Onbekend lid ({userId})");
	}
}
