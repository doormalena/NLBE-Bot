namespace WorldOfTanksBlitzApi.Repositories;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using WorldOfTanksBlitzApi;
using WorldOfTanksBlitzApi.Exceptions;
using WorldOfTanksBlitzApi.Interfaces;
using WorldOfTanksBlitzApi.Models;

public class AccountsRepository(IWotbConnection connection) : IAccountsRepository
{
	// The API refuses more accounts than this in one call.
	private const int MaxAccountsPerCall = 100;
	private readonly IWotbConnection _connection = connection ?? throw new ArgumentNullException(nameof(connection));

	/// <returns>The matching accounts; none when the API refuses the term because no player name can match it.</returns>
	public async Task<IReadOnlyList<WotbAccountListItem>> SearchByNameAsync(SearchType searchType, string term, int maxResults = 20)
	{
		string jsonText;

		try
		{
			jsonText = await SearchByName(term, searchType, maxResults);
		}
		catch (WotbApiException ex) when (ex.IsInvalidSearchTerm)
		{
			return [];
		}

		WotbAccountList? response = JsonSerializer.Deserialize<WotbAccountList>(jsonText);

		return response == null || response.Data == null ? [] : (IReadOnlyList<WotbAccountListItem>) response.Data;
	}

	public async Task<WotbAccountInfo?> GetByIdAsync(long accountId)
	{
		IReadOnlyList<WotbAccountInfo> accounts = await GetByIdsAsync([accountId]);
		return accounts.Count > 0 ? accounts[0] : null;
	}

	public async Task<IReadOnlyList<WotbAccountInfo>> GetByIdsAsync(IEnumerable<long> accountIds)
	{
		List<WotbAccountInfo> accounts = [];

		foreach (long[] ids in accountIds.Chunk(MaxAccountsPerCall))
		{
			// The API returns: { "status": "...", "data": { "account_id": { ...account fields... }, ... } }, with null for an unknown account.
			JsonNode? dataNode = JsonNode.Parse(await GetByIds(ids))?["data"];
			accounts.AddRange(ids.Select(id => dataNode?[id.ToString()]?.Deserialize<WotbAccountInfo>()).OfType<WotbAccountInfo>());
		}

		return accounts;
	}

	public async Task<IReadOnlyList<WotbTankStatistics>> GetTankStatisticsAsync(long accountId)
	{
		using MultipartFormDataContent form = [];
		form.Add(new StringContent(accountId.ToString()), "account_id");

		string json = await _connection.PostAsync("tanks/stats/", form);

		// The API returns: { "status": "...", "data": { "account_id": [ ...tank statistics... ] } }, or null for the account when it has none.
		JsonNode? statisticsNode = JsonNode.Parse(json)?["data"]?[accountId.ToString()];

		return statisticsNode is JsonArray
			? statisticsNode.Deserialize<List<WotbTankStatistics>>() ?? []
			: [];
	}

	private async Task<string> SearchByName(string searchTerm, SearchType searchType, int limit)
	{
		const string relativeUrl = "/account/list/";

		using MultipartFormDataContent form = [];
		form.Add(new StringContent(searchTerm), "search");
		form.Add(new StringContent(limit.ToString()), "limit");
		form.Add(new StringContent(searchType.ToString().ToLower()), "type");

		return await _connection.PostAsync(relativeUrl, form);
	}

	private async Task<string> GetByIds(long[] accountIds)
	{
		const string relativeUrl = "/account/info/";

		using MultipartFormDataContent form = [];
		form.Add(new StringContent(string.Join(',', accountIds)), "account_id");
		form.Add(new StringContent("statistics.rating"), "extra");

		return await _connection.PostAsync(relativeUrl, form);
	}
}
