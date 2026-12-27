namespace WorldOfTanksBlitzApi.Models;

using System.Collections.Generic;
using System.Text.Json.Serialization;

public class MapInfo
{
	[JsonInclude, JsonPropertyName("id")]
	public int Id
	{
		get; internal set;
	}

	[JsonInclude, JsonPropertyName("key")]
	public string Key
	{
		get; internal set;
	} = string.Empty;

	[JsonInclude, JsonPropertyName("name")]
	public string Name
	{
		get; internal set;
	} = string.Empty;

	[JsonInclude, JsonPropertyName("localization_code")]
	public string LocalizationCode
	{
		get; internal set;
	} = string.Empty;

	[JsonInclude, JsonPropertyName("modes")]
	public List<int> Modes
	{
		get; internal set;
	} = [];

	/// <summary>
	/// The file name of the map image in <c>Resources/MapImages</c>, e.g. <c>himmelsdorf.png</c>; empty when there is no image.
	/// Sections of a map (e.g. "Mines - Hill") use the image of the whole map.
	/// </summary>
	[JsonInclude, JsonPropertyName("image")]
	public string Image
	{
		get; internal set;
	} = string.Empty;

	/// <summary>The page about the map on an online map site, or empty when it has none.</summary>
	public string PageUrl
	{
		get; set;
	} = string.Empty;

	public string? ImageUrl
	{
		get; set;
	} = string.Empty;
}
