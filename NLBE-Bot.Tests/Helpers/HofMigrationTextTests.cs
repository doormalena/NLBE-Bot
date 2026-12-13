namespace NLBE_Bot.Tests.Helpers;

using NLBE_Bot.Helpers;
using NLBE_Bot.Models;

[TestClass]
public class HofMigrationTextTests
{
	private const string ReplayLink = "https://replays.wotinspector.com/en/view/r1";

	[TestMethod]
	[DataRow(1, 0, 0, true)]
	[DataRow(0, 1, 0, true)]
	[DataRow(0, 0, 1, true)]
	[DataRow(0, 0, 0, false)]
	public void HasChanges_IsTrue_WhenAnythingWouldBeChanged(int foreignMessages, int restored, int uploadsProcessed, bool expected)
	{
		// Arrange.
		HofMigrationPreview migration = new(4, foreignMessages);
		HofRestoreResult restore = new() { Restored = restored, UploadsProcessed = uploadsProcessed, AlreadyPresent = 3, UploadsSkipped = 2 };

		// Act.
		bool result = HofMigrationText.HasChanges(migration, restore);

		// Assert.
		Assert.AreEqual(expected, result);
	}

	[TestMethod]
	public void Preview_ListsTheEntriesAndUploads_AndAsksForConfirmation()
	{
		// Arrange.
		HofRestoreResult restore = new() { Restored = 1, AlreadyPresent = 2, NotGoodEnough = 3, Failed = 4, UploadsProcessed = 1, UploadsSkipped = 5 };
		restore.RestoredEntries.Add(new HofRestoredEntry(new TankHof(ReplayLink, "MARABUNTA_J4F", "T34", 2242, 5), 1));
		restore.MissedUploads.Add(new HofMissedUpload("uploader", new DateTimeOffset(2026, 12, 8, 20, 15, 0, TimeSpan.Zero), "battle.wotbreplay"));

		// Act.
		string result = HofMigrationText.Preview(new HofMigrationPreview(10, 10), restore, 5);

		// Assert.
		StringAssert.StartsWith(result, "**Voorbeeld van `nlbe migratehof`: er is nog niets aangepast.**");
		StringAssert.Contains(result, "10 tier-bericht(en) worden opnieuw geplaatst door deze bot (10 van een andere bot)");
		StringAssert.Contains(result, "**1 toevoegen**, 2 staan er al in, 3 niet meer goed genoeg, 4 onleesbaar.");
		StringAssert.Contains(result, "- MARABUNTA\\_J4F: T34 (tier 5), 2242 dmg → plaats 1");
		StringAssert.Contains(result, "**1 controleren**, 5 overslaan");
		StringAssert.Contains(result, "- uploader, 08-12-2026");
		StringAssert.Contains(result, "battle.wotbreplay");
		StringAssert.Contains(result, "Gemiste replays worden opnieuw ingelezen");
		StringAssert.EndsWith(result, "Typ **ja** binnen 5 minuten om dit uit te voeren.");
	}

	[TestMethod]
	public void Preview_SaysTheTierMessagesStay_WhenTheyAreAllOwn()
	{
		// Act.
		string result = HofMigrationText.Preview(new HofMigrationPreview(10, 0), new HofRestoreResult { Restored = 1 }, 5);

		// Assert.
		StringAssert.Contains(result, "alle tier-berichten zijn al van deze bot");
		Assert.DoesNotContain("opnieuw ingelezen", result);
	}

	[TestMethod]
	public void Preview_CountsTheRest_WhenThereAreMoreThanTenItems()
	{
		// Arrange.
		HofRestoreResult restore = new() { Restored = 12 };

		for (int i = 1; i <= 12; i++)
		{
			restore.RestoredEntries.Add(new HofRestoredEntry(new TankHof(ReplayLink, "Player" + i, "T34", 1000 + i, 5), 1));
		}

		// Act.
		string result = HofMigrationText.Preview(new HofMigrationPreview(10, 0), restore, 5);

		// Assert.
		StringAssert.Contains(result, "- Player10:");
		Assert.DoesNotContain("- Player11:", result);
		StringAssert.Contains(result, "- … en 2 meer.");
	}

	[TestMethod]
	public void Preview_FitsInOneDiscordMessage_AndKeepsTheConfirmation()
	{
		// Arrange.
		HofRestoreResult restore = new() { Restored = 10 };

		for (int i = 1; i <= 10; i++)
		{
			restore.RestoredEntries.Add(new HofRestoredEntry(new TankHof(ReplayLink, new string('x', 300), "T34", 1000, 5), 1));
		}

		// Act.
		string result = HofMigrationText.Preview(new HofMigrationPreview(10, 0), restore, 5);

		// Assert.
		Assert.IsLessThanOrEqualTo(HofMigrationText.MaxMessageLength, result.Length);
		StringAssert.Contains(result, "\n…\n");
		StringAssert.EndsWith(result, "Typ **ja** binnen 5 minuten om dit uit te voeren.");
	}

	[TestMethod]
	public void Summary_ReportsAllCounts()
	{
		// Arrange.
		HofRestoreResult restore = new() { Restored = 1, AlreadyPresent = 2, NotGoodEnough = 3, Failed = 4, UploadsProcessed = 5, UploadsSkipped = 6 };

		// Act.
		string result = HofMigrationText.Summary(restore);

		// Assert.
		Assert.AreEqual("**Hall Of Fame hersteld!**\n" +
						"Resultaten met een HOF-positie: 1 toegevoegd, 2 stonden er al in, 3 niet meer goed genoeg.\n" +
						"Gemiste replays: 5 gecontroleerd, 6 overgeslagen (geen NLBE-lid meer).\n" +
						"Mislukt: 4 (zie het log).", result);
	}
}
