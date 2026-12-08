namespace NLBE_Bot.Blitzstars;

using System.Collections.Generic;

public class PlayerTankAndTankHistory
{
	public required Vehicle PlayerTank
	{
		get; set;
	}
	public required List<TankHistory> TnkHistoryList
	{
		get; set;
	}
}
