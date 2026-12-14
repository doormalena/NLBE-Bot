namespace WorldOfTanksBlitzApi.Exceptions;

using System;
using System.Collections.Generic;

/// <summary>
/// An error the WotB API answered with, such as <c>407 INVALID_SEARCH</c>. Derives from <see cref="InvalidOperationException"/>,
/// which callers caught before this type existed.
/// </summary>
public class WotbApiException(int code, string? error) : InvalidOperationException($"API error {code}: {error}")
{
	/// <summary>
	/// The errors for a search term that can't be a name, for example one that is too short or has characters a name can't have.
	/// </summary>
	private static readonly HashSet<string> SearchTermErrors = ["INVALID_SEARCH", "NOT_ENOUGH_SEARCH_LENGTH", "SEARCH_NOT_SPECIFIED", "SEARCH_LIST_LIMIT_EXCEEDED"];

	/// <summary>
	/// The error code, such as 407.
	/// </summary>
	public int Code { get; } = code;

	/// <summary>
	/// The error message, such as <c>INVALID_SEARCH</c>; <c>null</c> when the API gave none.
	/// </summary>
	public string? Error { get; } = error;

	/// <summary>
	/// Whether the API refused the search term itself: no name matches it, so a search can treat it as no results.
	/// </summary>
	public bool IsInvalidSearchTerm => IsInvalidSearchTermError(Error);

	internal static bool IsInvalidSearchTermError(string? error)
	{
		return error != null && SearchTermErrors.Contains(error);
	}
}
