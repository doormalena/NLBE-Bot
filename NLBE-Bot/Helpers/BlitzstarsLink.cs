namespace NLBE_Bot.Helpers;

using System.Linq;

/// <summary>
/// Links to the statistics of a player on Blitzstars.
/// </summary>
internal static class BlitzstarsLink
{
	private const string PlayerPage = "https://www.blitzstars.com/player/eu/";

	/// <returns>The page of the player, or empty when this is not a WoTB player name (the name in a replay is untrusted).</returns>
	public static string OfPlayer(string? playerName)
	{
		return !string.IsNullOrEmpty(playerName) && playerName.All(c => char.IsAsciiLetterOrDigit(c) || c == '_') ? PlayerPage + playerName : string.Empty;
	}
}
