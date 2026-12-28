namespace NLBE_Bot.Tests.Models;

using DSharpPlus.Entities;
using DSharpPlus.Exceptions;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Models;
using System;
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;

[TestClass]
public class DiscordGuildWrapperTests
{
	private const ulong UserId = 123UL;

	[TestMethod]
	public async Task GetMemberOrNullAsync_ReturnsTheMember_WhenTheUserIsAMember()
	{
		// Arrange.
		// DSharpPlus entities have no public constructor.
		DiscordMember member = (DiscordMember) RuntimeHelpers.GetUninitializedObject(typeof(DiscordMember));
		ulong requestedId = 0;

		// Act.
		IDiscordMember? result = await DiscordGuildWrapper.GetMemberOrNullAsync(id =>
		{
			requestedId = id;
			return Task.FromResult(member);
		}, UserId);

		// Assert.
		Assert.IsNotNull(result);
		Assert.AreEqual(UserId, requestedId);
	}

	[TestMethod]
	public async Task GetMemberOrNullAsync_ReturnsNull_WhenDSharpPlusReturnsNoMember()
	{
		// Act.
		IDiscordMember? result = await DiscordGuildWrapper.GetMemberOrNullAsync(_ => Task.FromResult<DiscordMember>(null!), UserId);

		// Assert.
		Assert.IsNull(result);
	}

	[TestMethod]
	public async Task GetMemberOrNullAsync_ReturnsNull_WhenTheUserIsNotAMember()
	{
		// Arrange.
		// DSharpPlus throws NotFoundException (404) for a user who is not in the server; it has no public constructor.
		NotFoundException notFound = (NotFoundException) RuntimeHelpers.GetUninitializedObject(typeof(NotFoundException));

		// Act.
		IDiscordMember? result = await DiscordGuildWrapper.GetMemberOrNullAsync(_ => Task.FromException<DiscordMember>(notFound), UserId);

		// Assert.
		Assert.IsNull(result);
	}

	[TestMethod]
	public async Task GetMemberOrNullAsync_Throws_WhenDiscordFailsOtherwise()
	{
		// Arrange.
		InvalidOperationException failure = new("Discord is down");

		// Act.
		InvalidOperationException thrown = await Assert.ThrowsExactlyAsync<InvalidOperationException>(
			() => DiscordGuildWrapper.GetMemberOrNullAsync(_ => Task.FromException<DiscordMember>(failure), UserId));

		// Assert.
		Assert.AreSame(failure, thrown);
	}

	[TestMethod]
	public async Task GetMemberAsync_AsksTheGuildForTheMember()
	{
		// Arrange.
		// DSharpPlus entities have no public constructor; a member in its cache needs no call to Discord.
		DiscordGuild guild = (DiscordGuild) RuntimeHelpers.GetUninitializedObject(typeof(DiscordGuild));
		DiscordMember member = (DiscordMember) RuntimeHelpers.GetUninitializedObject(typeof(DiscordMember));
		CachedMembers(guild) = new ConcurrentDictionary<ulong, DiscordMember>
		{
			[UserId] = member
		};
		DiscordGuildWrapper wrapper = new(guild);

		// Act.
		IDiscordMember? result = await wrapper.GetMemberAsync(UserId);

		// Assert.
		Assert.IsNotNull(result);
	}

	[UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_members")]
	private static extern ref ConcurrentDictionary<ulong, DiscordMember> CachedMembers(DiscordGuild guild);
}
