namespace NLBE_Bot.Tests.Helpers;

using DSharpPlus.Entities;
using NLBE_Bot.Helpers;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Models;
using NSubstitute;
using System;
using System.Collections.Generic;
using System.Linq;

[TestClass]
public class MemberReportTests
{
	[TestMethod]
	public void ToEmbeds_ReturnsNothing_WhenThereAreNoRows()
	{
		// Arrange.
		MemberReport report = new("Titel", "Uitleg", ["Lid", "Bijnaam"]);

		// Act.
		IReadOnlyList<EmbedOptions> embeds = report.ToEmbeds();

		// Assert.
		Assert.IsEmpty(embeds);
		Assert.AreEqual(0, report.Count);
	}

	[TestMethod]
	public void ToEmbeds_ShowsTheRowsAsColumns_WithTheCountTheDescriptionTheColourAndTheFooter()
	{
		// Arrange.
		MemberReport report = new("Bijnamen zonder WoTB-speler", "Uitleg", ["Lid", "Bijnaam", "Privébericht"])
		{
			Footer = "Dagelijkse bijnaamcontrole · 20-12-2026 00:00"
		};
		report.AddRow("<@1>", "Player1", "verstuurd");
		report.AddRow("<@2>", "", "niet verstuurd");

		// Act.
		IReadOnlyList<EmbedOptions> embeds = report.ToEmbeds();

		// Assert.
		Assert.HasCount(1, embeds);
		EmbedOptions embed = embeds[0];
		Assert.AreEqual("Bijnamen zonder WoTB-speler (2)", embed.Title);
		Assert.AreEqual("Uitleg", embed.Description);
		Assert.AreEqual(MessageSeverity.Warning, embed.Severity);
		Assert.AreEqual("Dagelijkse bijnaamcontrole · 20-12-2026 00:00", embed.Footer);
		CollectionAssert.AreEqual(new[] { "Lid", "Bijnaam", "Privébericht" }, embed.Fields.Select(field => field.Name).ToArray());
		CollectionAssert.AreEqual(new[] { "<@1>\n<@2>", "Player1\n" + MemberReport.EmptyCell, "verstuurd\nniet verstuurd" }, embed.Fields.Select(field => field.Value).ToArray());
		Assert.IsTrue(embed.Fields.All(field => field.Inline));
	}

	[TestMethod]
	public void ToEmbeds_ContinuesInANextEmbed_WithoutSplittingARow_WhenAColumnIsFull()
	{
		// Arrange.
		MemberReport report = new("Titel", "Uitleg", ["Lid", "Bijnaam"])
		{
			Severity = MessageSeverity.Information
		};
		string longCell = new('x', 300);

		for (int i = 0; i < 7; i++)
		{
			report.AddRow($"<@{i}>", longCell);
		}

		// Act.
		IReadOnlyList<EmbedOptions> embeds = report.ToEmbeds();

		// Assert.
		Assert.HasCount(3, embeds);
		Assert.AreEqual("Titel (7)", embeds[0].Title);
		Assert.AreEqual("Titel (7, vervolg)", embeds[1].Title);
		Assert.AreEqual(string.Empty, embeds[1].Description);
		Assert.AreEqual(MessageSeverity.Information, embeds[2].Severity);
		Assert.IsTrue(embeds.SelectMany(embed => embed.Fields).All(field => field.Value.Length <= MemberReport.MaxFieldLength));
		Assert.AreEqual(7, embeds.Sum(embed => embed.Fields[0].Value.Split('\n').Length));
		Assert.IsTrue(embeds.All(embed => embed.Fields[0].Value.Split('\n').Length == embed.Fields[1].Value.Split('\n').Length));
	}

	[TestMethod]
	public void AddRow_KeepsARowOnOneLine()
	{
		// Arrange.
		MemberReport report = new("Titel", "Uitleg", ["Lid"]);

		// Act.
		report.AddRow("een\ntwee");

		// Assert.
		Assert.AreEqual("een twee", report.ToEmbeds()[0].Fields[0].Value);
	}

	[TestMethod]
	public void AddRow_Throws_WhenTheNumberOfCellsDiffersFromTheColumns()
	{
		// Arrange.
		MemberReport report = new("Titel", "Uitleg", ["Lid", "Bijnaam"]);

		// Act & Assert.
		Assert.ThrowsExactly<ArgumentException>(() => report.AddRow("<@1>"));
	}

	[TestMethod]
	[DataRow(0)]
	[DataRow(4)]
	public void Constructor_Throws_WhenTheColumnsDoNotFitSideBySide(int columnCount)
	{
		// Arrange.
		string[] columns = [.. Enumerable.Range(1, columnCount).Select(i => $"Kolom {i}")];

		// Act & Assert.
		Assert.ThrowsExactly<ArgumentException>(() => new MemberReport("Titel", "Uitleg", columns));
	}

	[TestMethod]
	public void Constructor_Throws_WhenTitleOrDescriptionIsNull()
	{
		// Act & Assert.
		Assert.ThrowsExactly<ArgumentNullException>(() => new MemberReport(null!, "Uitleg", ["Lid"]));
		Assert.ThrowsExactly<ArgumentNullException>(() => new MemberReport("Titel", null!, ["Lid"]));
	}

	[TestMethod]
	[DataRow(null, MemberReport.EmptyCell)]
	[DataRow(" ", MemberReport.EmptyCell)]
	[DataRow("Player", "Player")]
	[DataRow("[_TAG_] Test_Player", "\\[\\_TAG\\_\\] Test\\_Player")]
	[DataRow("**@everyone**", "\\*\\*@​everyone\\*\\*")]
	public void Text_EscapesUserText(string? text, string expected)
	{
		// Act.
		string cell = MemberReport.Text(text);

		// Assert.
		Assert.AreEqual(expected, cell);
	}

	[TestMethod]
	public void Text_ShortensLongText()
	{
		// Act.
		string cell = MemberReport.Text(new string('a', MemberReport.MaxCellLength + 10));

		// Assert.
		Assert.AreEqual(new string('a', MemberReport.MaxCellLength - 1) + "…", cell);
	}

	[TestMethod]
	public async Task PostAsync_PostsEachEmbedInTheChannel()
	{
		// Arrange.
		IMessageService messageService = Substitute.For<IMessageService>();
		IDiscordChannel channel = Substitute.For<IDiscordChannel>();
		MemberReport report = new("Titel", "Uitleg", ["Lid"]);
		report.AddRow("<@1>");

		// Act.
		await report.PostAsync(messageService, channel);

		// Assert.
		await messageService.Received(1).CreateEmbed(channel, Arg.Is<EmbedOptions>(embed => embed.Title == "Titel (1)"), null);
	}
}
