namespace NLBE_Bot.Configuration;

public class RoleIdsOptions
{
	[RequiredId]
	public ulong Noob
	{
		get; set;
	}

	[RequiredId]
	public ulong Members
	{
		get; set;
	}

	[RequiredId]
	public ulong MustReadRules
	{
		get; set;
	}
}
