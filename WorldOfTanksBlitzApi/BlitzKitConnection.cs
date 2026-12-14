namespace WorldOfTanksBlitzApi;

using Microsoft.Extensions.Logging;
using System;
using System.Net.Http;
using System.Threading.Tasks;
using WorldOfTanksBlitzApi.Interfaces;
using WorldOfTanksBlitzApi.Tools;

public class BlitzKitConnection(HttpClient client,
								ILogger<BlitzKitConnection> logger,
								string baseUri) : IBlitzKitConnection
{
	private readonly HttpClient _httpClient = client ?? throw new ArgumentNullException(nameof(client));
	private readonly ILogger<BlitzKitConnection> _logger = logger ?? throw new ArgumentNullException(nameof(logger));
	private readonly string _baseUri = baseUri ?? throw new ArgumentNullException(nameof(baseUri));

	public Task<byte[]> GetBytesAsync(string description, string relativeUrl)
	{
		return HttpGetRequest.SendAsync(_httpClient, _logger, "BlitzKit", _baseUri, description, relativeUrl, content => content.ReadAsByteArrayAsync());
	}
}
