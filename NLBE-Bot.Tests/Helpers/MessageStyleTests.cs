namespace NLBE_Bot.Tests.Helpers;

using Microsoft.VisualStudio.TestTools.UnitTesting;
using NLBE_Bot.Helpers;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Models;

[TestClass]
public class MessageStyleTests
{
	[TestMethod]
	[DataRow(0, 0x3498DB, "Text")]
	[DataRow(1, 0xE67E22, "\u26A0\uFE0F Text")]
	[DataRow(2, 0xE74C3C, "\u274C Text")]
	public void CreateEmbed_ShowsTheColourAndSymbolOfTheSeverity(int severity, int expectedColor, string expectedText)
	{
		// Act.
		IDiscordEmbed withoutTitle = MessageStyle.CreateEmbed((MessageSeverity) severity, "Text");
		IDiscordEmbed withTitle = MessageStyle.CreateEmbed((MessageSeverity) severity, "Text", "Description");

		// Assert.
		Assert.AreEqual(expectedColor, withoutTitle.Inner.Color.Value.Value);
		Assert.AreEqual(expectedText, withoutTitle.Description);
		Assert.AreEqual(expectedColor, withTitle.Inner.Color.Value.Value);
		Assert.AreEqual(expectedText, withTitle.Title);
		Assert.AreEqual("Description", withTitle.Description, "The symbol is only shown once.");
	}
}
