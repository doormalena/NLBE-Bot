namespace NLBE_Bot.Logging;

using Serilog.Events;
using Serilog.Formatting;
using System;
using System.IO;

/// <summary>
/// Writes each log entry with its first line at the start of the line and every further line (a line break in a value, or an
/// exception with its stack trace) indented, so a line that starts with a timestamp is always the start of an entry.
/// </summary>
internal sealed class IndentedEntryFormatter(ITextFormatter inner) : ITextFormatter
{
	internal const string Indent = "    ";

	private readonly ITextFormatter _inner = inner ?? throw new ArgumentNullException(nameof(inner));

	public void Format(LogEvent logEvent, TextWriter output)
	{
		using StringWriter buffer = new();
		_inner.Format(logEvent, buffer);

		string entry = buffer.ToString().TrimEnd('\r', '\n').ReplaceLineEndings("\n").Replace("\n", Environment.NewLine + Indent);
		output.Write(entry);
		output.Write(Environment.NewLine);
	}
}
