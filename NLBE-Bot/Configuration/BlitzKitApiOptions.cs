namespace NLBE_Bot.Configuration;

using System.ComponentModel.DataAnnotations;

internal class BlitzKitApiOptions
{
	[Required]
	public string BaseUri
	{
		get; set;
	} = string.Empty;

	/// <summary>
	/// The address of the BlitzKit tank pages; a tank's page is this address, a slash and the tank's slug (e.g. <c>wz-120</c>).
	/// </summary>
	[Required]
	public string TankPageBaseUri
	{
		get; set;
	} = "https://blitzkit.app/tanks";
}
