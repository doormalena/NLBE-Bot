namespace NLBE_Bot.Models;

/// <summary>
/// A close of the gateway connection that the bot itself (DSharpPlus) started, with the code and reason it sent to Discord.
/// </summary>
internal sealed record GatewayCloseRequest(int Code, string Reason)
{
	/// <summary>
	/// The reason DSharpPlus gives when it closes the connection because Discord asked the bot to reconnect (opcode 7).
	/// DSharpPlus has no event for that request and logs it only at Trace level, which also logs the login message.
	/// </summary>
	internal const string ReconnectRequestedReason = "OP7 acknowledged";

	public bool IsReconnectRequest => Reason == ReconnectRequestedReason;
}
