namespace WorldOfTanksBlitzApi.Interfaces;

using System.Threading.Tasks;

/// <summary>
/// Sends requests to the Blitzstars API (blitzstars.com), a third-party site that keeps the statistics history of WotB players.
/// </summary>
public interface IBlitzstarsConnection
{
	/// <summary>
	/// Sends a GET request and returns the response body.
	/// </summary>
	/// <param name="description">A fixed description of the request (e.g. "tank histories"), logged instead of the URL, which contains account IDs.</param>
	/// <param name="relativeUrl">The URL relative to the base URI. It is never logged.</param>
	public Task<string> GetAsync(string description, string relativeUrl);
}
