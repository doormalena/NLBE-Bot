namespace NLBE_Bot.Configuration;

using System.ComponentModel.DataAnnotations;

internal class BlitzKitApiOptions
{
	[Required]
	public string BaseUri
	{
		get; set;
	} = string.Empty;
}
