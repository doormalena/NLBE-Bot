namespace NLBE_Bot.Helpers;

using NLBE_Bot.Models;
using System.Collections.Generic;
using System.Linq;
using System.Text;

/// <summary>
/// The texts of <c>nlbe migratehof</c>: the preview to confirm, and the summary afterwards.
/// </summary>
internal static class HofMigrationText
{
	/// <summary>
	/// The answer that confirms the preview.
	/// </summary>
	public const string ConfirmationWord = "ja";

	/// <summary>
	/// Discord refuses messages longer than 2000 characters.
	/// </summary>
	internal const int MaxMessageLength = 2000;

	/// <summary>
	/// The entries and uploads listed in the preview; the rest is counted.
	/// </summary>
	internal const int MaxListedItems = 10;

	public static bool HasChanges(HofMigrationPreview migration, HofRestoreResult restore)
	{
		return migration.ForeignMessages > 0 || restore.Restored > 0 || restore.UploadsProcessed > 0;
	}

	public static string ConfirmationLine(int timeoutInMinutes)
	{
		return $"\nTyp **{ConfirmationWord}** binnen {timeoutInMinutes} minuten om dit uit te voeren.";
	}

	public static string Preview(HofMigrationPreview migration, HofRestoreResult restore, int timeoutInMinutes)
	{
		StringBuilder sb = new();
		sb.AppendLine("**Voorbeeld van `nlbe migratehof`: er is nog niets aangepast.**");
		sb.AppendLine("Eerst wordt een back-up gemaakt; met `nlbe restorehof` zet je die terug.");
		sb.AppendLine(migration.ForeignMessages > 0
			? $"Hall Of Fame: {migration.TierMessages} tier-bericht(en) worden opnieuw geplaatst door deze bot ({migration.ForeignMessages} van een andere bot)."
			: "Hall Of Fame: alle tier-berichten zijn al van deze bot.");
		sb.AppendLine();
		sb.AppendLine($"Resultaten met een HOF-positie: **{restore.Restored} toevoegen**, {restore.AlreadyPresent} staan er al in, {restore.NotGoodEnough} niet meer goed genoeg, {restore.Failed} onleesbaar.");
		AppendList(sb, restore.RestoredEntries.Select(item =>
			$"- {item.Entry.Speler.EscapeUserText().AdaptToChat()}: {item.Entry.Tank} (tier {TierText.ToRoman(item.Entry.Tier)}), {item.Entry.Damage} dmg → plaats {item.Position}"));
		sb.AppendLine($"Gemiste replays: **{restore.UploadsProcessed} controleren**, {restore.UploadsSkipped} overslaan (geen NLBE-lid meer).");
		AppendList(sb, restore.MissedUploads.Select(upload =>
			$"- {InGameName.Format(upload.PlayerName)}, {upload.Posted:dd-MM-yyyy HH:mm}: {ReplayFile.CleanFileName(upload.FileName).EscapeUserText().AdaptToChat()}"));

		if (restore.UploadsProcessed > 0)
		{
			sb.AppendLine("Gemiste replays worden opnieuw ingelezen; pas daarna blijkt of ze in de HOF komen. Elke replay krijgt een resultaat als antwoord.");
		}

		return WithConfirmation(sb, timeoutInMinutes);
	}

	/// <summary>
	/// The preview, shortened when needed, with the line that asks to confirm it.
	/// </summary>
	public static string WithConfirmation(StringBuilder preview, int timeoutInMinutes)
	{
		string confirmation = ConfirmationLine(timeoutInMinutes);
		return Truncate(preview.ToString().TrimEnd(), MaxMessageLength - confirmation.Length) + confirmation;
	}

	public static string Summary(HofRestoreResult restore)
	{
		return "**Hall Of Fame hersteld!**\n" +
			   $"Resultaten met een HOF-positie: {restore.Restored} toegevoegd, {restore.AlreadyPresent} stonden er al in, {restore.NotGoodEnough} niet meer goed genoeg.\n" +
			   $"Gemiste replays: {restore.UploadsProcessed} gecontroleerd, {restore.UploadsSkipped} overgeslagen (geen NLBE-lid meer).\n" +
			   $"Mislukt: {restore.Failed} (zie het log).";
	}

	public static void AppendList(StringBuilder sb, IEnumerable<string> lines, int maxItems = MaxListedItems)
	{
		List<string> all = [.. lines];

		foreach (string line in all.Take(maxItems))
		{
			sb.AppendLine(line);
		}

		if (all.Count > maxItems)
		{
			sb.AppendLine($"- … en {all.Count - maxItems} meer.");
		}
	}

	private static string Truncate(string text, int maxLength)
	{
		const string ellipsis = "\n…";
		return text.Length <= maxLength ? text : text[..(maxLength - ellipsis.Length)] + ellipsis;
	}
}
