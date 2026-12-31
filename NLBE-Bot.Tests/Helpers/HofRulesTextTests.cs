namespace NLBE_Bot.Tests.Helpers;

using NLBE_Bot.Helpers;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Models;

[TestClass]
public class HofRulesTextTests
{
	[TestMethod]
	public void Default_LinksToTheChannel_AndCanBeUsedAndCopied()
	{
		// Act.
		string text = HofRulesText.Default(123);

		// Assert.
		Assert.StartsWith("Hier staan per tank de 3 replays met de meeste damage.\n\n**Meedoen**\n", text);
		Assert.Contains("Post je replay in <#123>, als bestand", text);
		Assert.DoesNotContain("\r", text);
		Assert.IsNull(HofRulesText.FindProblem(text));
		Assert.IsLessThan(1900, text.Length, "An admin without Nitro can send at most 2,000 characters, with the command.");
	}

	[TestMethod]
	public void CreatePost_HasTheTitleTextAndColorOfTheHallOfFame()
	{
		// Act.
		IDiscordEmbed embed = HofRulesText.CreatePost("Regels");

		// Assert.
		Assert.AreEqual("Welkom in de Hall of Fame van NLBE", embed.Title);
		Assert.AreEqual("Regels", embed.Description);
		Assert.AreEqual(Constants.HOF_COLOR, embed.Inner.Color.Value);
	}

	[TestMethod]
	public void Titles_AreNotOfATierMessage_AndThePreviewHasAnotherOne()
	{
		// Act & Assert.
		Assert.IsFalse(TierText.HasLabel(HofRulesText.Title));
		Assert.IsFalse(TierText.HasLabel(HofRulesText.PreviewTitle));
		Assert.AreNotEqual(HofRulesText.Title, HofRulesText.CreatePreview("Regels").Title);
	}

	[TestMethod]
	[DataRow(4088, false)]
	[DataRow(4089, true)]
	public void FindProblem_RefusesAText_ThatDoesNotFitInAMessage(int length, bool isRefused)
	{
		// Arrange.
		string text = new('x', length);

		// Act.
		string? problem = HofRulesText.FindProblem(text);

		// Assert.
		Assert.AreEqual(isRefused, problem != null);
		Assert.AreEqual(isRefused, HofRulesText.ToCodeBlock(text).Length > 4096);

		if (isRefused)
		{
			Assert.Contains("4089 tekens, het maximum is 4088", problem!);
		}
	}

	[TestMethod]
	public void FindProblem_RefusesACodeBlock_BecauseTheTextIsShownInOne()
	{
		// Act.
		string? problem = HofRulesText.FindProblem("```\nRegels\n```");

		// Assert.
		Assert.Contains("codeblok", problem!);
	}

	[TestMethod]
	[DataRow(HofRulesStatus.Placed, MessageSeverity.Information, "boven de tiers")]
	[DataRow(HofRulesStatus.Changed, MessageSeverity.Information, "is aangepast")]
	[DataRow(HofRulesStatus.PlaceFailed, MessageSeverity.Error, "Voer hetzelfde commando")]
	[DataRow(HofRulesStatus.ChangeFailed, MessageSeverity.Error, "Voer hetzelfde commando")]
	[DataRow(HofRulesStatus.ForeignMessages, MessageSeverity.Warning, "nlbe migratehof")]
	[DataRow(HofRulesStatus.ChannelMissing, MessageSeverity.Warning, "NLBEBot:ChannelIds:HallOfFame")]
	public void Answer_SaysWhatHappened_AndHowToSolveAProblem(object status, object severity, string expected)
	{
		// Act.
		(string text, MessageSeverity actualSeverity) = HofRulesText.Answer((HofRulesStatus) status);

		// Assert.
		Assert.AreEqual((MessageSeverity) severity, actualSeverity);
		Assert.Contains(expected, text);
		Assert.DoesNotContain("!", text);
	}
}
