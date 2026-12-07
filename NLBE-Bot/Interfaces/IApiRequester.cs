namespace NLBE_Bot.Interfaces;

using System.Collections.Generic;
using System.Threading.Tasks;

internal interface IApiRequester
{
	/// <summary>
	/// Sends a GET request and returns the response body.
	/// </summary>
	/// <param name="description">A fixed description of the request (e.g. "Blitzstars tank histories") used in the logs instead of the URL, which can contain account IDs and the application ID.</param>
	/// <param name="url">The URL to request.</param>
	/// <param name="parameters">Headers to add to the request.</param>
	public Task<string> GetRequest(string description, string url, Dictionary<string, string>? parameters = null);
}
