namespace NLBE_Bot.Models;

using System.Collections.Generic;

public class TankHof(string link, string speler, string tank, int damage, int tier)
{
	public string Link
	{
		get;
	} = link;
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
