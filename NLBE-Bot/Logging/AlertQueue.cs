namespace NLBE_Bot.Logging;

using System.Threading;
using System.Threading.Channels;

/// <summary>
/// Hands alerts from the logger (which must never block or call Discord) to <see cref="DiscordAlertService"/>.
/// The queue is bounded: when Discord is unreachable the oldest alerts are dropped; they remain in the log file.
/// </summary>
internal sealed class AlertQueue
{
	internal const int Capacity = 100;

	private static readonly AsyncLocal<bool> _sending = new();

	private readonly Channel<Alert> _channel = Channel.CreateBounded<Alert>(new BoundedChannelOptions(Capacity)
	{
		FullMode = BoundedChannelFullMode.DropOldest,
		SingleReader = true
	});

	public ChannelReader<Alert> Reader => _channel.Reader;

	/// <summary>
	/// True while the current async flow is posting an alert. Errors logged while posting are not alerted again,
	/// which prevents an endless loop when Discord itself is failing.
	/// </summary>
	public static bool IsSending
	{
		get => _sending.Value;
		set => _sending.Value = value;
	}

	public bool TryEnqueue(Alert alert)
	{
		return _channel.Writer.TryWrite(alert);
	}
}
