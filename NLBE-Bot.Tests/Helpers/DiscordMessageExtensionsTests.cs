namespace NLBE_Bot.Tests.Helpers;

using DSharpPlus;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NLBE_Bot.Helpers;
using NLBE_Bot.Interfaces;
using NSubstitute;
using System;
using System.Collections.Generic;
using System.Linq;

[TestClass()]
public class DiscordMessageExtensionsTests
{
	private IDiscordClient? _discordClientMock;
	private DiscordMessageUtils? _utils;

	[TestInitialize]
	public void Setup()
	{
		_discordClientMock = Substitute.For<IDiscordClient>();
		_utils = new DiscordMessageUtils(_discordClientMock);
	}

	[TestMethod]
	public async Task SortReactionsTest()
	{
		// Arrange.
		IDiscordEmoji emoji1Mock = Substitute.For<IDiscordEmoji>();
		IDiscordEmoji emoji2Mock = Substitute.For<IDiscordEmoji>();
		IDiscordUser user1Mock = Substitute.For<IDiscordUser>();
		IDiscordReaction reaction1Mock = Substitute.For<IDiscordReaction>();
		reaction1Mock.Emoji.Returns(emoji1Mock);
		IDiscordUser user2Mock = Substitute.For<IDiscordUser>();
		IDiscordReaction reaction2Mock = Substitute.For<IDiscordReaction>();
		reaction2Mock.Emoji.Returns(emoji2Mock);

		List<IDiscordReaction> reactionsList =
		[
			reaction1Mock,
			reaction2Mock
		];

		IDiscordMessage messageMock = Substitute.For<IDiscordMessage>();
		messageMock.Reactions.Returns(reactionsList);
		messageMock.GetReactionsAsync(emoji1Mock).Returns([user1Mock]);
		messageMock.GetReactionsAsync(emoji2Mock).Returns([user2Mock]);

		// Act.
		Dictionary<IDiscordEmoji, List<IDiscordUser>> result = await _utils!.SortReactions(messageMock);

		// Assert.
		Assert.AreEqual(2, result.Count);
		Assert.IsTrue(result[emoji1Mock].Contains(user1Mock));
		Assert.IsTrue(result[emoji2Mock].Contains(user2Mock));
	}

	[TestMethod]
	public void SortMessagesTest()
	{
		// Arrange.		
		// Example log format: "01-06-2024 12:34:56|rest"
		string content1 = "01-06-2024 12:34:56|something";
		string content2 = "01-06-2024 12:34:56|another";
		string content3 = "02-06-2024 13:00:00|different";
		IDiscordMessage msg1 = Substitute.For<IDiscordMessage>();
		msg1.Content.Returns(content1);
		IDiscordMessage msg2 = Substitute.For<IDiscordMessage>();
		msg2.Content.Returns(content2);
		IDiscordMessage msg3 = Substitute.For<IDiscordMessage>();
		msg3.Content.Returns(content3);

		List<IDiscordMessage> messages = [msg1, msg2, msg3];

		// Act.
		Dictionary<DateTime, List<IDiscordMessage>> result = _utils!.SortMessages(messages);

		// Assert.
		Assert.AreEqual(2, result.Count);
		Assert.IsTrue(result.Values.Any(list => list.Contains(msg1) && list.Contains(msg2)));
		Assert.IsTrue(result.Values.Any(list => list.Contains(msg3)));
	}

	[TestMethod]
	public void GetDiscordEmoji_ShouldReturnEmoji_ForValidUnicodeEmoji()
	{
		// Arrange.
		string emojiUnicode = "😄";

		// Act.
		IDiscordEmoji? result = _utils!.GetDiscordEmoji(emojiUnicode);

		// Assert.
		Assert.IsNotNull(result, "Expected a DiscordEmoji object for a valid name.");
		Assert.AreEqual(emojiUnicode, result.Name, "Emoji unicode should match the requested name.");
	}

	[TestMethod]
	public void GetDiscordEmoji_ShouldReturnNull_ForInvalidName()
	{
		// Arrange.
		string emojiName = "nonexistent_emoji_name";

		// Act.
		IDiscordEmoji? result = _utils!.GetDiscordEmoji(emojiName);

		// Assert.
		Assert.IsNull(result, "Expected null for an invalid emoji name.");
	}

	[TestMethod]
	public void GetDiscordEmoji_ShouldReturnNull_ForNullOrEmptyName()
	{
		// Act & Assert.
		Assert.IsNull(_utils!.GetDiscordEmoji(null!), "Expected null for null input.");
		Assert.IsNull(_utils!.GetDiscordEmoji(string.Empty), "Expected null for empty input.");
	}

	[TestMethod]
	public void GetEmojiAsString_ShouldReturnEmptyString_ForNullEmoji()
	{
		// Act.
		string result = _utils!.GetEmojiAsString(null!);

		// Assert.
		Assert.AreEqual(string.Empty, result, "Expected empty string for null emoji.");
	}

	[TestMethod]
	public void GetDiscordEmoji_ShouldReturnEmoji_ForValidName_WhenClientIsAvailable()
	{
		// Arrange.
		using DiscordClient realClient = CreateNeverConnectedClient();
		_discordClientMock!.Inner.Returns(realClient);

		// Act.
		IDiscordEmoji? result = _utils!.GetDiscordEmoji(":hourglass_flowing_sand:");

		// Assert.
		Assert.IsNotNull(result);
		Assert.AreEqual("⏳", result.Name);
	}

	[TestMethod]
	public void GetEmojiAsString_ShouldReturnString_ForValidEmoji()
	{
		// Arrange.
		using DiscordClient realClient = CreateNeverConnectedClient();
		_discordClientMock!.Inner.Returns(realClient);
		IDiscordEmoji? emoji = _utils!.GetDiscordEmoji(":hourglass_flowing_sand:");

		// Act.
		string result = _utils!.GetEmojiAsString(emoji!.ToString());

		// Assert.
		Assert.IsFalse(string.IsNullOrEmpty(result), "Expected a non-empty string for a valid emoji.");
		StringAssert.Contains(result, ":hourglass_flowing_sand:", "Expected the emoji string to contain the emoji name.");
	}

	[TestMethod]
	public void GetEmojiAsString_ShouldRoundTrip_WithGetDiscordEmoji()
	{
		// Arrange.
		using DiscordClient realClient = CreateNeverConnectedClient();
		_discordClientMock!.Inner.Returns(realClient);
		string emojiName = ":hourglass_flowing_sand:";
		IDiscordEmoji? emoji = _utils!.GetDiscordEmoji(emojiName);

		// Act.
		string emojiString = _utils!.GetEmojiAsString(emoji!.ToString());

		// Assert.
		Assert.AreEqual(emojiName, emojiString, "Round-trip conversion should preserve emoji string.");
	}

	[TestMethod]
	public void GetEmojiAsString_ShouldReturnInput_WhenAlreadyADiscordName()
	{
		// Arrange.
		using DiscordClient realClient = CreateNeverConnectedClient();
		_discordClientMock!.Inner.Returns(realClient);

		// Act.
		string result = _utils!.GetEmojiAsString(":hourglass_flowing_sand:");

		// Assert.
		Assert.AreEqual(":hourglass_flowing_sand:", result);
	}

	/// <summary>
	/// Emoji name lookups need a <see cref="DiscordClient"/> instance, but never a connection: the name map is static.
	/// </summary>
	private static DiscordClient CreateNeverConnectedClient()
	{
		return new(new DiscordConfiguration { Token = "dummy", TokenType = TokenType.Bot });
	}
}
