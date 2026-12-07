namespace NLBE_Bot.EventHandlers;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NLBE_Bot.Configuration;
using NLBE_Bot.Helpers;
using NLBE_Bot.Interfaces;
using System;
using System.Threading.Tasks;

internal abstract class EventHandlerBase(IOptions<BotOptions> options, ILogger logger)
{
	protected readonly BotOptions _options = options?.Value ?? throw new ArgumentNullException(nameof(options));
	private readonly ILogger _eventLogger = logger ?? throw new ArgumentNullException(nameof(logger));
	protected IBotState? _botState;

	public abstract void Register(IDiscordClient client, IBotState botState);

	/// <summary>
	/// Runs the handler inside a logging scope that tags every log line with the event and its Discord context,
	/// unless events are ignored or the event is for another guild. Unhandled errors are logged within that scope.
	/// </summary>
	protected async Task ExecuteIfAllowedAsync(string eventName,
											   IDiscordGuild guild,
											   Func<Task> action,
											   ulong? channelId = null,
											   ulong? userId = null,
											   string? username = null,
											   ulong? messageId = null)
	{
		using IDisposable? scope = _eventLogger.BeginInteractionScope(eventName, guild.Id, channelId, userId, username, messageId);

		if (_botState!.IgnoreEvents)
		{
			_eventLogger.LogDebug("{Event} ignored: events are disabled (nlbe ignore events).", eventName);
			return;
		}

		if (guild.Id != _options.ServerId)
		{
			_eventLogger.LogDebug("{Event} ignored: guild {GuildId} is not the configured server.", eventName, guild.Id);
			return;
		}

		try
		{
			await action();
		}
		catch (Exception ex)
		{
			_eventLogger.LogError(ex, "Unhandled error while handling {Event}.", eventName);
		}
	}

	/// <summary>
	/// Logs (at debug level) that an event was skipped because its feature is switched off.
	/// </summary>
	protected void LogFeatureDisabled(string feature, string eventName)
	{
		_eventLogger.LogDebug("{Event} skipped: the {Feature} feature is disabled.", eventName, feature);
	}
}
