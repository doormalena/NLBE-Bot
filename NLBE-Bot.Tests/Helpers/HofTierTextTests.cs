namespace NLBE_Bot.Tests.Helpers;

using NLBE_Bot.Helpers;
using NLBE_Bot.Models;
using System;
using System.Collections.Generic;
using System.Linq;

[TestClass]
public class HofTierTextTests
{
	private static readonly HofListedTank Certain = new("T-34-3", 8, 9, 9);
	private static readonly HofListedTank Different = new("Kpz 70", 9, 9, 10);
	private static readonly HofListedTank OnlyInBlitzKit = new("Lion", 7, null, 8);

	[TestMethod]
	public void Texts_AreEmpty_WhenThereIsNothingToTell()
	{
		// Arrange.
		HofTierCheckResult result = new();

		// Act & Assert.
		Assert.IsEmpty(HofTierText.Moved(result));
		Assert.IsEmpty(HofTierText.NotMoved(result, 5));
		Assert.IsEmpty(HofTierText.Failed(result));
	}

	[TestMethod]
	public void Moved_ListsEveryTankAndScore_OverSeveralMessages()
	{
		// Arrange.
		HofTierCheckResult result = new();
		result.Moves.AddRange(Enumerable.Range(1, 60).Select(i => new HofTankMove(8, 9, $"A tank with a long name {i}", IsMerged: false)));
		result.DroppedEntries.AddRange(Enumerable.Range(1, 30).Select(i => new TankHof("https://example.com/a", $"Player_{i}", "T-34-3", 1000 + i, 8)));

		// Act.
		IReadOnlyList<string> messages = HofTierText.Moved(result);

		// Assert.
		string all = string.Join('\n', messages);
		Assert.IsGreaterThan(1, messages.Count);
		Assert.IsTrue(messages.All(message => message.Length <= 2000));
		Assert.IsTrue(result.Moves.TrueForAll(move => all.Contains($"- {move.Tank}: Tier VIII → Tier IX")));
		Assert.IsTrue(result.DroppedEntries.TrueForAll(entry => all.Contains($"T-34-3 (tier VIII), {entry.Damage} dmg")));
	}

	[TestMethod]
	public void Moved_TellsAboutDroppedScores_WhenTheMoveIsNotCompleteYet()
	{
		// Arrange.
		HofTierCheckResult result = new()
		{
			FailedMoves = [new(8, 9, "T-34-3", IsMerged: true)],
			DroppedEntries = [new TankHof("https://example.com/a", "Erin", "T-34-3", 1000, 9)]
		};

		// Act.
		string text = HofTierText.Moved(result).Single();

		// Assert.
		Assert.Contains("- Erin: T-34-3 (tier IX), 1000 dmg", text);
		Assert.DoesNotContain("→", text);
	}

	[TestMethod]
	public void NotMoved_ShowsTheTierOfEachSource_WhenTheTierIsNotCertain()
	{
		// Act.
		string text = HofTierText.NotMoved(new HofTierCheckResult { NotMoved = [OnlyInBlitzKit, Different] }, 5).Single();
		string otherOrder = HofTierText.NotMoved(new HofTierCheckResult { NotMoved = [Different, OnlyInBlitzKit] }, 5).Single();

		// Assert.
		Assert.Contains("- Kpz 70: staat in Tier IX (Wargaming: Tier IX, BlitzKit: Tier X)", text);
		Assert.Contains("- Lion: staat in Tier VII (Wargaming: onbekend, BlitzKit: Tier VIII)", text);
		Assert.Contains("`nlbe updatehof`", text);
		Assert.AreEqual(text, otherOrder, "Another order is not a new situation.");
	}

	[TestMethod]
	[DataRow(HofTierCheckStatus.TooManyTanks, "meer dan 5", "`nlbe updatehof`")]
	[DataRow(HofTierCheckStatus.ForeignMessages, "niet van deze bot", "`nlbe migratehof`")]
	[DataRow(HofTierCheckStatus.UnreadableMessages, "niet gelezen", "log")]
	public void NotMoved_TellsWhyNothingWasMovedAndWhatToDo(object status, string reason, string action)
	{
		// Act.
		HofTierCheckResult result = new()
		{
			Status = (HofTierCheckStatus) status,
			NotMoved = [Certain, Different]
		};
		string text = HofTierText.NotMoved(result, 5).Single();

		// Assert.
		Assert.Contains(reason, text);
		Assert.Contains(action, text);
		Assert.Contains("- T-34-3: Tier VIII → Tier IX", text);
		Assert.Contains("- Kpz 70: staat in Tier IX", text);
		Assert.IsEmpty(HofTierText.Failed(result));
	}

	[TestMethod]
	public void Failed_TellsWhichTanksAreNotMoved()
	{
		// Arrange.
		HofTierCheckResult backup = new()
		{
			Status = HofTierCheckStatus.BackupFailed,
			NotMoved = [Certain]
		};
		HofTierCheckResult move = new()
		{
			FailedMoves = [new(8, 9, "T-34-3", IsMerged: false)]
		};

		// Act.
		string backupText = HofTierText.Failed(backup).Single();
		string moveText = HofTierText.Failed(move).Single();

		// Assert.
		Assert.Contains("back-up", backupText);
		Assert.Contains("- T-34-3: Tier VIII → Tier IX", backupText);
		Assert.Contains("- T-34-3: Tier VIII → Tier IX", moveText);
		Assert.IsEmpty(HofTierText.NotMoved(backup, 5), "One message is enough.");
	}

	[TestMethod]
	public void RestorePreview_NamesTheBackupBeforeAnAutomaticMove()
	{
		// Arrange.
		HofBackup backup = new(DateTimeOffset.Now, HofBackup.TierMoveReason, []);

		// Act.
		string text = HofUpdateText.RestorePreview(new HofBackupResult { Backup = backup, Messages = 1 }, 5);

		// Assert.
		Assert.Contains("(gemaakt vóór het automatisch verplaatsen van tanks)", text);
	}
}
