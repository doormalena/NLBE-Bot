namespace NLBE_Bot.Tests.Helpers;

using NLBE_Bot.Helpers;
using NLBE_Bot.Models;
using System;
using System.Linq;

[TestClass]
public class HofUpdateTextTests
{
	private static readonly TankHof Entry = new("https://example.com/a", "Player_One", "Obj. 140", 2000, 10);

	[TestMethod]
	public void UpdatePreview_ShowsEveryKindOfChange_AndAsksForConfirmation()
	{
		// Arrange.
		HofUpdateResult update = new()
		{
			Messages = 3,
			Titles = 2,
			Failed = 1
		};
		update.Renames.Add(new HofTankRename(10, "Object 140", "Obj. 140", IsMerged: true));
		update.Renames.Add(new HofTankRename(8, "M26 Pershing", "Pershing", IsMerged: false));
		update.NotRenamed.Add(new HofTankRename(9, "Object 430", "Obj. 430", IsMerged: false));
		update.DoubleTanks.Add(new HofDoubleTank(6, "Jackson"));
		update.DroppedEntries.Add(Entry);

		// Act.
		string result = HofUpdateText.UpdatePreview(update, 5);

		// Assert.
		Assert.StartsWith("**Voorbeeld van `nlbe updatehof`: er is nog niets aangepast.**", result);
		Assert.Contains("(zoals Tier X): **2**", result);
		Assert.Contains("**2 hernoemen**", result);
		Assert.Contains("- Tier X: Object 140 → Obj. 140 (samengevoegd)", result);
		Assert.Contains("- Tier VIII: M26 Pershing → Pershing", result);
		Assert.Contains("**1 dubbele verwijderen**", result);
		Assert.Contains("- Tier VI: Jackson", result);
		Assert.Contains("vervallen", result);
		Assert.Contains("- Player\\_One: Obj. 140 (tier X), 2000 dmg", result);
		Assert.Contains("- Tier IX: Object 430", result);
		Assert.Contains("1 bericht(en) konden niet gelezen worden", result);
		Assert.EndsWith("Typ **ja** binnen 5 minuten om dit uit te voeren.", result);
	}

	[TestMethod]
	public void UpdateSummary_CountsTheDoubleTanks()
	{
		// Arrange.
		HofUpdateResult update = new()
		{
			Messages = 1
		};
		update.DoubleTanks.Add(new HofDoubleTank(6, "Jackson"));

		// Act & Assert.
		Assert.Contains("1 dubbele tank(s) verwijderd", HofUpdateText.UpdateSummary(update));
	}

	[TestMethod]
	public void UpdatePreview_FitsInADiscordMessage_WithManyChanges()
	{
		// Arrange.
		HofUpdateResult update = new()
		{
			Messages = 10
		};
		update.Renames.AddRange(Enumerable.Range(1, 200).Select(i => new HofTankRename(10, new string('a', 90) + i, new string('b', 90), IsMerged: false)));

		// Act.
		string result = HofUpdateText.UpdatePreview(update, 5);

		// Assert.
		Assert.IsLessThanOrEqualTo(HofMigrationText.MaxMessageLength, result.Length);
		Assert.EndsWith("Typ **ja** binnen 5 minuten om dit uit te voeren.", result);
	}

	[TestMethod]
	public void RestorePreview_WarnsForTheEntriesThatDisappear()
	{
		// Arrange.
		HofBackupResult restore = new()
		{
			Backup = new HofBackup(DateTimeOffset.Now, "nlbe updatehof", []),
			Messages = 4
		};
		restore.LostEntries.Add(Entry);

		// Act.
		string result = HofUpdateText.RestorePreview(restore, 5);

		// Assert.
		Assert.Contains("(gemaakt vóór `nlbe updatehof`) wordt teruggezet: 4 tier-bericht(en) veranderen", result);
		Assert.Contains("- Player\\_One: Obj. 140 (tier X), 2000 dmg", result);
	}

	[TestMethod]
	public void RestorePreview_ListsTheRecentBackups_WithTheirNumber()
	{
		// Arrange.
		HofBackup daily = new(DateTimeOffset.Now, HofBackup.DailyReason, []);
		HofBackup reset = new(DateTimeOffset.Now.AddDays(-1), "nlbe resethof", []);

		// Act.
		string result = HofUpdateText.RestorePreview(new HofBackupResult { Backup = reset, Messages = 1, RecentBackups = [daily, reset] }, 5);

		// Assert.
		Assert.Contains($"1. {daily.Created:dd-MM-yyyy HH:mm}, dagelijkse back-up\n", result.Replace("\r", string.Empty));
		Assert.Contains($"2. {reset.Created:dd-MM-yyyy HH:mm}, gemaakt vóór `nlbe resethof` ← deze", result);
	}

	[TestMethod]
	[DataRow(0, "Mislukt: 0.")]
	[DataRow(2, "Mislukt: 2 (zie het log).")]
	public void Summaries_PointToTheLog_OnlyWhenSomethingFailed(int failed, string expected)
	{
		// Act & Assert.
		Assert.Contains(expected, HofUpdateText.UpdateSummary(new HofUpdateResult { Failed = failed }));
		Assert.Contains(expected, HofUpdateText.RestoreSummary(new HofBackupResult { Backup = new HofBackup(DateTimeOffset.Now, "x", []), Failed = failed }));
	}

	[TestMethod]
	[DataRow(HofUpdateProblem.ChannelMissing, "kanaal")]
	[DataRow(HofUpdateProblem.ForeignMessages, "nlbe migratehof")]
	[DataRow(HofUpdateProblem.TanksUnknown, "lijst met tanks")]
	[DataRow(HofUpdateProblem.UnknownBackup, "met dat nummer")]
	[DataRow(HofUpdateProblem.NoBackup, "geen leesbare back-up")]
	public void Problem_SaysWhatIsWrong(object problem, string expected)
	{
		// Act & Assert.
		Assert.Contains(expected, HofUpdateText.Problem((HofUpdateProblem) problem));
	}
}
