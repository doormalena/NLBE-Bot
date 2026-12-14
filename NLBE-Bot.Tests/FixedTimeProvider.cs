namespace NLBE_Bot.Tests;

/// <summary>
/// A clock fixed at <paramref name="utcNow"/>, in a time zone two hours ahead of UTC.
/// </summary>
internal sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
{
	public override TimeZoneInfo LocalTimeZone
	{
		get;
	} = TimeZoneInfo.CreateCustomTimeZone("UTC+2", TimeSpan.FromHours(2), "UTC+2", "UTC+2");

	public override DateTimeOffset GetUtcNow()
	{
		return utcNow;
	}
}
