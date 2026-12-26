namespace NLBE_Bot.Helpers;

using NLBE_Bot.Interfaces;
using NLBE_Bot.Services;

/// <summary>
/// Names a member in the messages of the bot: by their in-game (WoTB) player name, never by their Discord username.
/// </summary>
internal static class InGameName
{
	/// <summary>
	/// The player name in a server display name, without the clan tag; the display name itself when it holds no player name.
	/// Not escaped: use it where Discord shows no markdown (the author of an embed), and <c>Format</c> everywhere else.
	/// </summary>
	public static string FromDisplayName(string displayName)
	{
		string playerName = UserService.ParseDisplayName(displayName).PlayerName;
		return playerName.Length > 0 ? playerName : displayName;
	}

	/// <inheritdoc cref="FromDisplayName"/>
	public static string Of(IDiscordMember member)
	{
		return FromDisplayName(member.DisplayName);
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
