namespace NLBE_Bot.Tests.Logging;

using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NLBE_Bot.Logging;
using System;

[TestClass]
public class AlertThrottleTests
{
	private static readonly DateTimeOffset Start = new(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);

	[TestMethod]
	public void ShouldPost_HoldsBackDuplicate_WithinDuplicateWindow()
	{
		// Arrange.
		AlertThrottle throttle = new(5, TimeSpan.FromMinutes(15));
		Alert alert = CreateAlert("Template A");

		// Act.
		bool first = throttle.ShouldPost(alert, Start);
		bool second = throttle.ShouldPost(alert with
		{
			Message = "other values"
		}, Start.AddMinutes(5));
		bool third = throttle.ShouldPost(alert, Start.AddMinutes(16));

		// Assert.
		Assert.IsTrue(first);
		Assert.IsFalse(second);
		Assert.IsTrue(third);
		Assert.AreEqual(1, throttle.Suppressed);
	}

	[TestMethod]
	public void ShouldPost_HoldsBackAlerts_AboveMaxPerMinute()
	{
		// Arrange.
		AlertThrottle throttle = new(2, TimeSpan.FromMinutes(15));

		// Act.
		bool first = throttle.ShouldPost(CreateAlert("A"), Start);
		bool second = throttle.ShouldPost(CreateAlert("B"), Start.AddSeconds(10));
		bool third = throttle.ShouldPost(CreateAlert("C"), Start.AddSeconds(20));
		bool afterMinute = throttle.ShouldPost(CreateAlert("D"), Start.AddSeconds(61));

		// Assert.
		Assert.IsTrue(first);
		Assert.IsTrue(second);
		Assert.IsFalse(third);
		Assert.IsTrue(afterMinute);
	}

	[TestMethod]
	public void TakeSuppressed_ReturnsCountAndResets()
	{
		// Arrange.
		AlertThrottle throttle = new(1, TimeSpan.FromMinutes(15));
		throttle.ShouldPost(CreateAlert("A"), Start);
		throttle.ShouldPost(CreateAlert("B"), Start);
		throttle.ShouldPost(CreateAlert("C"), Start);

		// Act.
		int suppressed = throttle.TakeSuppressed();

		// Assert.
		Assert.AreEqual(2, suppressed);
		Assert.AreEqual(0, throttle.Suppressed);
	}

	internal static Alert CreateAlert(string template, LogLevel level = LogLevel.Error)
	{
		return new Alert(Start, level, "NLBE_Bot.Services.HallOfFameService", template, template, null, null, null, null);
	}
}
