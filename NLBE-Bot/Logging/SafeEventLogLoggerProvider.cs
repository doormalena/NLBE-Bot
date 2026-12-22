namespace NLBE_Bot.Logging;

using Microsoft.Extensions.Logging;
using System;
using System.ComponentModel;
using System.Security;
using System.Threading;

/// <summary>
/// Wraps the Windows Event Log provider so a failing write never reaches the caller. While Windows shuts down, the Event Log
/// service can stop before the bot; <see cref="Logger"/> rethrows a provider failure, which would abort the code that logged
/// (e.g. saving the bot state on stop). A failed entry is dropped (the other providers still have it), and the first failure
/// is reported through <paramref name="reportFailure"/>; after a successful write, a new failure is reported again.
/// The alias keeps the <c>Logging:EventLog</c> configuration section working.
/// </summary>
[ProviderAlias("EventLog")]
internal sealed class SafeEventLogLoggerProvider(ILoggerProvider inner, Action<Exception> reportFailure) : ILoggerProvider, ISupportExternalScope
{
	private readonly ILoggerProvider _inner = inner ?? throw new ArgumentNullException(nameof(inner));
	private readonly Action<Exception> _reportFailure = reportFailure ?? throw new ArgumentNullException(nameof(reportFailure));
	private int _failing;

	public ILogger CreateLogger(string categoryName)
	{
		return new SafeLogger(_inner.CreateLogger(categoryName), this);
	}

	public void SetScopeProvider(IExternalScopeProvider scopeProvider)
	{
		if (_inner is ISupportExternalScope supportsScopes)
		{
			supportsScopes.SetScopeProvider(scopeProvider);
		}
	}

	public void Dispose()
	{
		_inner.Dispose();
	}

	internal static bool IsEventLogFailure(Exception ex)
	{
		return ex is Win32Exception or InvalidOperationException or SecurityException;
	}

	private void OnWritten()
	{
		Interlocked.Exchange(ref _failing, 0);
	}

	private void OnFailed(Exception ex)
	{
		if (Interlocked.Exchange(ref _failing, 1) == 1)
		{
			return;
		}

		try
		{
			_reportFailure(ex);
		}
		catch (Exception reportEx) when (reportEx is ObjectDisposedException or InvalidOperationException)
		{
			// The fallback logger is already disposed while the host stops; nothing is left to report to.
		}
	}

	private sealed class SafeLogger(ILogger inner, SafeEventLogLoggerProvider provider) : ILogger
	{
		public IDisposable? BeginScope<TState>(TState state) where TState : notnull
		{
			return inner.BeginScope(state);
		}

		public bool IsEnabled(LogLevel logLevel)
		{
			return inner.IsEnabled(logLevel);
		}

		public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
		{
			try
			{
				inner.Log(logLevel, eventId, state, exception, formatter);
				provider.OnWritten();
			}
			catch (Exception ex) when (IsEventLogFailure(ex))
			{
				provider.OnFailed(ex);
			}
		}
	}
}
