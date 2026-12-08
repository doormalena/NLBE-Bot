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
	/// <param name="relativeUrl">The URL relative to the base URI. It is logged, so it must not contain secrets.</param>
	public Task<string> GetAsync(string relativeUrl);
}
