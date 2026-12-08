namespace WorldOfTanksBlitzApi;

using Microsoft.Extensions.Logging;
using System;
using System.Net.Http;
using System.Threading.Tasks;
using WorldOfTanksBlitzApi.Interfaces;
using WorldOfTanksBlitzApi.Tools;

public class BlitzstarsConnection(HttpClient client,
								  ILogger<BlitzstarsConnection> logger,
								  string baseUri) : IBlitzstarsConnection
{
	private readonly HttpClient _httpClient = client ?? throw new ArgumentNullException(nameof(client));
	private readonly ILogger<BlitzstarsConnection> _logger = logger ?? throw new ArgumentNullException(nameof(logger));
	private readonly string _baseUri = baseUri ?? throw new ArgumentNullException(nameof(baseUri));

	public Task<string> GetAsync(string description, string relativeUrl)
	{
		return HttpGetRequest.SendAsync(_httpClient, _logger, "Blitzstars", _baseUri, description, relativeUrl, content => content.ReadAsStringAsync());
	}
}
