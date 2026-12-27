namespace NLBE_Bot.Configuration;

using System.ComponentModel.DataAnnotations;

internal class MapImagesOptions
{
	/// <summary>
	/// Where the images in WorldOfTanksBlitzApi/Resources/MapImages can be downloaded; Discord shows them as the
	/// picture of a map (<c>nlbe map</c>), so this must be a public URL.
	/// </summary>
	[Required]
	public string BaseUri
	{
		get; set;
	} = string.Empty;

	/// <summary>
	/// The site with a page about each map; the key of the map (<c>rudniki_01</c>) is added to it. Replay cards and <c>nlbe map</c> link the map name to it, or show only the name when this is empty.
	/// </summary>
	public string PageBaseUri
	{
		get; set;
	} = string.Empty;
}
