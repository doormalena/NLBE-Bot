namespace NLBE_Bot.Tests.Models;

using NLBE_Bot.Interfaces;
using NLBE_Bot.Models;
using NSubstitute;

[TestClass]
public class ReplaySourceTests
{
	private const string Id = "0123456789abcdef0123456789abcdef";
	private const string Link = "https://replays.wotinspector.com/en/blitz/view/" + Id + "/?map_id=43";

	private static IDiscordMessage CreateMessage(string content, params string[] fileNames)
	{
		List<IDiscordAttachment> attachments = [];

		foreach (string fileName in fileNames)
		{
			IDiscordAttachment attachment = Substitute.For<IDiscordAttachment>();
			attachment.FileName.Returns(fileName);
			attachments.Add(attachment);
		}

		IDiscordMessage message = Substitute.For<IDiscordMessage>();
		message.Content.Returns(content);
		message.Attachments.Returns(attachments);
		return message;
	}

	[TestMethod]
	public void Find_ReturnsTheFile_WhenTheMessageHasAFileAndALink()
	{
		// Act.
		ReplaySource? replay = ReplaySource.Find(CreateMessage(Link, "screenshot.png", "battle.wotbreplay"));

		// Assert.
		Assert.IsNotNull(replay);
		Assert.IsNull(replay.ReplayId);
		Assert.AreEqual("battle.wotbreplay", replay.Attachment?.FileName);
		Assert.AreEqual("battle.wotbreplay", replay.Name);
	}

	[TestMethod]
	public void Find_ReturnsTheLink_WhenNoAttachmentIsAReplay()
	{
		// Act.
		ReplaySource? replay = ReplaySource.Find(CreateMessage(Link, "screenshot.png"));

		// Assert.
		Assert.IsNotNull(replay);
		Assert.IsNull(replay.Attachment);
		Assert.AreEqual(Id, replay.ReplayId);
		Assert.AreEqual(Id, replay.Name);
	}

	[TestMethod]
	public void Find_ReturnsNull_WhenTheMessageHasNoReplay()
	{
		// Act & Assert.
		Assert.IsNull(ReplaySource.Find(CreateMessage("Mooie replay!", "screenshot.png")));
	}
}
