namespace NLBE_Bot.Tests.Services;

using Microsoft.VisualStudio.TestTools.UnitTesting;
using NLBE_Bot.Models;
using NLBE_Bot.Services;
using System;

[TestClass]
public class DiscordConnectionStateTests
{
	private static readonly DateTimeOffset Start = new(2026, 12, 14, 7, 51, 20, TimeSpan.FromHours(1));

	[TestMethod]
	public void IsConnected_IsFalse_WhenTheBotIsStarting()
	{
		// Arrange.
		DiscordConnectionState state = new();

		// Act & Assert.
		Assert.IsFalse(state.IsConnected);
		Assert.IsFalse(state.HasBeenConnected);
		Assert.IsNull(state.TakeOutage());
	}

	[TestMethod]
	public void SetConnected_DoesNotReportAnOutage_WhenTheBotConnectsForTheFirstTime()
	{
		// Arrange.
		DiscordConnectionState state = new();
		state.SetDisconnected(Start); // A close before the first connection is not an outage.

		// Act.
		state.SetConnected(Start.AddSeconds(5));

		// Assert.
		Assert.IsTrue(state.IsConnected);
		Assert.IsTrue(state.HasBeenConnected);
		Assert.IsNull(state.TakeOutage());
	}

	[TestMethod]
	public void TakeOutage_ReturnsTheOutageOnce_WhenTheConnectionIsBack()
	{
		// Arrange.
		DiscordConnectionState state = new();
		state.SetConnected(Start.AddMinutes(-10));

		// Act.
		state.SetDisconnected(Start);
		state.SetDisconnected(Start.AddSeconds(10)); // A second close does not move the start.
		bool connectedDuringOutage = state.IsConnected;
		state.SetConnected(Start.AddSeconds(30));

		// Assert.
		Assert.IsFalse(connectedDuringOutage);
		Assert.AreEqual(new ConnectionOutage(Start, Start.AddSeconds(30)), state.TakeOutage());
		Assert.IsNull(state.TakeOutage());
	}

	[TestMethod]
	public void TakeOutage_CombinesOutages_WhenSeveralEndedSinceTheLastCall()
	{
		// Arrange.
		DiscordConnectionState state = new();
		state.SetConnected(Start.AddMinutes(-10));

		// Act.
		state.SetDisconnected(Start);
		state.SetConnected(Start.AddSeconds(30));
		state.SetDisconnected(Start.AddMinutes(2));
		state.SetConnected(Start.AddMinutes(3));
		ConnectionOutage? outage = state.TakeOutage();

		// Assert.
		Assert.AreEqual(new ConnectionOutage(Start, Start.AddMinutes(3)), outage);
		Assert.AreEqual(TimeSpan.FromMinutes(3), outage!.Duration);
	}

	[TestMethod]
	public void TakeHiddenClose_ReturnsTheCloseOnce()
	{
		// Arrange.
		DiscordConnectionState state = new();
		GatewayClose close = new(4009, "Session timed out.");

		// Act.
		state.SetHiddenClose(close);

		// Assert.
		Assert.AreEqual(close, state.TakeHiddenClose());
		Assert.IsNull(state.TakeHiddenClose());
	}

	[TestMethod]
	public void TakeCloseRequest_ReturnsTheRequestOnce_WhenTheBotClosesTheConnection()
	{
		// Arrange.
		DiscordConnectionState state = new();
		GatewayCloseRequest request = new(4000, "OP7 acknowledged");

		// Act.
		state.SetCloseRequest(request);

		// Assert.
		Assert.AreEqual(request, state.TakeCloseRequest());
		Assert.IsNull(state.TakeCloseRequest(), "The request must not explain the close of the next connection.");
	}
}
