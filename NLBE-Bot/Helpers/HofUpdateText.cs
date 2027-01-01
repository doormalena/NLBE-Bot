namespace NLBE_Bot.Helpers;

using NLBE_Bot.Models;
using System.Collections.Generic;
using System.Linq;
using System.Text;

/// <summary>
/// The texts of <c>nlbe updatehof</c> and <c>nlbe restorehof</c>: the previews to confirm, and the summaries afterwards.
/// </summary>
internal static class HofUpdateText
{
	public const string BackupFailed = "**De back-up kon niet gemaakt worden, dus er is niets aangepast.** Zie het log.";

	public static bool HasChanges(HofUpdateResult update)
	{
		return update.Messages > 0;
	}

	/// <returns>The preview in one or more messages, so it never leaves out a tank that moves or a score that is dropped. The last one asks for the confirmation.</returns>
	public static IReadOnlyList<string> UpdatePreview(HofUpdateResult update, int timeoutInMinutes)
	{
		StringBuilder sb = new();
		sb.AppendLine("**Voorbeeld van `nlbe updatehof`: er is nog niets aangepast.**");
		sb.AppendLine($"{update.Messages} tier-bericht(en) worden aangepast. Eerst wordt een back-up gemaakt; met `nlbe restorehof` zet je die terug.");
		sb.AppendLine();
		sb.AppendLine($"Titels naar Romeinse cijfers (zoals {TierText.Format(10)}): **{update.Titles}**");
		sb.AppendLine($"Tanks met een oude naam: **{update.Renames.Count} hernoemen**");
		HofMigrationText.AppendList(sb, update.Renames.Select(rename =>
			$"- {TierText.Format(rename.Tier)}: {rename.OldName} → {rename.NewName}{(rename.IsMerged ? " (samengevoegd)" : string.Empty)}"));
		sb.AppendLine($"Tanks die in het spel een andere tier hebben: **{update.Moves.Count} verplaatsen**");
		HofMigrationText.AppendList(sb, update.Moves.Select(MoveLine), int.MaxValue);
		sb.AppendLine($"Tanks die in twee berichten van een tier staan: **{update.DoubleTanks.Count} dubbele verwijderen**");
		HofMigrationText.AppendList(sb, update.DoubleTanks.Select(tank => $"- {TierText.Format(tank.Tier)}: {tank.Tank}"));
		AppendEntries(sb, $"**Let op:** een tank houdt de beste {Constants.HOF_AMOUNT_PER_TANK} scores, dus deze vervallen:", update.DroppedEntries, int.MaxValue);

		AppendSkipped(sb, update);
		return ToMessages(sb.ToString(), HofMigrationText.ConfirmationLine(timeoutInMinutes));
	}

	public static string MoveLine(HofTankMove move)
	{
		return $"- {move.Tank}: {TierText.Format(move.OldTier)} → {TierText.Format(move.NewTier)}{(move.IsMerged ? " (samengevoegd)" : string.Empty)}";
	}

	/// <summary>
	/// Divides a text over as many messages as it needs, between two lines, and ends the last one with <paramref name="ending"/>.
	/// </summary>
	public static IReadOnlyList<string> ToMessages(string text, string ending = "")
	{
		List<string> messages = [];
		StringBuilder message = new();

		foreach (string line in text.TrimEnd().Split('\n'))
		{
			if (message.Length + line.Length + ending.Length >= HofMigrationText.MaxMessageLength)
			{
				messages.Add(message.ToString().TrimEnd());
				message.Clear();
			}

			message.Append(line).Append('\n');
		}

		messages.Add(message.ToString().TrimEnd() + ending);
		return messages;
	}

	/// <summary>
	/// What to tell when there is nothing to change, with what could not be changed.
	/// </summary>
	public static string NothingToUpdate(HofUpdateResult update)
	{
		StringBuilder sb = new();
		sb.AppendLine("**Er is niets aan te passen in de Hall Of Fame.**");
		AppendSkipped(sb, update);
		return sb.ToString().TrimEnd();
	}

	public static string UpdateSummary(HofUpdateResult update)
	{
		return "**Hall Of Fame bijgewerkt!**\n" +
			   $"{update.Messages} bericht(en) aangepast: {update.Moves.Count} tank(s) naar hun huidige tier verplaatst, {update.Renames.Count} tank(s) hernoemd, {update.DoubleTanks.Count} dubbele tank(s) verwijderd, {update.Titles} titel(s) met Romeinse cijfers.\n" +
			   $"Mislukt: {update.Failed}{(update.Failed > 0 ? " (zie het log)" : string.Empty)}.\n" +
			   "Klopt er iets niet? Met `nlbe restorehof` zet je de back-up van net terug.";
	}

	public static string RestorePreview(HofBackupResult restore, int timeoutInMinutes)
	{
		StringBuilder sb = new();
		sb.AppendLine("**Voorbeeld van `nlbe restorehof`: er is nog niets aangepast.**");
		sb.AppendLine($"De back-up van **{restore.Backup!.Created.ToLocalTime():dd-MM-yyyy HH:mm}** ({Reason(restore.Backup)}) wordt teruggezet: {restore.Messages} tier-bericht(en) veranderen.");
		sb.AppendLine("Eerst wordt een back-up van nu gemaakt. Voer je het commando daarna nog eens uit, dan zet je die terug.");
		AppendRecentBackups(sb, restore);
		AppendEntries(sb, "**Let op:** deze scores staan niet in de back-up en verdwijnen. Met `nlbe migratehof` kun je ze daarna weer toevoegen:", restore.LostEntries);
		return HofMigrationText.WithConfirmation(sb, timeoutInMinutes);
	}

	public static string RestoreSummary(HofBackupResult restore)
	{
		return $"**Back-up van {restore.Backup!.Created.ToLocalTime():dd-MM-yyyy HH:mm} teruggezet!**\n" +
			   $"{restore.Messages} bericht(en) aangepast. Mislukt: {restore.Failed}{(restore.Failed > 0 ? " (zie het log)" : string.Empty)}.";
	}

	/// <summary>
	/// What to tell when nothing could be changed.
	/// </summary>
	public static string Problem(HofUpdateProblem problem)
	{
		return problem switch
		{
			HofUpdateProblem.ChannelMissing => "**Hall Of Fame kanaal kon niet gevonden worden!**",
			HofUpdateProblem.ForeignMessages => "**Niet alle Hall Of Fame berichten zijn van deze bot.** Voer eerst `nlbe migratehof` uit.",
			HofUpdateProblem.TanksUnknown => "**De lijst met tanks en hun andere namen kon niet geladen worden.** Probeer het later nog eens.",
			HofUpdateProblem.UnknownBackup => "**Er is geen back-up met dat nummer.** `nlbe restorehof` toont de laatste back-ups met hun nummer.",
			_ => "**Er is geen leesbare back-up van de Hall Of Fame.**"
		};
	}

	private static string Reason(HofBackup backup)
	{
		return backup.Reason switch
		{
			HofBackup.DailyReason => "dagelijkse back-up",
			HofBackup.TierMoveReason => "gemaakt vóór het automatisch verplaatsen van tanks",
			_ => $"gemaakt vóór `{backup.Reason}`"
		};
	}

	private static void AppendRecentBackups(StringBuilder sb, HofBackupResult restore)
	{
		if (restore.RecentBackups.Count > 1)
		{
			sb.AppendLine("De laatste back-ups (kies een andere met `nlbe restorehof <nummer>`):");
			HofMigrationText.AppendList(sb, restore.RecentBackups.Select((backup, index) =>
				$"{index + 1}. {backup.Created.ToLocalTime():dd-MM-yyyy HH:mm}, {Reason(backup)}{(backup == restore.Backup ? " ← deze" : string.Empty)}"));
		}
	}

	public static void AppendEntries(StringBuilder sb, string header, List<TankHof> entries, int maxItems = HofMigrationText.MaxListedItems)
	{
		if (entries.Count > 0)
		{
			sb.AppendLine(header);
			HofMigrationText.AppendList(sb, entries.Select(entry =>
				$"- {entry.Speler.EscapeUserText().AdaptToChat()}: {entry.Tank} (tier {TierText.ToRoman(entry.Tier)}), {entry.Damage} dmg"), maxItems);
		}
	}

	private static void AppendSkipped(StringBuilder sb, HofUpdateResult update)
	{
		if (update.NotRenamed.Count > 0)
		{
			sb.AppendLine("Deze houden hun oude naam, omdat een ander bericht van de tier de nieuwe naam al heeft:");
			HofMigrationText.AppendList(sb, update.NotRenamed.Select(rename => $"- {TierText.Format(rename.Tier)}: {rename.OldName}"));
		}

		if (update.Failed > 0)
		{
			sb.AppendLine($"{update.Failed} bericht(en) konden niet gelezen worden en blijven zoals ze zijn (zie het log).");
		}
	}
}
