namespace NLBE_Bot.Tests.Services;

using DSharpPlus.Entities;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Models;
using NSubstitute;

/// <summary>
/// A Hall of Fame channel that remembers what is written to it, so a test can see what remains after changes that overlap.
/// As with Discord, messages that were read before a change keep their old content.
/// </summary>
internal sealed class FakeHallOfFameChannel
{
	/// <summary>
	/// The most characters Discord accepts in the embeds of one message.
	/// </summary>
	public const int MaxMessageLength = 6000;

	private sealed record StoredMessage(ulong Id, ulong AuthorId, bool IsByBot, IDiscordEmbed Embed);

	private readonly Lock _lock = new();
	private readonly List<StoredMessage> _messages = []; // Oldest first.
	private readonly ulong _botUserId;
	private ulong _lastId;
	private int _writesBeforeHold;
	private int _writesBeforeFailure = -1;
	private bool _isFailedWriteApplied;
	private TaskCompletionSource? _reached;
	private TaskCompletionSource? _release;

	public FakeHallOfFameChannel(ulong channelId, ulong botUserId)
	{
		_botUserId = botUserId;
		Channel = Substitute.For<IDiscordChannel>();
		Channel.Id.Returns(channelId);
		Channel.GetMessagesAsync(Arg.Any<int>()).Returns(_ => Read());
		Channel.GetMessageAsync(Arg.Any<ulong>()).Returns(call => Read().Single(message => message.Id == call.Arg<ulong>()));
		Channel.SendMessageAsync(Arg.Any<string>(), Arg.Any<IDiscordEmbed>()).Returns(call => SendAsync(call.Arg<IDiscordEmbed>()));
	}

	public IDiscordChannel Channel
	{
		get;
	}

	/// <summary>
	/// The number of messages that were sent, changed or deleted, also when that failed.
	/// </summary>
	public int Writes
	{
		get; private set;
	}

	/// <summary>
	/// The messages as they are now, newest first.
	/// </summary>
	public IReadOnlyList<IDiscordMessage> Read()
	{
		lock (_lock)
		{
			return [.. _messages.Select(CreateMessage).Reverse()];
		}
	}

	/// <summary>
	/// Adds a message below the others.
	/// </summary>
	public void Add(IDiscordEmbed embed, ulong? authorId = null, bool isByBot = true)
	{
		lock (_lock)
		{
			_messages.Add(new StoredMessage(++_lastId, authorId ?? _botUserId, isByBot, AsStoredByDiscord(embed)));
		}
	}

	/// <summary>
	/// Removes a message, as when a moderator deletes it.
	/// </summary>
	public void Remove(ulong id)
	{
		lock (_lock)
		{
			_messages.RemoveAt(IndexOf(id));
		}
	}

	/// <summary>
	/// The messages that refuse every edit.
	/// </summary>
	public HashSet<ulong> RefusedMessages { get; } = [];

	/// <summary>
	/// Lets one write fail.
	/// </summary>
	/// <param name="writesBefore">The number of writes that go through first.</param>
	/// <param name="isApplied">Whether Discord made the change after all, as when only its answer is lost.</param>
	public void FailWrite(int writesBefore, bool isApplied = false)
	{
		_writesBeforeFailure = writesBefore;
		_isFailedWriteApplied = isApplied;
	}

	/// <summary>
	/// The length of an embed as Discord counts it: title, description, field names and values, footer and author, each trimmed.
	/// </summary>
	public static int GetLength(IDiscordEmbed embed)
	{
		string?[] texts =
		[
			embed.Title, embed.Description, embed.Inner.Footer?.Text, embed.Inner.Author?.Name,
			.. embed.Fields.SelectMany(field => new[] { field.Name, field.Value })
		];
		return texts.Sum(text => text?.Trim().Length ?? 0);
	}

	/// <summary>
	/// Holds a write (a sent, changed or deleted message) until <paramref name="release"/> completes.
	/// </summary>
	/// <param name="writesBefore">The number of writes that go through first.</param>
	/// <returns>A task that completes when the write is held.</returns>
	public Task HoldWrite(TaskCompletionSource release, int writesBefore = 0)
	{
		_writesBeforeHold = writesBefore;
		_release = release;
		_reached = new TaskCompletionSource();
		return _reached.Task;
	}

	private async Task WriteAsync(Action write)
	{
		Task held = Task.CompletedTask;

		lock (_lock)
		{
			if (_release != null && _writesBeforeHold-- == 0)
			{
				held = _release.Task;
				_release = null;
				_reached!.SetResult();
			}
		}

		await held;

		lock (_lock)
		{
			Writes++;
			bool isFailing = _writesBeforeFailure-- == 0;

			if (!isFailing || _isFailedWriteApplied)
			{
				write();
			}

			if (isFailing)
			{
				throw new HttpRequestException("Discord did not answer.");
			}
		}
	}

	private async Task<IDiscordMessage> SendAsync(IDiscordEmbed embed)
	{
		await WriteAsync(() =>
		{
			RefuseWhenTooLong(embed);
			Add(embed);
		});
		return Read()[0];
	}

	private IDiscordMessage CreateMessage(StoredMessage stored)
	{
		IDiscordUser author = Substitute.For<IDiscordUser>();
		author.Id.Returns(stored.AuthorId);
		author.IsBot.Returns(stored.IsByBot);
		IDiscordMessage message = Substitute.For<IDiscordMessage>();
		message.Id.Returns(stored.Id);
		message.Author.Returns(author);
		message.Embeds.Returns([stored.Embed]);
		message.ModifyAsync(Arg.Any<IDiscordEmbed>()).Returns(call => ModifyAsync(stored.Id, call.Arg<IDiscordEmbed>()));
		message.ModifyAsync(Arg.Any<string>(), Arg.Any<IDiscordEmbed>()).Returns(call => ModifyAsync(stored.Id, call.Arg<IDiscordEmbed>()));
		message.DeleteAsync().Returns(_ => WriteAsync(() => _messages.RemoveAt(IndexOf(stored.Id))));
		return message;
	}

	private Task ModifyAsync(ulong id, IDiscordEmbed embed)
	{
		return WriteAsync(() =>
		{
			int index = IndexOf(id);

			// Discord only lets a bot edit its own messages.
			if (RefusedMessages.Contains(id) || _messages[index].AuthorId != _botUserId)
			{
				throw new InvalidOperationException("Bad request: 400");
			}

			RefuseWhenTooLong(embed);
			_messages[index] = _messages[index] with
			{
				Embed = AsStoredByDiscord(embed)
			};
		});
	}

	private static void RefuseWhenTooLong(IDiscordEmbed embed)
	{
		int length = GetLength(embed);

		if (length > MaxMessageLength)
		{
			throw new InvalidOperationException($"Bad request: 400 (the embed has {length} of {MaxMessageLength} characters)");
		}
	}

	private int IndexOf(ulong id)
	{
		int index = _messages.FindIndex(message => message.Id == id);
		return index >= 0 ? index : throw new InvalidOperationException($"Message {id} does not exist (any more).");
	}

	/// <summary>
	/// Discord trims field values, so the trailing line break written by the bot is gone when the message is read back.
	/// </summary>
	private static DiscordEmbedWrapper AsStoredByDiscord(IDiscordEmbed embed)
	{
		DiscordEmbedBuilder builder = new()
		{
			Title = embed.Title,
			Description = embed.Description
		};

		foreach (DiscordEmbedField field in embed.Fields ?? [])
		{
			builder.AddField(field.Name, field.Value.Trim());
		}

		return new DiscordEmbedWrapper(builder.Build());
	}
}
