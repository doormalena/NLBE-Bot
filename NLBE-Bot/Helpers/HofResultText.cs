namespace NLBE_Bot.Helpers;

using System.Text.RegularExpressions;

/// <summary>
/// The line on a replay card that says what the Hall of Fame did with the replay.
/// </summary>
internal static class HofResultText
{
	private static readonly Regex AddedRegex = new(@"^Hoera! Je replay staat op \*\*plaats (?<position>\d{1,5})\*\* in de Hall Of Fame\.", RegexOptions.NonBacktracking | RegexOptions.Multiline);

	public const string NotGoodEnough = "Helaas... De statistieken van deze replay waren onvoldoende om in de Hall Of Fame te komen.";
	public const string AlreadyPresent = "Helaas... Deze replay staat al in de Hall Of Fame.";

	public static string Added(int position)
	{
		return $"Hoera! Je replay staat op **plaats {position}** in de Hall Of Fame. \uD83C\uDFC6";
	}

	/// <summary>
	/// Reads the position back from the description of a replay card.
	/// </summary>
	/// <returns>The position, or 0 when the replay was not added.</returns>
	public static int ReadPosition(string? description)
	{
		Match match = AddedRegex.Match(description ?? string.Empty);
		return match.Success ? int.Parse(match.Groups["position"].Value) : 0;
	}
}
