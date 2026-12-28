namespace NLBE_Bot.Configuration;

using System.Collections.Generic;

/// <summary>
/// Settings of the weekly event messages (section <c>NLBEBot:WeeklyEvent</c>).
/// </summary>
internal class WeeklyEventOptions
{
	/// <summary>
	/// The ID of the application emoji (Discord Developer Portal, the application, Emojis) of each nation, by nation key
	/// (<c>china</c>, <c>ussr</c>, <c>germany</c>, <c>usa</c>, <c>uk</c>, <c>france</c>, <c>japan</c>, <c>european</c>, <c>other</c>).
	/// The emoji is named <c>nation_&lt;key&gt;</c> (see <see cref="Services.TankCardService.NationEmojiName"/>). A nation without an ID gets a flag emoji.
	/// </summary>
	public Dictionary<string, ulong> NationEmojis
	{
		get; set;
	} = [];
}
