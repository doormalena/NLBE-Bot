namespace NLBE_Bot.Tests.Logging;

using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NLBE_Bot.Logging;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using System.Security;

[TestClass]
public class SafeEventLogLoggerProviderTests
{
	private ILoggerProvider? _innerProvider;
	private ILogger? _innerLogger;
	private List<Exception>? _reported;
	private SafeEventLogLoggerProvider? _provider;
	private Exception? _failure;

	[TestInitialize]
	public void Setup()
	{
		_innerLogger = Substitute.For<ILogger>();
		_innerProvider = Substitute.For<ILoggerProvider, ISupportExternalScope>();
		_innerProvider.CreateLogger(Arg.Any<string>()).Returns(_innerLogger);
		_reported = [];
		_provider = new SafeEventLogLoggerProvider(_innerProvider, _reported.Add);
	}

	[TestMethod]
	public void Constructor_Throws_WhenAnArgumentIsNull()
	{
		Assert.ThrowsExactly<ArgumentNullException>(() => new SafeEventLogLoggerProvider(null!, _ => { }));
		Assert.ThrowsExactly<ArgumentNullException>(() => new SafeEventLogLoggerProvider(_innerProvider!, null!));
	}

	[TestMethod]
	public void ProviderAlias_IsEventLog_SoTheEventLogConfigurationSectionStillApplies()
	{
		// Act.
		ProviderAliasAttribute? alias = typeof(SafeEventLogLoggerProvider).GetCustomAttribute<ProviderAliasAttribute>();

		// Assert.
		Assert.AreEqual("EventLog", alias?.Alias);
	}

	[TestMethod]
	public void Log_PassesTheEntryOn_WhenTheEventLogWorks()
	{
		// Arrange.
		ILogger logger = _provider!.CreateLogger("Category");
		InvalidOperationException exception = new("failure");

		// Act.
		logger.LogError(exception, "Something {Value} happened.", 42);

		// Assert.
		_innerProvider!.Received(1).CreateLogger("Category");
		_innerLogger!.Received(1).Log(LogLevel.Error, Arg.Any<EventId>(), Arg.Is<object>(o => o.ToString() == "Something 42 happened."), exception, Arg.Any<Func<object, Exception?, string>>());
		Assert.IsEmpty(_reported!);
	}

	[TestMethod]
	[DataRow(typeof(Win32Exception), DisplayName = "The interface is unknown (Event Log service stopped)")]
	[DataRow(typeof(InvalidOperationException), DisplayName = "No access to the event source")]
	[DataRow(typeof(SecurityException), DisplayName = "No permission to create the event source")]
	public void Log_DoesNotThrowAndReportsOnce_WhenTheEventLogFails(Type exceptionType)
	{
		// Arrange.
		Exception failure = (Exception) Activator.CreateInstance(exceptionType)!;
		ArrangeFailingWrites(failure);
		ILogger logger = _provider!.CreateLogger("Microsoft.Hosting.Lifetime");

		// Act.
		logger.LogInformation("Application is shutting down...");
		logger.LogWarning("Saving the bot state.");

		// Assert.
		Assert.HasCount(1, _reported!);
		Assert.AreSame(failure, _reported![0]);
	}

	[TestMethod]
	public void Log_ReportsAgain_WhenTheEventLogFailsAfterItWorkedAgain()
	{
		// Arrange.
		ILogger logger = _provider!.CreateLogger("Category");
		ArrangeFailingWrites(new Win32Exception(1717));
		logger.LogWarning("First failure.");
		_failure = null;
		logger.LogWarning("Written.");
		ArrangeFailingWrites(new Win32Exception(1717));

		// Act.
		logger.LogWarning("Second failure.");

		// Assert.
		Assert.HasCount(2, _reported!);
	}

	[TestMethod]
	public void Log_Throws_WhenTheFailureIsNotAnEventLogFailure()
	{
		// Arrange.
		ArrangeFailingWrites(new OutOfMemoryException());
		ILogger logger = _provider!.CreateLogger("Category");

		// Act and assert.
		Assert.ThrowsExactly<OutOfMemoryException>(() => logger.LogWarning("Out of memory."));
		Assert.IsEmpty(_reported!);
	}

	[TestMethod]
	[DataRow(typeof(ObjectDisposedException), DisplayName = "File logger disposed")]
	[DataRow(typeof(InvalidOperationException), DisplayName = "File logger unavailable")]
	public void Log_DoesNotThrow_WhenReportingTheFailureFails(Type reportExceptionType)
	{
		// Arrange.
		Exception reportFailure = reportExceptionType == typeof(ObjectDisposedException) ? new ObjectDisposedException("logger") : new InvalidOperationException("closed");
		SafeEventLogLoggerProvider provider = new(_innerProvider!, _ => throw reportFailure);
		ArrangeFailingWrites(new Win32Exception(1717));
		ILogger logger = provider.CreateLogger("Category");

		// Act.
		logger.LogWarning("Shutting down.");

		// Assert.
		_innerLogger!.ReceivedWithAnyArgs(1).Log<object>(default, default, default!, default, default!);
	}

	[TestMethod]
	public void IsEnabledAndBeginScope_AreHandledByTheInnerLogger()
	{
		// Arrange.
		IDisposable scope = Substitute.For<IDisposable>();
		_innerLogger!.IsEnabled(LogLevel.Debug).Returns(false);
		_innerLogger.IsEnabled(LogLevel.Warning).Returns(true);
		_innerLogger.BeginScope("scope").Returns(scope);
		ILogger logger = _provider!.CreateLogger("Category");

		// Act and assert.
		Assert.IsFalse(logger.IsEnabled(LogLevel.Debug));
		Assert.IsTrue(logger.IsEnabled(LogLevel.Warning));
		Assert.AreSame(scope, logger.BeginScope("scope"));
	}

	[TestMethod]
	public void SetScopeProvider_IsPassedOn_WhenTheInnerProviderSupportsScopes()
	{
		// Arrange.
		IExternalScopeProvider scopeProvider = Substitute.For<IExternalScopeProvider>();

		// Act.
		_provider!.SetScopeProvider(scopeProvider);

		// Assert.
		((ISupportExternalScope) _innerProvider!).Received(1).SetScopeProvider(scopeProvider);
	}

	[TestMethod]
	public void SetScopeProvider_DoesNothing_WhenTheInnerProviderDoesNotSupportScopes()
	{
		// Arrange.
		ILoggerProvider inner = Substitute.For<ILoggerProvider>();
		SafeEventLogLoggerProvider provider = new(inner, _ => { });

		// Act.
		provider.SetScopeProvider(Substitute.For<IExternalScopeProvider>());

		// Assert.
		Assert.IsFalse(inner.ReceivedCalls().Any());
	}

	[TestMethod]
	public void Dispose_DisposesTheInnerProvider()
	{
		// Act.
		_provider!.Dispose();

		// Assert.
		_innerProvider!.Received(1).Dispose();
	}

	private void ArrangeFailingWrites(Exception failure)
	{
		_innerLogger!.IsEnabled(Arg.Any<LogLevel>()).Returns(true);
		_failure = failure;
		_innerLogger.WhenForAnyArgs(l => l.Log<object>(default, default, default!, default, default!)).Do(_ =>
		{
			if (_failure != null)
			{
				throw _failure;
			}
		});
	}
}
