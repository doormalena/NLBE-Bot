namespace NLBE_Bot.Helpers;

using System;
using System.Text;

public static class DateTimeExtensions
{
	/// <summary>
	/// Converts a time, such as the UTC times of the Wargaming API, to the local time zone of <paramref name="timeProvider"/>.
	/// A time that is already local on this computer (<see cref="DateTimeKind.Local"/>) is not shifted twice.
	/// </summary>
	public static DateTime ToLocalTime(this DateTime dateTime, TimeProvider timeProvider)
	{
		return TimeZoneInfo.ConvertTime(dateTime, timeProvider.LocalTimeZone);
	}

	/// <summary>
	/// Converts a time to the local time zone of <paramref name="timeProvider"/>.
	/// </summary>
	public static DateTimeOffset ToLocalTime(this DateTimeOffset date, TimeProvider timeProvider)
	{
		return TimeZoneInfo.ConvertTime(date, timeProvider.LocalTimeZone);
	}

	public static string ConvertToDate(this DateTimeOffset date)
	{
		string theDate = date.Day.ToString() + "-" + (date.Month < 10 ? "0" : "") + date.Month.ToString() + "-" + date.Year.ToString() + " " + date.Hour.ToString() + ":" + (date.Minute < 10 ? "0" : "") + date.Minute.ToString() + ":" + (date.Second < 10 ? "0" : "") + date.Second.ToString();
		return ConvertToDate(theDate);
	}

	public static string ConvertToDate(this DateTime dateTime)
	{
		string theDate = dateTime.Day.ToString() + "-" + (dateTime.Month < 10 ? "0" : "") + dateTime.Month.ToString() + "-" + dateTime.Year.ToString() + " " + dateTime.Hour.ToString() + ":" + (dateTime.Minute < 10 ? "0" : "") + dateTime.Minute.ToString() + ":" + (dateTime.Second < 10 ? "0" : "") + dateTime.Second.ToString();
		return ConvertToDate(theDate);
	}

	private static string ConvertToDate(this string date)
	{
		string[] splitted = date.Replace('/', '-').Split(' ');
		StringBuilder sb = new();
		for (int i = 0; i < splitted.Length; i++)
		{
			if (i < 2)
			{
				if (i > 0)
				{
					sb.Append(' ');
				}
				sb.Append(splitted[i]);
			}
		}
		return sb.ToString();
	}

	public static bool CompareDateTime(this DateTime x, DateTime y)
	{
		TimeSpan tempTimeSpan = x.Subtract(y);
		if (tempTimeSpan.Hours.Equals(0) && tempTimeSpan.Minutes.Equals(0) && tempTimeSpan.Seconds.Equals(0) && x.Year.Equals(y.Year) && x.Month.Equals(y.Month) && x.Day.Equals(y.Day))
		{
			return true;
		}
		else
		{
			return false;
		}
	}
}
