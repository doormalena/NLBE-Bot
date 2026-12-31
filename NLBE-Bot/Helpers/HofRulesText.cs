namespace NLBE_Bot.Helpers;

using DSharpPlus.Entities;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Models;
using System;

/// <summary>
/// The post with the rules at the top of the Hall of Fame, and the texts of <c>nlbe hofrules</c>, which changes it.
/// </summary>
internal static class HofRulesText
{
	/// <summary>
	/// The title of the post, by which the bot recognizes it. A post with an older title is no longer found when this changes.
	/// </summary>
	public const string Title = "Welkom in de Hall of Fame van NLBE";

	/// <summary>
	/// A preview has another title: in the Hall of Fame channel, the bot would otherwise take it for the post itself.
	/// </summary>
	internal const string PreviewTitle = "Voorbeeld: " + Title;

	private const string CodeBlock = "```";

	/// <summary>
	/// The longest text that still fits in one message as a code block (see <see cref="ToCodeBlock"/>).
	/// </summary>
	internal const int MaxLength = EmbedLength.MaxDescription - (2 * 4);

	/// <summary>
	/// The text of the first post. It does not follow the rules in the code: when a rule changes, change this text, and the post with <c>nlbe hofrules</c>.
	/// </summary>
	public static string Default(ulong masteryReplaysChannelId)
	{
		return $"""
			Hier staan per tank de {Constants.HOF_AMOUNT_PER_TANK} replays met de meeste damage.

			**Meedoen**
			Zit je in NLBE of NLBE2? Post je replay in <#{masteryReplaysChannelId}>, als bestand of als link van WotInspector. De bot controleert hem en antwoordt met het resultaat.

			**Welke replays tellen mee**
			• Je haalde minstens een mastery badge 3e klasse, of de meeste damage van alle spelers in de battle. Bij toernooireplays is dat niet nodig.
			• Het is een standaardbattle (encounter of supremacy) in een normale, rating- of toernooibattle. Speciale modi en training rooms tellen niet mee.
			• Winst of verlies maakt niet uit.

			**Plaats**
			Alleen damage bepaalt je plaats. Staan er al {Constants.HOF_AMOUNT_PER_TANK} replays bij een tank, dan heb je meer damage nodig dan de laagste.
			""".ReplaceLineEndings("\n");
	}

	public static IDiscordEmbed CreatePost(string text)
	{
		return CreateEmbed(Title, text);
	}

	public static IDiscordEmbed CreatePreview(string text)
	{
		return CreateEmbed(PreviewTitle, text);
	}

	private static DiscordEmbedWrapper CreateEmbed(string title, string text)
	{
		return new DiscordEmbedWrapper(new DiscordEmbedBuilder
		{
			Title = title,
			Description = text,
			Color = Constants.HOF_COLOR
		}.Build());
	}

	/// <summary>
	/// The text as it was typed, so an admin can copy it with its markdown and channel links.
	/// </summary>
	public static string ToCodeBlock(string text)
	{
		return $"{CodeBlock}\n{text}\n{CodeBlock}";
	}

	/// <returns>Why the text cannot be used and what to do about it, or <c>null</c> when it can.</returns>
	public static string? FindProblem(string text)
	{
		if (text.Length > MaxLength)
		{
			return $"**De tekst is te lang: {text.Length} tekens, het maximum is {MaxLength}.** Maak de tekst korter en voer het commando nog eens uit.";
		}

		return text.Contains(CodeBlock, StringComparison.Ordinal)
			? "**De tekst mag geen codeblok bevatten.** Haal de drie accenttekens (backticks) weg en voer het commando nog eens uit."
			: null;
	}

	/// <summary>
	/// What to answer above the current text of the post.
	/// </summary>
	public static string HowToChange()
	{
		return "**Dit is de tekst van het regelsbericht.** Kopieer de tekst hieronder, pas hem aan en voer `nlbe hofrules <nieuwe tekst>` uit. Je ziet dan eerst een voorbeeld.";
	}

	public static string ConfirmPreview(bool isNew, bool isDefault, int timeoutInMinutes)
	{
		string change = isNew
			? "Dit bericht komt boven de tiers in het Hall Of Fame kanaal. De tier-berichten schuiven daarvoor één plaats op; alle scores blijven staan. Eerst wordt een back-up gemaakt."
			: "Deze tekst vervangt die van het regelsbericht in het Hall Of Fame kanaal.";
		string ownText = isDefault ? "\nDit is de standaardtekst. Wil je een andere, voer dan `nlbe hofrules <tekst>` uit." : string.Empty;
		return $"**Voorbeeld van `nlbe hofrules`: er is nog niets aangepast.**\n{change}{ownText}{HofMigrationText.ConfirmationLine(timeoutInMinutes)}";
	}

	/// <summary>
	/// What to answer after changing the post, or when that is not possible.
	/// </summary>
	public static (string Text, MessageSeverity Severity) Answer(HofRulesStatus status)
	{
		return status switch
		{
			HofRulesStatus.Placed => ("**Het regelsbericht staat nu boven de tiers in het Hall Of Fame kanaal.** Met `nlbe hofrules` kun je de tekst bekijken en wijzigen.", MessageSeverity.Information),
			HofRulesStatus.Changed => ("**De tekst van het regelsbericht is aangepast.**", MessageSeverity.Information),
			HofRulesStatus.PlaceFailed => ("**Het regelsbericht kon niet geplaatst worden.** Er zijn geen scores verloren, maar een tier kan nu twee keer in het kanaal staan. " +
				"Voer hetzelfde commando over een paar minuten nog eens uit, dan maakt de bot het af. Lukt dat niet, zet dan met `nlbe restorehof` de back-up terug.", MessageSeverity.Error),
			HofRulesStatus.ChangeFailed => ("**De tekst van het regelsbericht kon niet aangepast worden.** Voer hetzelfde commando over een paar minuten nog eens uit. Lukt dat niet, kijk dan in het log.", MessageSeverity.Error),
			HofRulesStatus.ForeignMessages => ("**Er is niets aangepast, want niet alle Hall Of Fame berichten zijn van deze bot.** Voer eerst `nlbe migratehof` uit en daarna dit commando nog eens.", MessageSeverity.Warning),
			_ => ("**Het Hall Of Fame kanaal kon niet gevonden worden.** Controleer in de instellingen van de bot of `NLBEBot:ChannelIds:HallOfFame` klopt.", MessageSeverity.Warning)
		};
	}
}
