namespace WorldOfTanksBlitzApi.Tests.Repositories;

using Microsoft.Extensions.Logging;
using NSubstitute;
using System;
using System.IO;
using System.Threading.Tasks;
using WorldOfTanksBlitzApi.Models;
using WorldOfTanksBlitzApi.Repositories;

[TestClass]
public class BlitzKitFileCacheTests
{
	private string _folder = null!;
	private string _path = null!;
	private ILogger<BlitzKitFileCache> _loggerMock = null!;
	private BlitzKitFileCache _cache = null!;

	[TestInitialize]
	public void Setup()
	{
		_folder = Directory.CreateTempSubdirectory("nlbe-blitzkit-").FullName;
		_path = Path.Combine(_folder, "tanks.pb");
		_loggerMock = Substitute.For<ILogger<BlitzKitFileCache>>();
		_cache = new BlitzKitFileCache(_path, _loggerMock);
	}

	[TestCleanup]
	public void Cleanup()
	{
		Directory.Delete(_folder, recursive: true);
	}

	[TestMethod]
	public void Constructor_ThrowsArgumentNullException_WhenAnyDependencyIsNull()
	{
		// Act & Assert.
		Assert.ThrowsExactly<ArgumentNullException>(() => new BlitzKitFileCache(null!, _loggerMock));
		Assert.ThrowsExactly<ArgumentNullException>(() => new BlitzKitFileCache(_path, null!));
	}

	[TestMethod]
	public async Task ReadAsync_ReturnsNull_WhenNothingWasSaved()
	{
		// Act & Assert.
		Assert.IsNull(await _cache.ReadAsync());
	}

	[TestMethod]
	public async Task ReadAsync_ReturnsTheLastSavedDefinitions_AfterARestart()
	{
		// Arrange.
		DateTime savedAt = new(2026, 12, 26, 10, 0, 0, DateTimeKind.Utc);
		await _cache.WriteAsync([1]);
		await _cache.WriteAsync([2, 3]);
		File.SetLastWriteTimeUtc(_path, savedAt);

		// Act.
		BlitzKitCacheEntry? entry = await new BlitzKitFileCache(_path, _loggerMock).ReadAsync();

		// Assert.
		Assert.IsNotNull(entry);
		CollectionAssert.AreEqual(new byte[] { 2, 3 }, entry.Data);
		Assert.AreEqual(new DateTimeOffset(savedAt), entry.SavedAt);
		Assert.HasCount(1, Directory.GetFiles(_folder));
	}

	[TestMethod]
	public async Task ReadAsync_ReturnsNullAndLogsWarning_WhenTheFileCannotBeRead()
	{
		// Arrange.
		await _cache.WriteAsync([1]);
		using FileStream locked = new(_path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

		// Act.
		BlitzKitCacheEntry? entry = await _cache.ReadAsync();

		// Assert.
		Assert.IsNull(entry);
		VerifyWarning("could not be read");
	}

	[TestMethod]
	public async Task WriteAsync_LogsWarning_WhenTheFileCannotBeWritten()
	{
		// Arrange.
		BlitzKitFileCache cache = new(Path.Combine(_folder, "missing", "tanks.pb"), _loggerMock);

		// Act.
		await cache.WriteAsync([1]);

		// Assert.
		VerifyWarning("could not be saved");
	}

	private void VerifyWarning(string text)
	{
		_loggerMock.Received(1).Log(LogLevel.Warning, Arg.Any<EventId>(), Arg.Is<object>(o => o.ToString()!.Contains(text)), Arg.Is<Exception?>(ex => ex != null), Arg.Any<Func<object, Exception?, string>>());
	}
}
