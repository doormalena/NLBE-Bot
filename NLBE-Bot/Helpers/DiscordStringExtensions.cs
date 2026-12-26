namespace NLBE_Bot.Helpers;

using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

public static class DiscordStringExtensions
{
	private const string MarkdownCharacters = "\\*~`|>#[]()";

	public static string AdaptToChat(this string text)
	{
		if (string.IsNullOrEmpty(text))
		{
			return string.Empty;
		}

		while (text.Contains("\\_"))
		{
			text = text.Replace("\\_", "_");
		}

		return text.Replace("_", "\\_");
	}

	/// <summary>
	/// Makes text from an untrusted source, such as the player name or title in a replay, safe to show in Discord: control
	/// and formatting characters are removed (line breaks become spaces), markdown is escaped, and a zero-width space after
	/// each <c>@</c> keeps mentions such as <c>@everyone</c> or <c>&lt;@123&gt;</c> from notifying anyone. Underscores are
	/// left alone: <see cref="AdaptToChat"/> handles them.
	/// </summary>
	public static string EscapeUserText(this string text)
	{
		if (string.IsNullOrEmpty(text))
		{
			return string.Empty;
		}

		StringBuilder sb = new(text.Length);

		foreach (char c in text)
		{
			if (char.IsControl(c) || char.GetUnicodeCategory(c) == UnicodeCategory.Format)
			{
				if (c is '\n' or '\r' or '\t')
				{
					sb.Append(' ');
				}

				continue;
			}

			if (MarkdownCharacters.Contains(c))
			{
				sb.Append('\\');
			}

			sb.Append(c);

			if (c == '@')
			{
				sb.Append('\u200B');
			}
		}

		return sb.ToString();
	}

	/// <summary>
	/// Shows mentions in the text as plain text: a zero-width space after each <c>@</c> keeps them from notifying anyone.
	/// Channel links (<c>&lt;#123&gt;</c>) keep working.
	/// </summary>
	public static string WithoutMentions(this string text)
	{
		return text.Replace("@", "@\u200B");
	}

	public static string AdaptLink(this string text)
	{
		if (string.IsNullOrEmpty(text))
		{
			return string.Empty;
		}

		StringBuilder sb = new();
		string[] splitted = text.Split('\n');
		Regex regex = new(@"https?:\/\/[a-zA-Z0-9]*.[a-z\.]*\/?[a-zA-Z0-9\/\.?=&\-#]*", RegexOptions.NonBacktracking);

		foreach (string line in splitted)
		{
			string tempString = line.Replace("\\", string.Empty).Replace("\n", string.Empty).Replace("\r", string.Empty);

			if (!string.IsNullOrEmpty(line))
			{
				foreach (string url in regex.Matches(tempString).Select(match => match.Value))
				{
					tempString = tempString.Replace(url, "[" + url + "](" + url + ")");
				}
			}

			sb.AppendLine(tempString);
		}

		return sb.ToString();
	}

	public static string AdaptMutlipleLines(this string text)
	{
		while (text.Contains("\n\n\n") || text.Contains("\r\r\r") || text.Contains("\r\r\n") || text.Contains("\r\n\r") || text.Contains("\r\n\n") || text.Contains("\n\r\r") || text.Contains("\n\r\n") || text.Contains("\n\n\r"))
		{
			text = text.Replace("\r\r\r", "\n\n").Replace("\r\r\n", "\n\n").Replace("\r\n\r", "\n\n").Replace("\r\n\n", "\n\n").Replace("\n\r\r", "\n\n").Replace("\n\r\n", "\n\n").Replace("\n\n\r", "\n\n").Replace("\n\n\n", "\n\n");
		}

		return text;
	}
}
