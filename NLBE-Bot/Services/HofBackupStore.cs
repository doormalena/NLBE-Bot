namespace NLBE_Bot.Services;

using Microsoft.Extensions.Logging;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading.Tasks;

/// <summary>
/// Keeps every backup of the Hall of Fame as a JSON file in a folder. The file name starts with the time (UTC), so the names sort by age.
/// </summary>
internal class HofBackupStore(string folder, ILogger<HofBackupStore> logger) : IHofBackupStore
{
	internal const int MaxRecentBackups = 10;
	private const string Extension = ".json";
	private static readonly JsonSerializerOptions SerializerOptions = new()
	{
		WriteIndented = true,
		// Only read by the bot and by people, so names and emoji stay readable.
		Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
	};

	private readonly string _folder = folder ?? throw new ArgumentNullException(nameof(folder));
	private readonly ILogger<HofBackupStore> _logger = logger ?? throw new ArgumentNullException(nameof(logger));

	public async Task<bool> SaveAsync(HofBackup backup)
	{
		string path = Path.Combine(_folder, $"hof-{backup.Created.UtcDateTime:yyyyMMdd-HHmmss-fff}{Extension}");

		try
		{
			Directory.CreateDirectory(_folder);
			// Renamed when complete, so a crash never leaves half a backup.
			await File.WriteAllTextAsync(path + ".tmp", JsonSerializer.Serialize(backup, SerializerOptions));
			File.Move(path + ".tmp", path, overwrite: false);
			_logger.LogInformation("Saved a backup of {MessageCount} Hall of Fame message(s) in {Path} ({Reason}).", backup.Messages.Count, path, backup.Reason);
			return true;
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			_logger.LogError(ex, "The backup of the Hall of Fame could not be saved in {Path}.", path);
			return false;
		}
	}

	public async Task<IReadOnlyList<HofBackup>> ReadRecentAsync()
	{
		List<HofBackup> backups = [];

		foreach (string path in GetPathsNewestFirst())
		{
			if (backups.Count == MaxRecentBackups)
			{
				break;
			}

			if (await ReadAsync(path) is HofBackup backup)
			{
				backups.Add(backup);
			}
		}

		return backups;
	}

	private string[] GetPathsNewestFirst()
	{
		return Directory.Exists(_folder)
			? [.. Directory.GetFiles(_folder, "hof-*" + Extension).OrderDescending(StringComparer.Ordinal)]
			: [];
	}

	private async Task<HofBackup?> ReadAsync(string path)
	{
		try
		{
			return JsonSerializer.Deserialize<HofBackup>(await File.ReadAllTextAsync(path), SerializerOptions);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
		{
			_logger.LogError(ex, "The backup of the Hall of Fame in {Path} could not be read.", path);
			return null;
		}
	}
}
