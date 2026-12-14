namespace WorldOfTanksBlitzApi.Interfaces;

using System.Threading.Tasks;

/// <summary>
/// Sends requests to BlitzKit (blitzkit.app), a third-party site that publishes the WotB game data it extracts.
/// </summary>
public interface IBlitzKitConnection
{
	/// <summary>
	/// Sends a GET request and returns the response body.
	/// </summary>
	/// <param name="description">A fixed description of the request (e.g. "tank definitions"), used in logs and exception messages.</param>
	/// <param name="relativeUrl">The URL relative to the base URI.</param>
	public Task<byte[]> GetBytesAsync(string description, string relativeUrl);
}
