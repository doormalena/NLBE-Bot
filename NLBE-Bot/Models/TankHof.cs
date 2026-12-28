namespace NLBE_Bot.Models;

using System.Collections.Generic;
using WorldOfTanksBlitzApi.Tools;

/// <param name="link">The link to the replay. It is kept without its query: older scores have a long one, which fills up the messages.</param>
public class TankHof(string link, string speler, string tank, int damage, int tier)
{
	public string Link
	{
		get;
	} = ReplayLink.WithoutQuery(link);
	public string Speler
	{
		get; set;
	} = speler;
	public string Tank
	{
		get;
	} = tank;
	public int Damage
	{
		get;
	} = damage;
	public int Tier
	{
		get;
	} = tier;
	/// <summary>
	/// Other names of the tank, which the Hall of Fame may still have it under.
	/// </summary>
	public IReadOnlyList<string> OtherTankNames { get; init; } = [];
	public short Place { get; set; } = 1;
}
