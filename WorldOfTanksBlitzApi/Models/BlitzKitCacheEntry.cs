namespace WorldOfTanksBlitzApi.Models;

using System;

/// <summary>
/// The kept BlitzKit tank definitions, as downloaded, and when they were saved.
/// </summary>
public sealed record BlitzKitCacheEntry(byte[] Data, DateTimeOffset SavedAt);
