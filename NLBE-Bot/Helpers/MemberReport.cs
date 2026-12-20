namespace NLBE_Bot.Helpers;

using DSharpPlus.Entities;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

/// <summary>
/// A report about members for the moderators in Bot Test: one embed per category, with the scenario and the action once
/// above a table of one row per member. The table is a set of inline fields, one per column, with one line per member.
/// </summary>
/// <param name="title">The category; the number of rows is added.</param>
/// <param name="description">The scenario and what to do, shown once above the table.</param>
/// <param name="columns">The column headers; Discord shows at most three inline fields side by side.</param>
internal sealed class MemberReport(string title, string description, IReadOnlyList<string> columns)
{
	/// <summary>The most characters Discord accepts in an embed field value.</summary>
	internal const int MaxFieldLength = 1024;

	/// <summary>The most columns that stay side by side; a fourth inline field wraps to the next line.</summary>
	internal const int MaxColumns = 3;

	/// <summary>The most characters of user text in a cell, so a row stays on one line and the columns stay aligned.</summary>
	internal const int MaxCellLength = 40;

	/// <summary>Takes the place of an empty cell: an empty line would shift the rows below it.</summary>
	internal const string EmptyCell = "-";

	/// <summary>Warning colour, as the alerts use it: the moderators have something to do.</summary>
	internal static readonly DiscordColor WarningColor = DiscordColor.Orange;

	/// <summary>Neutral colour, for a report that needs no action.</summary>
	internal static readonly DiscordColor InformationColor = DiscordColor.Gray;

	private readonly string _title = title ?? throw new ArgumentNullException(nameof(title));
	private readonly string _description = description ?? throw new ArgumentNullException(nameof(description));
	private readonly IReadOnlyList<string> _columns = columns is { Count: > 0 and <= MaxColumns } ? columns : throw new ArgumentException($"A report has 1 to {MaxColumns} columns.", nameof(columns));
	private readonly List<string[]> _rows = [];

	public DiscordColor Color { get; init; } = WarningColor;

	/// <summary>What ran and when, e.g. "Dagelijkse bijnaamcontrole · 20-12-2026 00:00".</summary>
	public string Footer { get; init; } = string.Empty;

	public int Count => _rows.Count;

	/// <summary>
	/// Adds a row. Cells are shown as given: escape user text with <see cref="Text"/>.
	/// </summary>
	public void AddRow(params string[] cells)
	{
		if (cells.Length != _columns.Count)
		{
			throw new ArgumentException($"A row has {_columns.Count} cells.", nameof(cells));
		}

		_rows.Add([.. cells.Select(cell => string.IsNullOrWhiteSpace(cell) ? EmptyCell : cell.Replace('\n', ' '))]);
	}

	/// <summary>
	/// User text (a nickname, a username) for a cell: shortened to <see cref="MaxCellLength"/> characters, and escaped so
	/// it neither formats nor mentions.
	/// </summary>
	public static string Text(string? text)
	{
		if (string.IsNullOrWhiteSpace(text))
		{
			return EmptyCell;
		}

		string shortened = text.Length > MaxCellLength ? text[..(MaxCellLength - 1)] + "…" : text;
		return shortened.EscapeUserText();
	}

	/// <summary>
	/// The embeds to post: none without rows, otherwise as many as the rows need. A row is never split: when a column
	/// would grow past <see cref="MaxFieldLength"/>, the table continues in a next embed with "(vervolg)" in its title.
	/// </summary>
	public IReadOnlyList<EmbedOptions> ToEmbeds()
	{
		List<EmbedOptions> embeds = [];
		StringBuilder[] cells = [.. _columns.Select(_ => new StringBuilder())];

		foreach (string[] row in _rows)
		{
			if (cells[0].Length > 0 && cells.Select((column, i) => column.Length + 1 + row[i].Length).Any(length => length > MaxFieldLength))
			{
				embeds.Add(CreateEmbed(cells, embeds.Count == 0));
				Array.ForEach(cells, column => column.Clear());
			}

			for (int i = 0; i < row.Length; i++)
			{
				cells[i].Append(cells[i].Length > 0 ? "\n" : string.Empty).Append(row[i]);
			}
		}

		if (cells[0].Length > 0)
		{
			embeds.Add(CreateEmbed(cells, embeds.Count == 0));
		}

		return embeds;
	}

	/// <summary>
	/// Posts the embeds in <paramref name="channel"/>, in order; nothing without rows.
	/// </summary>
	public async Task PostAsync(IMessageService messageService, IDiscordChannel channel)
	{
		foreach (EmbedOptions embed in ToEmbeds())
		{
			await messageService.CreateEmbed(channel, embed);
		}
	}

	private EmbedOptions CreateEmbed(StringBuilder[] cells, bool first)
	{
		return new EmbedOptions
		{
			Title = first ? $"{_title} ({_rows.Count})" : $"{_title} ({_rows.Count}, vervolg)",
			Description = first ? _description : string.Empty,
			Color = Color,
			Footer = Footer,
			Fields = [.. _columns.Select((column, i) => new EmbedField { Name = column, Value = cells[i].ToString(), Inline = true })]
		};
	}
}
