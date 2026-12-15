namespace NLBE_Bot.Tests.Helpers;

using Microsoft.Extensions.Logging;
using NLBE_Bot.Helpers;
using NSubstitute;

[TestClass]
public class GuardTests
{
	[TestMethod]
	public void ReturnIfNull_LogsAnError_WhenTheNameIsMissingForTheFirstTime()
	{
		// Arrange.
		ILogger logger = Substitute.For<ILogger>();
		logger.IsEnabled(Arg.Any<LogLevel>()).Returns(true);

		// Act.
		bool isNull = Guard.ReturnIfNull<string>(null, logger, "Test channel", out string result);

		// Assert.
		Assert.IsTrue(isNull);
		Assert.IsNull(result);
		VerifyLogged(logger, LogLevel.Error, 1);
		VerifyLogged(logger, LogLevel.Warning, 0);
	}

	[TestMethod]
	public void ReturnIfNull_LogsAWarning_WhenTheSameNameIsMissingAgain()
	{
		// Arrange.
		ILogger logger = Substitute.For<ILogger>();
		logger.IsEnabled(Arg.Any<LogLevel>()).Returns(true);
		Guard.ReturnIfNull<string>(null, logger, "Test channel", out _);

		// Act.
		Guard.ReturnIfNull<string>(null, logger, "Test channel", out _);

		// Assert.
		VerifyLogged(logger, LogLevel.Error, 1);
		VerifyLogged(logger, LogLevel.Warning, 1);
	}

	[TestMethod]
	public void ReturnIfNull_LogsAnErrorAgain_WhenAnotherNameIsMissing()
	{
		// Arrange.
		ILogger logger = Substitute.For<ILogger>();
		logger.IsEnabled(Arg.Any<LogLevel>()).Returns(true);
		Guard.ReturnIfNull<string>(null, logger, "Test channel", out _);

		// Act.
		Guard.ReturnIfNull<string>(null, logger, "Test role", out _);

		// Assert.
		VerifyLogged(logger, LogLevel.Error, 2);
	}

	[TestMethod]
	public void ReturnIfNull_ReturnsTheObjectWithoutLogging_WhenItIsPresent()
	{
		// Arrange.
		ILogger logger = Substitute.For<ILogger>();

		// Act.
		bool isNull = Guard.ReturnIfNull("value", logger, "Test channel", out string result);

		// Assert.
		Assert.IsFalse(isNull);
		Assert.AreEqual("value", result);
		logger.ReceivedCalls().Where(call => call.GetMethodInfo().Name == nameof(ILogger.Log)).ToList().ForEach(_ => Assert.Fail("Nothing should be logged."));
	}

	private static void VerifyLogged(ILogger logger, LogLevel level, int times)
	{
		logger.Received(times).Log(level, Arg.Any<EventId>(), Arg.Is<object>(v => v.ToString()!.Contains("is missing; the action is skipped")), null, Arg.Any<Func<object, Exception?, string>>());
	}
}
