namespace NLBE_Bot.Helpers;

using NLBE_Bot.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

/// <summary>
/// The messages in Bot Notifications about tanks of the Hall of Fame that the game moved to another tier. Each is divided over as
/// many messages as it needs, and is empty when there is nothing to tell.
/// </summary>
internal static class HofTierText
{
	/// <summary>
	/// What changed in the Hall of Fame: the tanks that moved and the scores that are gone.
	/// </summary>
	public static IReadOnlyList<string> Moved(HofTierCheckResult result)
	{
		if (result.Moves.Count == 0 && result.DroppedEntries.Count == 0)
		{
			return [];
		}

		StringBuilder sb = new();
		if (result.Moves.Count > 0)
		{
			sb.AppendLine("**Hall Of Fame: tanks naar hun nieuwe tier verplaatst**");
			sb.AppendLine("Deze tanks hebben in het spel een andere tier gekregen:");
			AppendMoves(sb, result.Moves);
		}
		else
		{
			sb.AppendLine("**Hall Of Fame: scores vervallen bij het verplaatsen van een tank**");
		}

		HofUpdateText.AppendEntries(sb, $"Een tank houdt de beste {Constants.HOF_AMOUNT_PER_TANK} scores, dus deze zijn vervallen:", result.DroppedEntries, int.MaxValue);
		sb.AppendLine("Eerst is een back-up gemaakt; `nlbe restorehof` toont die.");
		return HofUpdateText.ToMessages(sb.ToString());
	}

	/// <summary>
	/// The tanks that a moderator has to check, and why the bot did not move them.
	/// </summary>
	public static IReadOnlyList<string> NotMoved(HofTierCheckResult result, int maxTanks)
	{
		if (result.NotMoved.Count == 0 || result.Status == HofTierCheckStatus.BackupFailed)
		{
			return [];
		}

		StringBuilder sb = new();
		sb.AppendLine(result.Status == HofTierCheckStatus.Checked
			? "**Hall Of Fame: de tier van deze tanks is niet zeker**"
			: "**Hall Of Fame: deze tanks staan niet in hun huidige tier**");
		sb.AppendLine(result.Status switch
		{
			HofTierCheckStatus.TooManyTanks => $"Het zijn er meer dan {maxTanks}, dus de bot heeft niets verplaatst. Controleer de lijst en voer `nlbe updatehof` uit; dat toont eerst een voorbeeld.",
			HofTierCheckStatus.ForeignMessages => "De bot heeft niets verplaatst, omdat een deel van de Hall Of Fame berichten niet van deze bot is. Voer eerst `nlbe migratehof` uit.",
			HofTierCheckStatus.UnreadableMessages => "De bot heeft niets verplaatst, omdat een Hall Of Fame bericht niet gelezen kon worden. Zie het log.",
			_ => "De bot heeft ze niet verplaatst, omdat Wargaming en BlitzKit niet dezelfde tier geven, of maar één van de twee de tank kent. Controleer de tier in het spel."
		});
		AppendTanks(sb, result.NotMoved);

		if (result.NotMoved.Exists(tank => !tank.HasCertainTier))
		{
			sb.AppendLine("`nlbe updatehof` gebruikt de tier van Wargaming, of die van BlitzKit als Wargaming de tank niet kent. Voer het alleen uit als die tier klopt.");
		}

		return HofUpdateText.ToMessages(sb.ToString());
	}

	/// <summary>
	/// The tanks that the bot could not move because something failed.
	/// </summary>
	public static IReadOnlyList<string> Failed(HofTierCheckResult result)
	{
		StringBuilder sb = new();

		if (result.Status == HofTierCheckStatus.BackupFailed)
		{
			sb.AppendLine("**Hall Of Fame: de back-up is mislukt, dus er is geen tank verplaatst**");
			AppendTanks(sb, result.NotMoved);
		}
		else if (result.FailedMoves.Count > 0)
		{
			sb.AppendLine("**Hall Of Fame: het verplaatsen van deze tanks is mislukt**");
			AppendMoves(sb, result.FailedMoves);
			sb.AppendLine("Hun scores staan nog in de oude tier, en misschien ook al in de nieuwe.");
		}
		else
		{
			return [];
		}

		sb.AppendLine("De bot probeert het morgen opnieuw. Zie het log.");
		return HofUpdateText.ToMessages(sb.ToString());
	}

	private static void AppendMoves(StringBuilder sb, List<HofTankMove> moves)
	{
		HofMigrationText.AppendList(sb, moves.Select(move => HofUpdateText.MoveLine(move)), int.MaxValue);
	}

	/// <summary>
	/// The tanks by name, so the same tanks always give the same text.
	/// </summary>
	private static void AppendTanks(StringBuilder sb, List<HofListedTank> tanks)
	{
		HofMigrationText.AppendList(sb, tanks.OrderBy(tank => tank.Tank, StringComparer.Ordinal).ThenBy(tank => tank.ListedTier).Select(tank => tank.HasCertainTier
			? HofUpdateText.MoveLine(new HofTankMove(tank.ListedTier, tank.CurrentTier, tank.Tank, IsMerged: false))
			: $"- {tank.Tank}: staat in {TierText.Format(tank.ListedTier)} (Wargaming: {FormatSource(tank.WargamingTier)}, BlitzKit: {FormatSource(tank.BlitzKitTier)})"), int.MaxValue);
	}

	private static string FormatSource(int? tier)
	{
		return tier is >= 1 ? TierText.Format(tier.Value) : "onbekend";
	}
}
