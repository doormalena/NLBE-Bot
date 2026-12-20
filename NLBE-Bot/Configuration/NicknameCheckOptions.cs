namespace NLBE_Bot.Configuration;

using System.ComponentModel.DataAnnotations;

/// <summary>
/// Settings of the daily nickname check (section <c>NLBEBot:NicknameCheck</c>).
/// </summary>
internal class NicknameCheckOptions
{
	/// <summary>
	/// After how many daily checks in a row a nickname without a WoTB player is reported as a proposal to remove the member;
	/// from then on the bot no longer asks the member, and no longer reports them, until the nickname matches again.
	/// </summary>
	[Range(1, 365)]
	public int DaysBeforeRemovalProposal
	{
		get; set;
	} = 5;
}
