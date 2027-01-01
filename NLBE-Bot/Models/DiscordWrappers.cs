namespace NLBE_Bot.Models;

using DSharpPlus;
using DSharpPlus.AsyncEvents;
using DSharpPlus.CommandsNext;
using DSharpPlus.CommandsNext.Attributes;
using DSharpPlus.Entities;
using DSharpPlus.EventArgs;
using DSharpPlus.Exceptions;
using DSharpPlus.Interactivity;
using DSharpPlus.Interactivity.Extensions;
using DSharpPlus.Net.Models;
using NLBE_Bot.Interfaces;
using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Threading.Tasks;

internal class DiscordClientWrapper(DiscordClient discordClient) : IDiscordClient
{
	private readonly DiscordClient _discordClient = discordClient ?? throw new ArgumentNullException(nameof(discordClient));

	public DiscordClient Inner => _discordClient;
	public IReadOnlyDictionary<ulong, IDiscordGuild> Guilds => _discordClient.Guilds.ToDictionary(
		kvp => kvp.Key,
		kvp => (IDiscordGuild) new DiscordGuildWrapper(kvp.Value)
	);
	public IDiscordUser CurrentUser => new DiscordUserWrapper(_discordClient.CurrentUser);

	public Task ConnectAsync(DiscordActivity activity, UserStatus status)
	{
		return _discordClient.ConnectAsync(activity, status);
	}

	public Task DisconnectAsync()
	{
		return _discordClient.DisconnectAsync();
	}

	public Task ReconnectAsync(bool startNewSession)
	{
		return _discordClient.ReconnectAsync(startNewSession);
	}

	public ICommandsNextExtension UseCommandsNext(CommandsNextConfiguration config)
	{
		return new CommandsNextExtensionWrapper(_discordClient.UseCommandsNext(config));
	}
	public ICommandsNextExtension GetCommandsNext()
	{
		return new CommandsNextExtensionWrapper(_discordClient.GetCommandsNext());
	}
	public async Task<IDiscordUser> GetUserAsync(ulong userId)
	{
		return new DiscordUserWrapper(await _discordClient.GetUserAsync(userId));
	}
	public async Task<IDiscordGuild> GetGuildAsync(ulong guildId)
	{
		return new DiscordGuildWrapper(await _discordClient.GetGuildAsync(guildId));
	}
	public IDiscordInteractivityExtension GetInteractivity()
	{
		return new DiscordInteractivityExtensionWrapper(_discordClient.GetInteractivity());
	}
	public async Task<IDiscordMessage> SendMessageAsync(IDiscordChannel channel, string content, IDiscordEmbed? embed = null)
	{
		return new DiscordMessageWrapper(await _discordClient.SendMessageAsync(channel.Inner, content, embed?.Inner));
	}

	public event AsyncEventHandler<DiscordClient, ReadyEventArgs> Ready
	{
		add => _discordClient.Ready += value; remove => _discordClient.Ready -= value;
	}
	public event AsyncEventHandler<DiscordClient, HeartbeatEventArgs> Heartbeated
	{
		add => _discordClient.Heartbeated += value; remove => _discordClient.Heartbeated -= value;
	}
	public event AsyncEventHandler<DiscordClient, MessageCreateEventArgs> MessageCreated
	{
		add => _discordClient.MessageCreated += value; remove => _discordClient.MessageCreated -= value;
	}
	public event AsyncEventHandler<DiscordClient, MessageDeleteEventArgs> MessageDeleted
	{
		add => _discordClient.MessageDeleted += value; remove => _discordClient.MessageDeleted -= value;
	}
	public event AsyncEventHandler<DiscordClient, MessageReactionAddEventArgs> MessageReactionAdded
	{
		add => _discordClient.MessageReactionAdded += value; remove => _discordClient.MessageReactionAdded -= value;
	}
	public event AsyncEventHandler<DiscordClient, MessageReactionRemoveEventArgs> MessageReactionRemoved
	{
		add => _discordClient.MessageReactionRemoved += value; remove => _discordClient.MessageReactionRemoved -= value;
	}
	public event AsyncEventHandler<DiscordClient, GuildMemberAddEventArgs> GuildMemberAdded
	{
		add => _discordClient.GuildMemberAdded += value; remove => _discordClient.GuildMemberAdded -= value;
	}
	public event AsyncEventHandler<DiscordClient, GuildMemberUpdateEventArgs> GuildMemberUpdated
	{
		add => _discordClient.GuildMemberUpdated += value; remove => _discordClient.GuildMemberUpdated -= value;
	}
	public event AsyncEventHandler<DiscordClient, GuildMemberRemoveEventArgs> GuildMemberRemoved
	{
		add => _discordClient.GuildMemberRemoved += value; remove => _discordClient.GuildMemberRemoved -= value;
	}
	public event AsyncEventHandler<DiscordClient, PresenceUpdateEventArgs> PresenceUpdated
	{
		add => _discordClient.PresenceUpdated += value; remove => _discordClient.PresenceUpdated -= value;
	}
	public event AsyncEventHandler<DiscordClient, ClientErrorEventArgs> ClientErrored
	{
		add => _discordClient.ClientErrored += value; remove => _discordClient.ClientErrored -= value;
	}
	public event AsyncEventHandler<DiscordClient, SocketCloseEventArgs> SocketClosed
	{
		add => _discordClient.SocketClosed += value; remove => _discordClient.SocketClosed -= value;
	}
	public event AsyncEventHandler<DiscordClient, SocketErrorEventArgs> SocketErrored
	{
		add => _discordClient.SocketErrored += value; remove => _discordClient.SocketErrored -= value;
	}
	public event AsyncEventHandler<DiscordClient, SocketEventArgs> SocketOpened
	{
		add => _discordClient.SocketOpened += value; remove => _discordClient.SocketOpened -= value;
	}
	public event AsyncEventHandler<DiscordClient, ReadyEventArgs> Resumed
	{
		add => _discordClient.Resumed += value; remove => _discordClient.Resumed -= value;
	}
	public event AsyncEventHandler<DiscordClient, ZombiedEventArgs> Zombied
	{
		add => _discordClient.Zombied += value; remove => _discordClient.Zombied -= value;
	}
	public event AsyncEventHandler<DiscordClient, GuildCreateEventArgs> GuildAvailable
	{
		add => _discordClient.GuildAvailable += value; remove => _discordClient.GuildAvailable -= value;
	}
	public event AsyncEventHandler<DiscordClient, GuildDeleteEventArgs> GuildUnavailable
	{
		add => _discordClient.GuildUnavailable += value; remove => _discordClient.GuildUnavailable -= value;
	}
	public event AsyncEventHandler<DiscordClient, GuildDownloadCompletedEventArgs> GuildDownloadCompleted
	{
		add => _discordClient.GuildDownloadCompleted += value; remove => _discordClient.GuildDownloadCompleted -= value;
	}
}

internal class DiscordInteractivityExtensionWrapper(InteractivityExtension interactivity) : IDiscordInteractivityExtension
{
	private readonly InteractivityExtension _interactivity = interactivity ?? throw new ArgumentNullException(nameof(interactivity));

	public InteractivityExtension Inner => _interactivity;

	public async Task<IDiscordInteractivityResult<IDiscordMessage>> WaitForMessageAsync(Func<IDiscordMessage, bool> value)
	{
		InteractivityResult<DiscordMessage> result = await _interactivity.WaitForMessageAsync(
			msg => value(new DiscordMessageWrapper(msg))
		);

		return new DiscordInteractivityResultWrapper<IDiscordMessage>(result);
	}
}

internal class DiscordInteractivityResultWrapper<T>(InteractivityResult<DiscordMessage> result) : IDiscordInteractivityResult<T>
{
	private readonly InteractivityResult<DiscordMessage> _interactivityResult = result.Equals(default)
																	? throw new ArgumentException("Result is default", nameof(result))
																	: result;

	public bool TimedOut => _interactivityResult.TimedOut;

	public T Result => (T) (IDiscordMessage) new DiscordMessageWrapper(_interactivityResult.Result);
}

internal class CommandsNextExtensionWrapper(CommandsNextExtension command) : ICommandsNextExtension
{
	private readonly CommandsNextExtension _command = command ?? throw new ArgumentNullException(nameof(command));

	public void RegisterCommands<T>() where T : BaseCommandModule
	{
		_command.RegisterCommands<T>();
	}

	public IReadOnlyDictionary<string, IDiscordCommand> RegisteredCommands =>
		_command.RegisteredCommands.ToDictionary(
			kvp => kvp.Key,
			kvp => (IDiscordCommand) new DiscordCommandWrapper(kvp.Value)
		);

	public Command? FindCommand(string commandName, out string? rawArguments)
	{
		return _command.FindCommand(commandName, out rawArguments);
	}

	public CommandContext CreateContext(IDiscordMessage message, string prefix, Command command, string args)
	{
		return _command.CreateContext(message.Inner, prefix, command, args);
	}

	public Task ExecuteCommandAsync(CommandContext ctx)
	{
		return _command.ExecuteCommandAsync(ctx);
	}

	public event AsyncEventHandler<CommandsNextExtension, CommandExecutionEventArgs> CommandExecuted
	{
		add => _command.CommandExecuted += value; remove => _command.CommandExecuted -= value;
	}
	public event AsyncEventHandler<CommandsNextExtension, CommandErrorEventArgs> CommandErrored
	{
		add => _command.CommandErrored += value; remove => _command.CommandErrored -= value;
	}
}

internal class DiscordMessageWrapper(DiscordMessage message) : IDiscordMessage
{
	/// <summary>The most users Discord returns in one request for a reaction.</summary>
	internal const int MaxReactionsPerRequest = 100;

	private readonly DiscordMessage _message = message ?? throw new ArgumentNullException(nameof(message));

	public DiscordMessage Inner => _message;

	public string Content => _message.Content;

	public ulong Id => _message.Id;

	public bool Pinned => _message.Pinned;

	public IDiscordUser Author => new DiscordUserWrapper(_message.Author);

	public DateTimeOffset Timestamp => _message.Timestamp;

	public IReadOnlyList<IDiscordAttachment> Attachments =>
		_message.Attachments.Select(r => (IDiscordAttachment) new DiscordAttachmentWrapper(r)).ToList().AsReadOnly();

	public IReadOnlyList<IDiscordReaction> Reactions =>
		_message.Reactions.Select(r => (IDiscordReaction) new DiscordReactionWrapper(r)).ToList().AsReadOnly();

	public DateTimeOffset CreationTimestamp => _message.CreationTimestamp;

	public IReadOnlyList<IDiscordEmbed> Embeds =>
		_message.Embeds.Select(e => (IDiscordEmbed) new DiscordEmbedWrapper(e)).ToList().AsReadOnly();

	public IDiscordChannel Channel => new DiscordChannelWrapper(_message.Channel);

	public async Task<IReadOnlyList<IDiscordUser>> GetReactionsAsync(IDiscordEmoji emoji)
	{
		IReadOnlyList<DiscordUser> users = await GetAllReactionsAsync(after => _message.GetReactionsAsync(((DiscordEmojiWrapper) emoji).Inner, MaxReactionsPerRequest, after));
		return [.. users.Select(u => (IDiscordUser) new DiscordUserWrapper(u))];
	}

	/// <summary>
	/// Gets everyone who reacted: Discord gives at most <see cref="MaxReactionsPerRequest"/> users at a time, ordered by ID.
	/// </summary>
	internal static async Task<IReadOnlyList<DiscordUser>> GetAllReactionsAsync(Func<ulong?, Task<IReadOnlyList<DiscordUser>>> getUsersAfter)
	{
		List<DiscordUser> users = [];
		IReadOnlyList<DiscordUser> page;

		do
		{
			page = await getUsersAfter(users.Count == 0 ? null : users[^1].Id);
			users.AddRange(page);
		}
		while (page.Count == MaxReactionsPerRequest);

		return users;
	}

	public Task DeleteReactionAsync(IDiscordEmoji emoji, IDiscordUser user)
	{
		return _message.DeleteReactionAsync(emoji.Inner, user.Inner);
	}

	public Task CreateReactionAsync(IDiscordEmoji emoji)
	{
		return _message.CreateReactionAsync(emoji.Inner);
	}

	public Task ModifyAsync(IDiscordEmbed discordEmbed)
	{
		return _message.ModifyAsync(discordEmbed.Inner);
	}

	public Task ModifyAsync(string value, IDiscordEmbed embed)
	{
		return _message.ModifyAsync(value, embed.Inner);
	}

	public async Task<IDiscordMessage> RespondAsync(IDiscordEmbed embed)
	{
		return new DiscordMessageWrapper(await _message.RespondAsync(embed.Inner));
	}

	public async Task<IDiscordMessage> RespondAsync(string content, IDiscordEmbed embed)
	{
		return new DiscordMessageWrapper(await _message.RespondAsync(content, embed.Inner));
	}

	public Task DeleteAsync()
	{
		return _message.DeleteAsync();
	}

	public Task DeleteReactionsEmojiAsync(IDiscordEmoji emoji)
	{
		return _message.DeleteReactionsEmojiAsync(emoji.Inner);
	}
}

internal class DiscordAttachmentWrapper(DiscordAttachment attachment) : IDiscordAttachment
{
	private readonly DiscordAttachment _attachment = attachment ?? throw new ArgumentNullException(nameof(attachment));

	public ulong Id => _attachment.Id;

	public string Url => _attachment.Url;

	public string FileName => _attachment.FileName;

	public DiscordAttachment Inner => _attachment;

	public int FileSize => _attachment.FileSize;
}

internal class DiscordReactionWrapper(DiscordReaction reaction) : IDiscordReaction
{
	private readonly DiscordReaction _reaction = reaction ?? throw new ArgumentNullException(nameof(reaction));

	public IDiscordEmoji Emoji => new DiscordEmojiWrapper(_reaction.Emoji);

	public DiscordReaction Inner
	{
		get;
	} = reaction;
}

internal class DiscordEmojiWrapper(DiscordEmoji emoji) : IDiscordEmoji
{
	private readonly DiscordEmoji _emoji = emoji ?? throw new ArgumentNullException(nameof(emoji));

	public DiscordEmoji Inner => _emoji;

	public string Name => _emoji.Name;

	public string GetDiscordName()
	{
		return Inner.GetDiscordName();
	}

	public override string ToString()
	{
		return Inner.ToString();
	}
}

internal class DiscordUserWrapper(DiscordUser user) : IDiscordUser
{
	private readonly DiscordUser _user = user ?? throw new ArgumentNullException(nameof(user));

	public DiscordUser Inner => _user;
	public ulong Id => _user.Id;
	public bool IsBot => _user.IsBot;
	public string Mention => _user.Mention;
	public string Discriminator => _user.Discriminator;
	public string Username => _user.Username;
	public string AvatarUrl => _user.AvatarUrl;
	public DateTimeOffset CreationTimestamp => _user.CreationTimestamp;
	public UserFlags? Flags => _user.Flags;
	public DiscordPresence? Presence => _user.Presence;
}

internal class DiscordChannelWrapper(DiscordChannel channel) : IDiscordChannel
{
	private readonly DiscordChannel _channel = channel ?? throw new ArgumentNullException(nameof(channel));

	public string Mention => _channel.Mention;

	public async Task<IReadOnlyList<IDiscordMessage>> GetMessagesAsync(int limit = 100)
	{
		IReadOnlyList<DiscordMessage> rawMessages = await _channel.GetMessagesAsync(limit);
		return [.. rawMessages.Select(m => (IDiscordMessage) new DiscordMessageWrapper(m))];
	}

	public async Task<IReadOnlyList<IDiscordMessage>> GetMessagesBeforeAsync(ulong before, int limit = 100)
	{
		IReadOnlyList<DiscordMessage> rawMessages = await _channel.GetMessagesBeforeAsync(before, limit);
		return [.. rawMessages.Select(m => (IDiscordMessage) new DiscordMessageWrapper(m))];
	}

	public async Task<IDiscordInteractivityResult<IDiscordMessage>> GetNextMessageAsync(IDiscordUser user, TimeSpan timeoutOverride)
	{
		InteractivityResult<DiscordMessage> result = await _channel.GetNextMessageAsync(user.Inner, timeoutOverride);
		return new DiscordInteractivityResultWrapper<IDiscordMessage>(result);
	}

	public Task DeleteMessageAsync(IDiscordMessage message)
	{
		return _channel.DeleteMessageAsync(message.Inner);
	}

	public async Task<IDiscordMessage> GetMessageAsync(ulong id)
	{
		return new DiscordMessageWrapper(await _channel.GetMessageAsync(id));
	}

	public Task<IDiscordMessage?> GetMessageFromDiscordAsync(ulong id)
	{
		return GetMessageOrNullAsync(messageId => _channel.GetMessageAsync(messageId, skipCache: true), id);
	}

	/// <summary>
	/// Gets a message, or null when it does not exist: DSharpPlus throws <see cref="NotFoundException"/> (404) for that.
	/// </summary>
	internal static async Task<IDiscordMessage?> GetMessageOrNullAsync(Func<ulong, Task<DiscordMessage>> getMessage, ulong id)
	{
		try
		{
			return new DiscordMessageWrapper(await getMessage(id));
		}
		catch (NotFoundException)
		{
			return null;
		}
	}

	public async Task<IDiscordMessage> SendMessageAsync(string content)
	{
		return new DiscordMessageWrapper(await _channel.SendMessageAsync(content));
	}

	public async Task<IDiscordMessage> SendMessageAsync(IDiscordEmbed embed)
	{
		return new DiscordMessageWrapper(await _channel.SendMessageAsync(embed.Inner));
	}

	public async Task<IDiscordMessage> SendMessageAsync(string content, IDiscordEmbed embed)
	{
		return new DiscordMessageWrapper(await _channel.SendMessageAsync(content, embed.Inner));
	}
	public ulong Id => _channel.Id;

	public string Name => _channel.Name;

	public IDiscordGuild Guild => new DiscordGuildWrapper(_channel.Guild);

	public DiscordChannel Inner => _channel;

	public bool IsPrivate => _channel.IsPrivate;

	public Permissions PermissionsFor(IDiscordMember member)
	{
		return _channel.PermissionsFor(member.Inner);
	}
}

internal class DiscordCommandWrapper(Command command) : IDiscordCommand
{
	private readonly Command _command = command ?? throw new ArgumentNullException(nameof(command));

	public string Name => _command.Name;

	public IReadOnlyList<CommandOverload> Overloads => _command.Overloads;

	public IReadOnlyList<string> Aliases => _command.Aliases;

	public string? Description => _command.Description;

	public IReadOnlyList<CheckBaseAttribute> ExecutionChecks => _command.ExecutionChecks;
}

internal class CommandContextWrapper(CommandContext context) : IDiscordCommandContext
{
	private readonly CommandContext _context = context ?? throw new ArgumentNullException(nameof(context));

	public ulong GuildId => _context.Guild.Id;

	public IDiscordMember? Member => _context.Member != null ? new DiscordMemberWrapper(_context.Member) : null;

	public IDiscordCommand? Command => _context.Command != null ? new DiscordCommandWrapper(_context.Command) : null;

	public IDiscordChannel Channel => new DiscordChannelWrapper(_context.Channel);

	public IDiscordMessage Message => new DiscordMessageWrapper(_context.Message);

	public IDiscordGuild Guild => new DiscordGuildWrapper(_context.Guild);

	public IDiscordClient Client => new DiscordClientWrapper(_context.Client);

	public IDiscordUser User => new DiscordUserWrapper(_context.User);

	public ICommandsNextExtension CommandsNext => new CommandsNextExtensionWrapper(_context.CommandsNext);

	public Task DeleteInProgressReactionAsync(IDiscordEmoji emoji)
	{
		return _context.Message.DeleteReactionsEmojiAsync(emoji.Inner);
	}

	public Task AddErrorReactionAsync(IDiscordEmoji emoji)
	{
		return _context.Message.CreateReactionAsync(emoji.Inner);
	}
}

internal class DiscordGuildWrapper(DiscordGuild guild) : IDiscordGuild
{
	private readonly DiscordGuild _guild = guild ?? throw new ArgumentNullException(nameof(guild));

	public ulong Id => _guild.Id;
	public string Name => _guild.Name;

	public DiscordGuild Inner => _guild;

	public IReadOnlyDictionary<ulong, IDiscordChannel> Channels =>
		_guild.Channels.ToDictionary(
			kvp => kvp.Key,
			kvp => (IDiscordChannel) new DiscordChannelWrapper(kvp.Value)
		);

	public IReadOnlyDictionary<ulong, IDiscordRole> Roles =>
		_guild.Roles.ToDictionary(
			kvp => kvp.Key,
			kvp => (IDiscordRole) new DiscordRoleWrapper(kvp.Value)
		);

	public async Task<IReadOnlyCollection<IDiscordMember>> GetAllMembersAsync()
	{
		IReadOnlyCollection<DiscordMember> members = await _guild.GetAllMembersAsync();
		return [.. members.Select(m => (IDiscordMember) new DiscordMemberWrapper(m))];
	}

	public Task<IDiscordMember?> GetMemberAsync(ulong userId)
	{
		return GetMemberOrNullAsync(id => _guild.GetMemberAsync(id), userId);
	}

	public Task<IDiscordMember?> GetMemberFromDiscordAsync(ulong userId)
	{
		return GetMemberOrNullAsync(id => _guild.GetMemberAsync(id, updateCache: true), userId);
	}

	/// <summary>
	/// Gets a member, or null when the user is not a member of the server: DSharpPlus throws <see cref="NotFoundException"/> (404)
	/// for that, while the callers of <see cref="IDiscordGuild.GetMemberAsync"/> check for null.
	/// </summary>
	internal static async Task<IDiscordMember?> GetMemberOrNullAsync(Func<ulong, Task<DiscordMember>> getMember, ulong userId)
	{
		try
		{
			DiscordMember? member = await getMember(userId);
			return member != null ? new DiscordMemberWrapper(member) : null;
		}
		catch (NotFoundException)
		{
			return null;
		}
	}

	public IDiscordMember? CurrentMember => _guild.CurrentMember != null ? new DiscordMemberWrapper(_guild.CurrentMember) : null;

	public Task LeaveAsync()
	{
		return _guild.LeaveAsync();
	}

	public IDiscordRole? GetRole(ulong roleId)
	{
		return _guild.Roles.TryGetValue(roleId, out DiscordRole? role) ? new DiscordRoleWrapper(role) : null;
	}

	public IDiscordChannel? GetChannel(ulong id)
	{
		DiscordChannel channel = _guild.GetChannel(id);
		return channel != null ? new DiscordChannelWrapper(channel) : null;
	}
}

internal class DiscordRoleWrapper(DiscordRole role) : IDiscordRole
{
	private readonly DiscordRole _role = role ?? throw new ArgumentNullException(nameof(role));

	public ulong Id => _role.Id;
	public string Name => _role.Name;
	public string Mention => _role.Mention;
	public int Position => _role.Position;
	public DiscordRole Inner => _role;
}

internal class DiscordMemberWrapper(DiscordMember member) : IDiscordMember
{
	private readonly DiscordMember _member = member ?? throw new ArgumentNullException(nameof(member));

	public ulong Id => _member.Id;
	public string DisplayName => _member.DisplayName;
	public string Username => _member.Username;
	public string Discriminator => _member.Discriminator;
	public string Mention => _member.Mention;
	public IEnumerable<IDiscordRole> Roles => _member.Roles.Select(r => new DiscordRoleWrapper(r));
	public DiscordMember Inner => _member;

	public bool IsBot => _member.IsBot;

	public IDiscordGuild Guild => new DiscordGuildWrapper(_member.Guild);

	public string AvatarUrl => _member.AvatarUrl;

	public DiscordPresence Presence => _member.Presence;

	public DateTimeOffset JoinedAt => _member.JoinedAt;

	public DateTimeOffset CreationTimestamp => _member.CreationTimestamp;

	public bool IsOnline => _member.Presence is { Status: not UserStatus.Offline };

	public bool? Verified => _member.Verified;

	public int Hierarchy => _member.Hierarchy;

	public Permissions Permissions => _member.Permissions;

	public Task GrantRoleAsync(IDiscordRole role)
	{
		return _member.GrantRoleAsync(role.Inner);
	}

	public Task RevokeRoleAsync(IDiscordRole role)
	{
		return _member.RevokeRoleAsync(role.Inner);
	}

	public async Task<IDiscordMessage> SendMessageAsync(string message)
	{
		return new DiscordMessageWrapper(await _member.SendMessageAsync(message));
	}
	public Task ModifyAsync(Action<MemberEditModel> action)
	{
		return _member.ModifyAsync(action);
	}
	public Task RemoveAsync(string reason)
	{
		return _member.RemoveAsync(reason);
	}

	public async Task<IDiscordChannel> CreateDmChannelAsync()
	{
		return new DiscordChannelWrapper(await _member.CreateDmChannelAsync());
	}
}

internal class DiscordEmbedWrapper(DiscordEmbed embed) : IDiscordEmbed
{
	private readonly DiscordEmbed _embed = embed ?? throw new ArgumentNullException(nameof(embed));

	public DiscordEmbed Inner => _embed;

	public string Title => _embed.Title;

	public string Description => _embed.Description;

	public DiscordEmbedFooter Footer => _embed.Footer;

	public DiscordEmbedImage Image => _embed.Image;

	// DSharpPlus has no list, instead of an empty one, when Discord sends an embed without fields.
	public IReadOnlyList<DiscordEmbedField> Fields => _embed.Fields ?? [];

	public DiscordEmbedThumbnail Thumbnail => _embed.Thumbnail;
}
