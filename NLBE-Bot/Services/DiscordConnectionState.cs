namespace NLBE_Bot.Services;

using NLBE_Bot.Interfaces;
using NLBE_Bot.Models;
using System;
using System.Threading;

/// <summary>
/// Tracks the gateway connection from the client's events, which <see cref="EventHandlers.BotEventHandler"/> reports.
/// </summary>
internal sealed class DiscordConnectionState : IDiscordConnectionState
{
	private readonly Lock _lock = new();
	private bool _isConnected;
	private bool _hasBeenConnected;
	private DateTimeOffset? _disconnectedSince;
	private ConnectionOutage? _outage;
	private GatewayCloseRequest? _closeRequest;
	private GatewayClose? _hiddenClose;

	public bool IsConnected
	{
		get
		{
			lock (_lock)
			{
				return _isConnected;
			}
		}
	}

	public bool HasBeenConnected
	{
		get
		{
			lock (_lock)
			{
				return _hasBeenConnected;
			}
		}
	}

	public void SetConnected(DateTimeOffset now)
	{
		lock (_lock)
		{
			if (_disconnectedSince is DateTimeOffset since)
			{
				_outage = new ConnectionOutage(since, now).CombineWith(_outage);
				_disconnectedSince = null;
			}

			_isConnected = true;
			_hasBeenConnected = true;
		}
	}

	public void SetDisconnected(DateTimeOffset now)
	{
		lock (_lock)
		{
			if (_isConnected)
			{
				_isConnected = false;
				_disconnectedSince = now;
			}
		}
	}

	public ConnectionOutage? TakeOutage()
	{
		lock (_lock)
		{
			ConnectionOutage? outage = _outage;
			_outage = null;
			return outage;
		}
	}

	public void SetCloseRequest(GatewayCloseRequest request)
	{
		lock (_lock)
		{
			_closeRequest = request;
		}
	}

	public GatewayCloseRequest? TakeCloseRequest()
	{
		lock (_lock)
		{
			GatewayCloseRequest? request = _closeRequest;
			_closeRequest = null;
			return request;
		}
	}

	public void SetHiddenClose(GatewayClose close)
	{
		lock (_lock)
		{
			_hiddenClose = close;
		}
	}

	public GatewayClose? TakeHiddenClose()
	{
		lock (_lock)
		{
			GatewayClose? close = _hiddenClose;
			_hiddenClose = null;
			return close;
		}
	}
}
