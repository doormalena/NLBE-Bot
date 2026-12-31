namespace NLBE_Bot.Interfaces;

using NLBE_Bot.Models;
using System;

/// <summary>
/// Whether the bot's gateway connection to Discord is up, from the client's connection events. The guild cache stays filled
/// while the connection is down, so it cannot tell.
/// </summary>
internal interface IDiscordConnectionState
{
	/// <summary>
	/// True from the Ready or Resumed event until the socket closes.
	/// </summary>
	public bool IsConnected
	{
		get;
	}

	/// <summary>
	/// True once the bot has been connected. Before that, the bot is starting rather than having lost its connection.
	/// </summary>
	public bool HasBeenConnected
	{
		get;
	}

	public void SetConnected(DateTimeOffset now);

	public void SetDisconnected(DateTimeOffset now);

	/// <summary>
	/// Returns the connection loss that ended since the last call, if any, and forgets it. Several losses are combined into one,
	/// from the start of the first to the end of the last.
	/// </summary>
	public ConnectionOutage? TakeOutage();

	/// <summary>
	/// The bot itself starts closing the connection.
	/// </summary>
	public void SetCloseRequest(GatewayCloseRequest request);

	/// <summary>
	/// Returns the close the bot started for the current connection, if any, and forgets it.
	/// </summary>
	public GatewayCloseRequest? TakeCloseRequest();

	/// <summary>
	/// Discord closed the connection with a code that DSharpPlus does not get to see, so that it reconnects.
	/// </summary>
	public void SetHiddenClose(GatewayClose close);

	/// <summary>
	/// Returns the close DSharpPlus did not get to see for the current connection, if any, and forgets it.
	/// </summary>
	public GatewayClose? TakeHiddenClose();
}
