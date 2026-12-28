namespace NLBE_Bot.Tests.Models;

using NLBE_Bot.Models;

[TestClass]
public class WeeklyEventWinnerTests
{
	[TestMethod]
	public void LastEventDate_KeepsTheValue_WhenUtc()
	{
		// Arrange.
		DateTime value = new(2024, 5, 6, 14, 0, 0, DateTimeKind.Utc);

		// Act.
		WeeklyEventWinner winner = new()
		{
			LastEventDate = value
		};

		// Assert.
		Assert.AreEqual(value, winner.LastEventDate);
		Assert.AreEqual(DateTimeKind.Utc, winner.LastEventDate.Kind);
	}

	[TestMethod]
	public void LastEventDate_ConvertsFromLocalTime_WhenKindIsUnspecified()
	{
		// Arrange.
		DateTime saved = new(2024, 5, 6, 14, 0, 0, DateTimeKind.Unspecified);

		// Act.
		WeeklyEventWinner winner = new()
		{
			LastEventDate = saved
		};

		// Assert.
		Assert.AreEqual(DateTimeKind.Utc, winner.LastEventDate.Kind);
		Assert.AreEqual(new DateTime(2024, 5, 6, 14, 0, 0, DateTimeKind.Local).ToUniversalTime(), winner.LastEventDate);
	}

	[TestMethod]
	public void LastEventDate_ConvertsToUtc_WhenLocal()
	{
		// Arrange.
		DateTime local = new(2024, 5, 6, 14, 0, 0, DateTimeKind.Local);

		// Act.
		WeeklyEventWinner winner = new()
		{
			LastEventDate = local
		};

		// Assert.
		Assert.AreEqual(DateTimeKind.Utc, winner.LastEventDate.Kind);
		Assert.AreEqual(local.ToUniversalTime(), winner.LastEventDate);
	}
}
