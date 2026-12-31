namespace WorldOfTanksBlitzApi.Models;

using System.Collections.Generic;
using System.Text.Json.Serialization;

public class WotbVehicle
{
	[JsonInclude, JsonPropertyName("tank_id")]
	public long TankId
	{
		get; internal set;
	}

	[JsonInclude, JsonPropertyName("name")]
	public string Name { get; internal set; } = string.Empty;

	[JsonInclude, JsonPropertyName("description")]
	public string Description { get; internal set; } = string.Empty;

	[JsonInclude, JsonPropertyName("tier")]
	public int Tier
	{
		get; internal set;
	}

	/// <summary>
	/// The tier in the encyclopedia of Wargaming, or <c>null</c> when it does not have this tank. Only known for the list of all tanks.
	/// </summary>
	[JsonIgnore]
	public int? WargamingTier
	{
		get; internal set;
	}

	/// <summary>
	/// The tier in the tank definitions of BlitzKit, or <c>null</c> when they do not have this tank or could not be loaded. Only known
	/// for the list of all tanks. When it differs from <see cref="WargamingTier"/>, one of them is not up to date.
	/// </summary>
	[JsonIgnore]
	public int? BlitzKitTier
	{
		get; internal set;
	}

	[JsonInclude, JsonPropertyName("type")]
	public string Type { get; internal set; } = string.Empty;

	[JsonInclude, JsonPropertyName("nation")]
	public string Nation { get; internal set; } = string.Empty;

	[JsonInclude, JsonPropertyName("is_premium")]
	public bool IsPremium
	{
		get; internal set;
	}

	/// <summary>
	/// The part of the BlitzKit tank page address after <c>/tanks/</c> (e.g. <c>wz-120</c>). Only known for tanks read from the BlitzKit tank definitions.
	/// </summary>
	[JsonIgnore]
	public string Slug { get; internal set; } = string.Empty;

	/// <summary>
	/// Whether this is a collector tank. Only known for tanks read from the BlitzKit tank definitions.
	/// </summary>
	[JsonIgnore]
	public bool IsCollector
	{
		get; internal set;
	}

	/// <summary>
	/// The full name (e.g. <c>Object 777 Version II</c> for <c>Obj. 777 II</c>), or empty. Only known for tanks read from the BlitzKit tank definitions.
	/// </summary>
	[JsonIgnore]
	public string FullName { get; internal set; } = string.Empty;

	/// <summary>
	/// Whether players cannot get this tank yet. Only known for tanks read from the BlitzKit tank definitions.
	/// </summary>
	[JsonIgnore]
	public bool IsTesting
	{
		get; internal set;
	}

	/// <summary>
	/// Whether this tank was removed from the game. Only known for tanks read from the BlitzKit tank definitions.
	/// </summary>
	[JsonIgnore]
	public bool IsDeprecated
	{
		get; internal set;
	}

	/// <summary>
	/// Other names of this tank (e.g. <c>Object 140</c> for <c>Obj. 140</c>), to recognise it by, also in older messages of the bot.
	/// </summary>
	[JsonIgnore]
	public IReadOnlyList<string> Aliases { get; internal set; } = [];

	[JsonInclude, JsonPropertyName("engines")]
	public List<int> Engines { get; internal set; } = [];

	[JsonInclude, JsonPropertyName("guns")]
	public List<int> Guns { get; internal set; } = [];

	[JsonInclude, JsonPropertyName("suspensions")]
	public List<int> Suspensions { get; internal set; } = [];

	[JsonInclude, JsonPropertyName("turrets")]
	public List<int> Turrets { get; internal set; } = [];
}
