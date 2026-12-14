namespace NLBE_Bot.Configuration;

using System.ComponentModel.DataAnnotations;

internal class MapImagesOptions
{
	/// <summary>
	/// Where the images in WorldOfTanksBlitzApi/Resources/MapImages can be downloaded; Discord shows them as the
	/// thumbnail of replay messages, so this must be a public URL.
	/// </summary>
	[Required]
	public string BaseUri
	{
		get; set;
	} = string.Empty;
}
