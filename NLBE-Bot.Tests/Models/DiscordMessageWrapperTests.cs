namespace NLBE_Bot.Tests.Models;

using DSharpPlus.Entities;
using DSharpPlus.Exceptions;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Models;
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;

[TestClass]
public class DiscordMessageWrapperTests
{
	[TestMethod]
	[DataRow(0, 1)]
	[DataRow(99, 1)]
	[DataRow(100, 2)]
	[DataRow(250, 3)]
	public async Task GetAllReactionsAsync_ReturnsEveryone_WhenDiscordSendsThemInParts(int userCount, int expectedRequests)
	{
		// Arrange.
		int requests = 0;

		// Act.
		IReadOnlyList<DiscordUser> users = await DiscordMessageWrapper.GetAllReactionsAsync(_ =>
		{
			int remaining = Math.Min(DiscordMessageWrapper.MaxReactionsPerRequest, userCount - (requests * DiscordMessageWrapper.MaxReactionsPerRequest));
			requests++;
			DiscordUser[] page = new DiscordUser[remaining];
			Array.Fill(page, (DiscordUser) RuntimeHelpers.GetUninitializedObject(typeof(DiscordUser))); // DSharpPlus entities have no public constructor.
			return Task.FromResult<IReadOnlyList<DiscordUser>>(page);
		});

		// Assert.
		Assert.HasCount(userCount, users);
		Assert.AreEqual(expectedRequests, requests);
	}

	[TestMethod]
	public async Task GetMessageOrNullAsync_ReturnsTheMessage_WhenItExists()
	{
		// Arrange.
		DiscordMessage message = (DiscordMessage) RuntimeHelpers.GetUninitializedObject(typeof(DiscordMessage));

		// Act.
		IDiscordMessage? result = await DiscordChannelWrapper.GetMessageOrNullAsync(_ => Task.FromResult(message), 1);

		// Assert.
		Assert.AreSame(message, result?.Inner);
	}

	[TestMethod]
	public async Task GetMessageOrNullAsync_ReturnsNull_WhenItIsDeleted()
	{
		// Arrange.
		NotFoundException notFound = (NotFoundException) RuntimeHelpers.GetUninitializedObject(typeof(NotFoundException));

		// Act.
		IDiscordMessage? result = await DiscordChannelWrapper.GetMessageOrNullAsync(_ => Task.FromException<DiscordMessage>(notFound), 1);

		// Assert.
		Assert.IsNull(result);
	}
}
