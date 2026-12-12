namespace NLBE_Bot.Helpers;

using Microsoft.Extensions.Logging;
using Newtonsoft.Json;
using NLBE_Bot.Interfaces;
using System;
using System.Net.Http;
using System.Threading.Tasks;

public class PublicIpAddress(HttpClient client, ILogger<PublicIpAddress> logger) : IPublicIpAddress
{
#pragma warning disable S1075 // URIs should not be hardcoded
	private const string ApiUrl = "https://api.ipify.org?format=json";
#pragma warning restore S1075 // URIs should not be hardcoded

	private readonly HttpClient _client = client ?? throw new ArgumentNullException(nameof(client));
	private readonly ILogger<PublicIpAddress> _logger = logger ?? throw new ArgumentNullException(nameof(logger));

	/// <summary>
	/// Returns the public IP address, or an empty string when it could not be retrieved (the error is logged).
	/// </summary>
	public async Task<string> GetPublicIpAddressAsync()
	{
		try
		{
			string response = await _client.GetStringAsync(ApiUrl);
			IpResponse? ipResponse = JsonConvert.DeserializeObject<IpResponse>(response);
			return ipResponse?.Ip ?? string.Empty;
		}
		catch (Exception ex)
		{
			_logger.LogWarning(ex, "Could not retrieve the public IP address.");
			return string.Empty;
		}
	}

	public class IpResponse
	{
		public string? Ip
		{
			get; set;
		}
	}
}
