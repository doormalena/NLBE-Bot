namespace NLBE_Bot.Interfaces;

using DSharpPlus;
using DSharpPlus.AsyncEvents;
using DSharpPlus.CommandsNext;
using DSharpPlus.CommandsNext.Attributes;
using DSharpPlus.Entities;
using DSharpPlus.EventArgs;
using DSharpPlus.Net.Models;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

internal interface IDiscordClient
{
	public DiscordClient Inner
	{
		get;
	}
	public IReadOnlyDictionary<ulong, IDiscordGuild> Guilds
	{
		get;
	}
	public IDiscordUser CurrentUser
	{
		get;
	}
	public Task ConnectAsync(DiscordActivity activity, UserStatus status);
	public ICommandsNextExtension UseCommandsNext(CommandsNextConfiguration config);
	public ICommandsNextExtension GetCommandsNext();
	public Task<IDiscordUser> GetUserAsync(ulong userId);
	public Task<IDiscordGuild> GetGuildAsync(ulong guildId);
	public IDiscordInteractivityExtension GetInteractivity();
	public Task<IDiscordMessage> SendMessageAsync(IDiscordChannel channel, string content, IDiscordEmbed? embed = null);
	public Task DisconnectAsync();
	public Task ReconnectAsync(bool startNewSession);

	public event AsyncEventHandler<DiscordClient, ReadyEventArgs> Ready;
	public event AsyncEventHandler<DiscordClient, HeartbeatEventArgs> Heartbeated;
	public event AsyncEventHandler<DiscordClient, MessageCreateEventArgs> MessageCreated;
	public event AsyncEventHandler<DiscordClient, MessageDeleteEventArgs> MessageDeleted;
	public event AsyncEventHandler<DiscordClient, MessageReactionAddEventArgs> MessageReactionAdded;
	public event AsyncEventHandler<DiscordClient, MessageReactionRemoveEventArgs> MessageReactionRemoved;
	public event AsyncEventHandler<DiscordClient, GuildMemberAddEventArgs> GuildMemberAdded;
	public event AsyncEventHandler<DiscordClient, GuildMemberUpdateEventArgs> GuildMemberUpdated;
	public event AsyncEventHandler<DiscordClient, GuildMemberRemoveEventArgs> GuildMemberRemoved;
	public event AsyncEventHandler<DiscordClient, PresenceUpdateEventArgs> PresenceUpdated;
	public event AsyncEventHandler<DiscordClient, ClientErrorEventArgs> ClientErrored;
	public event AsyncEventHandler<DiscordClient, SocketCloseEventArgs> SocketClosed;
	public event AsyncEventHandler<DiscordClient, SocketErrorEventArgs> SocketErrored;
	public event AsyncEventHandler<DiscordClient, SocketEventArgs> SocketOpened;
	public event AsyncEventHandler<DiscordClient, ReadyEventArgs> Resumed;
	public event AsyncEventHandler<DiscordClient, ZombiedEventArgs> Zombied;
	public event AsyncEventHandler<DiscordClient, GuildCreateEventArgs> GuildAvailable;
	public event AsyncEventHandler<DiscordClient, GuildDeleteEventArgs> GuildUnavailable;
	public event AsyncEventHandler<DiscordClient, GuildDownloadCompletedEventArgs> GuildDownloadCompleted;

}
internal interface IDiscordInteractivityExtension
{
	public Task<IDiscordInteractivityResult<IDiscordMessage>> WaitForMessageAsync(Func<IDiscordMessage, bool> value);
}

internal interface IDiscordInteractivityResult<out T>
{
	public bool TimedOut
	{
		get;
	}
	public T Result
	{
		get;
	}
}

internal interface ICommandsNextExtension
{
	public void RegisterCommands<T>() where T : BaseCommandModule;

	public Command? FindCommand(string commandName, out string? rawArguments);

	public CommandContext CreateContext(IDiscordMessage message, string prefix, Command command, string args);

	public Task ExecuteCommandAsync(CommandContext ctx);

	public IReadOnlyDictionary<string, IDiscordCommand> RegisteredCommands
	{
		get;
	}

	public event AsyncEventHandler<CommandsNextExtension, CommandExecutionEventArgs> CommandExecuted;
	public event AsyncEventHandler<CommandsNextExtension, CommandErrorEventArgs> CommandErrored;
}

internal interface IDiscordMessage
{
	public ulong Id
	{
		get;
	}
	public IReadOnlyList<IDiscordReaction> Reactions
	{
		get;
	}
	public Task<IReadOnlyList<IDiscordUser>> GetReactionsAsync(IDiscordEmoji emoji);

	public Task DeleteReactionAsync(IDiscordEmoji emoji, IDiscordUser user);
	public Task CreateReactionAsync(IDiscordEmoji emoji);
	public Task ModifyAsync(IDiscordEmbed discordEmbed);
	public Task ModifyAsync(string value, IDiscordEmbed embed);
	public Task DeleteAsync();
	public Task DeleteReactionsEmojiAsync(IDiscordEmoji emoji);
	public Task<IDiscordMessage> RespondAsync(IDiscordEmbed embed);
	public Task<IDiscordMessage> RespondAsync(string content, IDiscordEmbed embed);

	public string Content
	{
		get;
	}
	public bool Pinned
	{
		get;
	}
	public DiscordMessage Inner
	{
		get;
	}
	public IDiscordUser Author
	{
		get;
	}
	public DateTimeOffset CreationTimestamp
	{
		get;
	}
	public IReadOnlyList<IDiscordEmbed> Embeds
	{
		get;
	}
	public IDiscordChannel Channel
	{
		get;
	}
	public DateTimeOffset Timestamp
	{
		get;
	}
	public IReadOnlyList<IDiscordAttachment> Attachments
	{
		get;
	}
}
internal interface IDiscordReaction
{
	public IDiscordEmoji Emoji
	{
		get;
	}
	public DiscordReaction Inner
	{
		get;
	}
}
internal interface IDiscordEmoji
{
	public DiscordEmoji Inner
	{
		get;
	}
	public string Name
	{
		get;
	}
	public string GetDiscordName();
	public string ToString();
}
/// <summary>
/// What a member of the server and any other Discord user have in common: the Discord account.
/// </summary>
internal interface IDiscordAccount
{
	public ulong Id
	{
		get;
	}
	public bool IsBot
	{
		get;
	}
	public string Discriminator
	{
		get;
	}
	public string Username
	{
		get;
	}
	public string AvatarUrl
	{
		get;
	}

	/// <summary>
	/// When the Discord account was created.
	/// </summary>
	public DateTimeOffset CreationTimestamp
	{
		get;
	}
}
internal interface IDiscordUser : IDiscordAccount
{
	public DiscordUser Inner
	{
		get;
	}
	public string Mention
	{
		get;
	}
	public UserFlags? Flags
	{
		get;
	}
	public DiscordPresence? Presence
	{
		get;
	}
}
internal interface IDiscordChannel
{
	public Task<IReadOnlyList<IDiscordMessage>> GetMessagesAsync(int limit = 100);
	/// <summary>
	/// The messages posted before the given message, newest first.
	/// </summary>
	public Task<IReadOnlyList<IDiscordMessage>> GetMessagesBeforeAsync(ulong before, int limit = 100);
	public Task<IDiscordInteractivityResult<IDiscordMessage>> GetNextMessageAsync(IDiscordUser user, TimeSpan timeoutOverride);
	public Task DeleteMessageAsync(IDiscordMessage message);
	public Task<IDiscordMessage> GetMessageAsync(ulong id);

	/// <summary>
	/// Gets a message with its reactions as they are now: always asks Discord, never the cache.
	/// </summary>
	/// <returns><c>null</c> when the message does not exist (any more).</returns>
	public Task<IDiscordMessage?> GetMessageFromDiscordAsync(ulong id);
	public Task<IDiscordMessage> SendMessageAsync(string content);
	public Task<IDiscordMessage> SendMessageAsync(IDiscordEmbed embed);
	public Task<IDiscordMessage> SendMessageAsync(string content, IDiscordEmbed embed);
	public Permissions PermissionsFor(IDiscordMember member);

	public ulong Id
	{
		get;
	}
	public string Name
	{
		get;
	}
	public DiscordChannel Inner
	{
		get;
	}
	public IDiscordGuild Guild
	{
		get;
	}
	public string Mention
	{
		get;
	}
	public bool IsPrivate
	{
		get;
	}
}
internal interface IDiscordCommand
{
	public string Name
	{
		get;
	}
	public IReadOnlyList<CommandOverload> Overloads
	{
		get;
	}

	public IReadOnlyList<string> Aliases
	{
		get;
	}
	public string? Description
	{
		get;
	}

	/// <summary>
	/// The checks CommandsNext runs before the command, including those of its class.
	/// </summary>
	public IReadOnlyList<CheckBaseAttribute> ExecutionChecks
	{
		get;
	}
}

internal interface IDiscordCommandContext
{
	public ulong GuildId
	{
		get;
	}
	public IDiscordMember? Member
	{
		get;
	}
	public IDiscordCommand? Command
	{
		get;
	}
	public IDiscordChannel Channel
	{
		get;
	}
	public IDiscordMessage Message
	{
		get;
	}
	public IDiscordGuild Guild
	{
		get;
	}
	public IDiscordClient Client
	{
		get;
	}
	public IDiscordUser User
	{
		get;
	}
	public ICommandsNextExtension CommandsNext
	{
		get;
	}

	public Task DeleteInProgressReactionAsync(IDiscordEmoji emoji);

	public Task AddErrorReactionAsync(IDiscordEmoji emoji);
}

internal interface IDiscordGuild
{
	public ulong Id
	{
		get;
	}
	public string Name
	{
		get;
	}
	public DiscordGuild Inner
	{
		get;
	}
	public IReadOnlyDictionary<ulong, IDiscordChannel> Channels
	{
		get;
	}
	public IReadOnlyDictionary<ulong, IDiscordRole> Roles
	{
		get;
	}
	public Task<IReadOnlyCollection<IDiscordMember>> GetAllMembersAsync();
	public Task<IDiscordMember?> GetMemberAsync(ulong userId);

	/// <summary>
	/// Gets a member with their roles as they are now: always asks Discord, never the cache. Use it to decide what someone may do.
	/// </summary>
	/// <returns><c>null</c> when the user is not a member of the server.</returns>
	public Task<IDiscordMember?> GetMemberFromDiscordAsync(ulong userId);
	public IDiscordMember? CurrentMember
	{
		get;
	}
	public Task LeaveAsync();
	public IDiscordRole? GetRole(ulong roleId);
	public IDiscordChannel? GetChannel(ulong id);
}
internal interface IDiscordRole
{
	public ulong Id
	{
		get;
	}
	public string Name
	{
		get;
	}
	public string Mention
	{
		get;
	}
	public int Position
	{
		get;
	}
	public DiscordRole Inner
	{
		get;
	}
}
internal interface IDiscordMember : IDiscordAccount
{
	public string DisplayName
	{
		get;
	}
	public string Mention
	{
		get;
	}
	public IEnumerable<IDiscordRole> Roles
	{
		get;
	}
	public Task GrantRoleAsync(IDiscordRole role);
	public Task RevokeRoleAsync(IDiscordRole role);
	public Task<IDiscordMessage> SendMessageAsync(string message);
	public Task ModifyAsync(Action<MemberEditModel> action);
	public Task RemoveAsync(string reason);

	/// <summary>
	/// The private conversation of the bot with this member.
	/// </summary>
	public Task<IDiscordChannel> CreateDmChannelAsync();

	public DiscordMember Inner
	{
		get;
	}
	public IDiscordGuild Guild
	{
		get;
	}
	public DiscordPresence Presence
	{
		get;
	}
	public DateTimeOffset JoinedAt
	{
		get;
	}

	/// <summary>
	/// Whether the member is online now (online, idle or do not disturb); needs the Presence intent.
	/// </summary>
	public bool IsOnline
	{
		get;
	}
	public bool? Verified
	{
		get;
	}
	public int Hierarchy
	{
		get;
	}
	public Permissions Permissions
	{
		get;
	}
}

internal interface IDiscordEmbed
{
	public DiscordEmbed Inner
	{
		get;
	}
	public string Title
	{
		get;
	}
	public IReadOnlyList<DiscordEmbedField> Fields
	{
		get;
	}
	public DiscordEmbedThumbnail Thumbnail
	{
		get;
	}
	public string Description
	{
		get;
	}
}

public interface IDiscordAttachment
{
	public ulong Id
	{
		get;
	}
	public string Url
	{
		get;
	}
	public string FileName
	{
		get;
	}
	public DiscordAttachment Inner
	{
		get;
	}
	public int FileSize
	{
		get;
	}
}
