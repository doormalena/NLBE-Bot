namespace NLBE_Bot.Configuration;

using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

internal class MapImagesOptions
{
	/// <summary>
	/// Where the images in WorldOfTanksBlitzApi/Resources/MapImages can be downloaded; Discord shows them as the
	/// picture of a map (<c>nlbe map</c>) and replay cards link to them, so this must be a public URL.
	/// </summary>
	[Required]
	public string BaseUri
	{
		get; set;
	} = string.Empty;

	/// <summary>
	/// The ID of the application emoji (Discord Developer Portal, the application, Emojis) of each map image, by the name of the image
	/// without its extension (<c>himmelsdorf</c>). It is shown before the map name; a map without an ID only shows its name.
	/// </summary>
	public Dictionary<string, ulong> Emojis
	{
		get; set;
	} = [];
}
