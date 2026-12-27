namespace NLBE_Bot.Tests.Helpers;

using NLBE_Bot.Helpers;

[TestClass]
public class DateTimeExtensionsTests
{
	private static readonly DateTime Utc = new(2025, 12, 31, 22, 30, 0, DateTimeKind.Utc);
	private static readonly DateTime InTestTimeZone = new(2026, 1, 1, 0, 30, 0);

	// A fixed time zone (UTC+2), whatever the time zone of this computer is.
	private readonly FixedTimeProvider _timeProvider = new(DateTimeOffset.UnixEpoch);

	[TestMethod]
	public void ToLocalTime_ConvertsToTheLocalTimeZone_WhenTheTimeIsInUtc()
	{
		// Act.
		DateTime result = Utc.ToLocalTime(_timeProvider);

		// Assert.
		Assert.AreEqual(InTestTimeZone, result);
	}

	[TestMethod]
	public void ToLocalTime_DoesNotConvertTwice_WhenTheTimeIsAlreadyLocal()
	{
		// Arrange.
		DateTime local = Utc.ToLocalTime();

		// Act.
		DateTime result = local.ToLocalTime(TimeProvider.System);

		// Assert.
		Assert.AreEqual(local, result);
	}

	[TestMethod]
	public void ToLocalTime_ConvertsToTheLocalTimeZone_WhenTheTimeHasAnOffset()
	{
		// Arrange. The same moment as Utc.
		DateTimeOffset date = new(2025, 12, 31, 17, 30, 0, TimeSpan.FromHours(-5));

		// Act.
		DateTimeOffset result = date.ToLocalTime(_timeProvider);

		// Assert.
		Assert.AreEqual(InTestTimeZone, result.DateTime);
		Assert.AreEqual(TimeSpan.FromHours(2), result.Offset);
	}
}
