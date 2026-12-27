namespace NLBE_Bot.Tests.Services;

using Microsoft.Extensions.Logging;
using NLBE_Bot.Models;
using NLBE_Bot.Services;
using NSubstitute;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

[TestClass]
public class HofBackupStoreTests
{
	private static readonly DateTimeOffset Created = new(2026, 12, 27, 15, 30, 0, TimeSpan.Zero);

	private string _root = null!;
	private string _folder = null!;
	private ILogger<HofBackupStore> _loggerMock = null!;
	private HofBackupStore _store = null!;

	public TestContext TestContext { get; set; } = null!;

	[TestInitialize]
	public void Setup()
	{
		_root = Directory.CreateTempSubdirectory("nlbe-hof-").FullName;
		_folder = Path.Combine(_root, "hof-backups");
		_loggerMock = Substitute.For<ILogger<HofBackupStore>>();
		_store = new HofBackupStore(_folder, _loggerMock);
	}

	[TestCleanup]
	public void Cleanup()
	{
		Directory.Delete(_root, recursive: true);
	}

	[TestMethod]
	public void Constructor_ThrowsArgumentNullException_WhenAnyDependencyIsNull()
	{
		// Act & Assert.
		Assert.ThrowsExactly<ArgumentNullException>(() => new HofBackupStore(null!, _loggerMock));
		Assert.ThrowsExactly<ArgumentNullException>(() => new HofBackupStore(_folder, null!));
	}

	[TestMethod]
	public async Task ReadRecentAsync_ReturnsTheBackupsUnchanged_NewestFirst()
	{
		// Arrange.
		HofBackup newest = CreateBackup(Created.AddMinutes(1), "Tier 9️⃣");

		// Act.
		bool savedNewest = await _store.SaveAsync(newest);
		bool savedOlder = await _store.SaveAsync(CreateBackup(Created, "Tier X"));
		IReadOnlyList<HofBackup> backups = await _store.ReadRecentAsync();

		// Assert.
		Assert.IsTrue(savedNewest);
		Assert.IsTrue(savedOlder);
		Assert.HasCount(2, backups);
		HofBackup read = backups[0];
		Assert.AreEqual(newest.Created, read.Created);
		Assert.AreEqual(newest.Reason, read.Reason);
		Assert.AreEqual(newest.Messages[0].Id, read.Messages[0].Id);
		Assert.AreEqual(newest.Messages[0].Title, read.Messages[0].Title);
		Assert.AreEqual(newest.Messages[0].Fields[0], read.Messages[0].Fields.Single());
		Assert.HasCount(2, Directory.GetFiles(_folder));
	}

	[TestMethod]
	public async Task ReadRecentAsync_ReturnsNothing_WhenThereIsNoBackup()
	{
		// Act & Assert.
		Assert.IsEmpty(await _store.ReadRecentAsync());
	}

	[TestMethod]
	public async Task ReadRecentAsync_SkipsADamagedBackupAndLogsError()
	{
		// Arrange.
		await _store.SaveAsync(CreateBackup(Created.AddDays(-1), "Tier X"));
		await File.WriteAllTextAsync(Path.Combine(_folder, "hof-20261227-153000-000.json"), "{ \"Messages\": [", TestContext.CancellationToken);

		// Act.
		IReadOnlyList<HofBackup> result = await _store.ReadRecentAsync();

		// Assert.
		Assert.AreEqual(Created.AddDays(-1), result.Single().Created);
		VerifyErrorLogged();
	}

	[TestMethod]
	public async Task ReadRecentAsync_ReturnsNoMoreThanTheMaximum()
	{
		// Arrange.
		for (int i = 0; i <= HofBackupStore.MaxRecentBackups; i++)
		{
			await _store.SaveAsync(CreateBackup(Created.AddMinutes(i), "Tier X"));
		}

		// Act.
		IReadOnlyList<HofBackup> result = await _store.ReadRecentAsync();

		// Assert.
		Assert.HasCount(HofBackupStore.MaxRecentBackups, result);
		Assert.AreEqual(Created.AddMinutes(HofBackupStore.MaxRecentBackups), result[0].Created);
	}

	[TestMethod]
	public async Task SaveAsync_ReturnsFalseAndLogsError_WhenTheFolderCannotBeMade()
	{
		// Arrange.
		await File.WriteAllTextAsync(_folder, "a file with the name of the folder", TestContext.CancellationToken);

		// Act.
		bool result = await _store.SaveAsync(CreateBackup(Created, "Tier X"));

		// Assert.
		Assert.IsFalse(result);
		VerifyErrorLogged();
	}

	private static HofBackup CreateBackup(DateTimeOffset created, string title)
	{
		return new HofBackup(created, "nlbe updatehof", [new HofBackupMessage(123456789012345678, title, string.Empty, [new HofBackupField("Obj. 140", "1. [Aliceˍ](https://example.com/a) `4000 dmg`", false)])]);
	}

	private void VerifyErrorLogged()
	{
		_loggerMock.Received(1).Log(LogLevel.Error, Arg.Any<EventId>(), Arg.Any<object>(), Arg.Any<Exception?>(), Arg.Any<Func<object, Exception?, string>>());
	}
}
