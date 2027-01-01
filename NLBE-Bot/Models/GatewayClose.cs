namespace NLBE_Bot.Models;

/// <summary>
/// A close of the gateway connection by Discord with a code after which a bot may connect again, although DSharpPlus does not.
/// The codes are in the table of gateway close event codes in Discord's documentation (Opcodes and Status Codes). The codes it
/// does not allow (4004 and 4010 to 4014) need someone to fix the bot's configuration.
/// </summary>
internal sealed record GatewayClose(int Code, string Reason)
{
	/// <summary>
	/// After these codes the old session is gone (4003, 4009) or resuming it is what Discord refused (4007), so trying to resume it
	/// can fail again and again.
	/// </summary>
	public bool NeedsNewSession => Code is 4003 or 4007 or 4009;

	/// <summary>
	/// Whether Discord allows a reconnect after a code that stops DSharpPlus.
	/// </summary>
	public static bool AllowsReconnect(int code)
	{
		return code is 4001 or 4002 or 4003 or 4005 or 4007 or 4008 or 4009;
	}
}
