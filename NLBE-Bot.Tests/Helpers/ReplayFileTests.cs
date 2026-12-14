namespace NLBE_Bot.Tests.Helpers;

using Microsoft.VisualStudio.TestTools.UnitTesting;
using NLBE_Bot.Helpers;
using NLBE_Bot.Interfaces;
using NSubstitute;

[TestClass]
public class ReplayFileTests
{
	[TestMethod]
	[DataRow("battle.wotbreplay", true)]
	[DataRow("Battle.WotbReplay", true)]
	[DataRow("battle.zip", false)]
	[DataRow(null, false)]
	public void IsReplay_AcceptsTheExtensionInAnyLetterCase(string? fileName, bool expected)
	{
		// Arrange.
		IDiscordAttachment attachment = Substitute.For<IDiscordAttachment>();
		attachment.FileName.Returns(fileName);

		// Act & Assert.
		Assert.AreEqual(expected, ReplayFile.IsReplay(attachment));
	}

	[TestMethod]
	public void HasZipSignature_ReturnsTrue_ForAZipArchive()
	{
		// Act & Assert.
		Assert.IsTrue(ReplayFile.HasZipSignature([(byte) 'P', (byte) 'K', 3, 4, 0]));
		Assert.IsFalse(ReplayFile.HasZipSignature([(byte) 'P', (byte) 'K', 3]));
		Assert.IsFalse(ReplayFile.HasZipSignature([(byte) 'M', (byte) 'Z', 3, 4]));
	}

	[TestMethod]
	[DataRow("battle.wotbreplay", "battle.wotbreplay")]
	[DataRow("bad\r\nname\u200F\t.wotbreplay", "badname.wotbreplay")]
	[DataRow("\n\u202E", ReplayFile.DefaultFileName)]
	[DataRow(null, ReplayFile.DefaultFileName)]
	public void CleanFileName_RemovesControlAndFormattingCharacters(string? fileName, string expected)
	{
		// Act & Assert.
		Assert.AreEqual(expected, ReplayFile.CleanFileName(fileName));
	}

	[TestMethod]
	public void CleanFileName_KeepsTheEnd_WhenTheNameIsTooLong()
	{
		// Act.
		string cleaned = ReplayFile.CleanFileName(new string('x', 200) + ".wotbreplay");

		// Assert.
		Assert.AreEqual(ReplayFile.MaxFileNameLength, cleaned.Length);
		Assert.EndsWith(".wotbreplay", cleaned);
	}
}
