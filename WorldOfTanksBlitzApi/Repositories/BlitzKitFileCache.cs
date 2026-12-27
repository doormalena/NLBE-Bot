namespace WorldOfTanksBlitzApi.Repositories;

using Microsoft.Extensions.Logging;
using System;
using System.IO;
using System.Threading.Tasks;
using WorldOfTanksBlitzApi.Interfaces;
using WorldOfTanksBlitzApi.Models;

/// <summary>
/// Keeps the BlitzKit tank definitions in a file. The time the file was written tells how old they are.
/// </summary>
public class BlitzKitFileCache(string path, ILogger<BlitzKitFileCache> logger) : IBlitzKitCache
{
	private readonly string _path = path ?? throw new ArgumentNullException(nameof(path));
	private readonly ILogger<BlitzKitFileCache> _logger = logger ?? throw new ArgumentNullException(nameof(logger));

	public async Task<BlitzKitCacheEntry?> ReadAsync()
	{
		try
		{
			return File.Exists(_path)
				? new BlitzKitCacheEntry(await File.ReadAllBytesAsync(_path), File.GetLastWriteTimeUtc(_path))
				: null;
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			_logger.LogWarning(ex, "The saved BlitzKit tank definitions could not be read.");
			return null;
		}
	}

	public async Task WriteAsync(byte[] data)
	{
		try
		{
			// Renamed when complete, so a crash never leaves half a file.
			string temporaryPath = _path + ".tmp";
			await File.WriteAllBytesAsync(temporaryPath, data);
			File.Move(temporaryPath, _path, overwrite: true);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			_logger.LogWarning(ex, "The BlitzKit tank definitions could not be saved; after a restart they have to be downloaded again.");
		}
	}
}
