namespace WorldOfTanksBlitzApi.Tests;

using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NSubstitute;
using RichardSzalay.MockHttp;
using System;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using WorldOfTanksBlitzApi;
using WorldOfTanksBlitzApi.Exceptions;

[TestClass]
public class WotbConnectionTests
{
	public TestContext TestContext { get; set; } = null!;

	private const string ApplicationId = "test_app_id";
	private const string BaseUri = "https://api.test.com";
	private const string RelativeUrl = "endpoint";
	private const string ExpectedContent = "{ \"status\": \"ok\", \"data\": [ ] }";
	private MockHttpMessageHandler? _mockHttp;
	private HttpClient? _httpClient;
	private ILogger<WotbConnection>? _loggerMock;
	private WotbConnection? _connection;

	[TestInitialize]
	public void Setup()
	{
		_mockHttp = new();
		_httpClient = _mockHttp.ToHttpClient();
		_loggerMock = Substitute.For<ILogger<WotbConnection>>();
		_connection = new(_httpClient, _loggerMock, BaseUri, ApplicationId);
	}

	[TestMethod]
	public async Task PostAsync_ReturnsContent_OnSuccess()
	{
		// Arrange.
		string expectedUrl = BaseUri.TrimEnd('/') + "/" + RelativeUrl.TrimStart('/');

		_mockHttp!.When(HttpMethod.Post, expectedUrl).Respond("application/json", ExpectedContent);

		MultipartFormDataContent form = [];
		form.Add(new StringContent("value"), "key");

		// Act.
		string result = await _connection!.PostAsync(RelativeUrl, form);

		// Assert.
		Assert.AreEqual(ExpectedContent, result);
	}

	[TestMethod]
	public async Task PostAsync_ThrowsInternalServerErrorException_OnServerError()
	{
		// Arrange.
		string expectedUrl = BaseUri.TrimEnd('/') + "/" + RelativeUrl.TrimStart('/');

		_mockHttp!.When(HttpMethod.Post, expectedUrl).Respond(HttpStatusCode.InternalServerError);

		MultipartFormDataContent form = [];
		form.Add(new StringContent("value"), "key");

		// Act & Assert.
		await Assert.ThrowsExactlyAsync<InternalServerErrorException>(async () =>
		{
			await _connection!.PostAsync(RelativeUrl, form);
		});
	}

	[TestMethod]
	public async Task PostAsync_AppendsApplicationIdToForm()
	{
		// Arrange.
		string? foundAppId = null;

		string expectedUrl = BaseUri.TrimEnd('/') + "/" + RelativeUrl.TrimStart('/');
		HttpRequestMessage? capturedRequest = null;
		_mockHttp!.When(HttpMethod.Post, expectedUrl)
				.Respond(req =>
				{
					capturedRequest = req;
					return new HttpResponseMessage
					{
						Content = new StringContent(ExpectedContent, Encoding.UTF8, "application/json")
					};
				});

		MultipartFormDataContent form = [];
		form.Add(new StringContent("value"), "key");

		// Act.
		_ = await _connection!.PostAsync(RelativeUrl, form);

		Assert.IsNotNull(capturedRequest);
		MultipartFormDataContent? formData = capturedRequest.Content as MultipartFormDataContent;
		Assert.IsNotNull(formData);

		foreach (HttpContent part in formData)
		{
			if (part is StringContent stringContent)
			{
				string value = await stringContent.ReadAsStringAsync(TestContext.CancellationToken);
				if (value == ApplicationId)
				{
					foundAppId = value;
					break;
				}
			}
		}
		Assert.AreEqual(ApplicationId, foundAppId, "application_id was not found in the form data.");
	}

	[TestMethod]
	public async Task PostAsync_ThrowsArgumentNullException_WhenFormIsNull()
	{
		// Act & Assert.
		await Assert.ThrowsExactlyAsync<ArgumentNullException>(async () =>
		{
			await _connection!.PostAsync(RelativeUrl, null!);
		});
	}

	[TestMethod]
	[DataRow("INVALID_APPLICATION_ID")]
	[DataRow("INVALID_IP_ADDRESS")]
	[DataRow("APPLICATION_IS_BLOCKED")]
	public async Task PostAsync_ThrowsUnauthorizedAccessException_OnInvalidApplicationId(string errorMessage)
	{
		// Arrange.
		string expectedUrl = BaseUri.TrimEnd('/') + "/" + RelativeUrl.TrimStart('/');
		string errorJson = $$"""
		{
		  "status": "error",
		  "error": {
			"code": 407,
			"message": "{{errorMessage}}",
			"field": "application_id",
			"value": "test_app_id"
		  }
		}
		""";

		_mockHttp!.When(HttpMethod.Post, expectedUrl).Respond("application/json", errorJson);

		MultipartFormDataContent form = [];
		form.Add(new StringContent("value"), "key");

		// Act & Assert.
		UnauthorizedAccessException ex = await Assert.ThrowsExactlyAsync<UnauthorizedAccessException>(async () =>
		{
			await _connection!.PostAsync(RelativeUrl, form);
		});

		Assert.AreEqual(errorMessage, ex.Message);
	}

	[TestMethod]
	public async Task PostAsync_Retries_OnRateLimitExceeded()
	{
		// Arrange.
		string expectedUrl = BaseUri.TrimEnd('/') + "/" + RelativeUrl.TrimStart('/');
		string rateLimitJson = """
		{
			"status": "error",
			"error": {
				"code": 407,
				"message": "REQUEST_LIMIT_EXCEEDED",
				"field": "application_id",
				"value": null
			}
		}
		""";

		int retryCount = 3;
		_connection = new(_httpClient!, _loggerMock!, BaseUri, ApplicationId, maxRetries: retryCount);

		int callCount = 0;
		_mockHttp!.When(HttpMethod.Post, expectedUrl)
			.Respond(req =>
			{
				callCount++;
				return new HttpResponseMessage
				{
					Content = new StringContent(rateLimitJson),
					StatusCode = HttpStatusCode.OK
				};
			});

		MultipartFormDataContent form = [];
		form.Add(new StringContent("value"), "key");

		// Act & Assert.
		await Assert.ThrowsExactlyAsync<TimeoutException>(async () =>
		{
			await _connection!.PostAsync(RelativeUrl, form);
		});

		Assert.AreEqual(retryCount, callCount, "Expected retry count not met.");
	}

	[TestMethod]
	public async Task PostAsync_LogsBackoffDelay_OnRateLimitExceeded()
	{
		// Arrange.
		string expectedUrl = BaseUri.TrimEnd('/') + "/" + RelativeUrl.TrimStart('/');
		string errorJson = """
		{
			"status": "error",
			"error": {
				"code": 407,
				"message": "REQUEST_LIMIT_EXCEEDED",
				"field": "application_id",
				"value": null
			}
		}
		""";

		TimeSpan? capturedDelay = null;
		Task fakeDelay(TimeSpan delay)
		{
			capturedDelay = delay;
			return Task.CompletedTask;
		}

		_connection = new(_httpClient!, _loggerMock!, BaseUri, ApplicationId, maxRetries: 1, delayFunc: fakeDelay);

		_mockHttp!.When(HttpMethod.Post, expectedUrl).Respond("application/json", errorJson);

		MultipartFormDataContent form = [];
		form.Add(new StringContent("value"), "key");

		// Act & Assert.
		await Assert.ThrowsExactlyAsync<TimeoutException>(async () =>
		{
			await _connection!.PostAsync(RelativeUrl, form);
		});
		Assert.IsNotNull(capturedDelay, "Backoff delay was not triggered.");
		_loggerMock!.Received().Log(
			LogLevel.Debug,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains("Rate limit exceeded")),
			null,
			Arg.Any<Func<object, Exception?, string>>()
		);
	}

	[TestMethod]
	public async Task PostAsync_UsesExponentialBackoff_OnMultipleRateLimitResponses()
	{
		// Arrange
		string expectedUrl = BaseUri.TrimEnd('/') + "/" + RelativeUrl.TrimStart('/');
		string errorJson = """
		{
			"status": "error",
			"error": {
				"code": 407,
				"message": "REQUEST_LIMIT_EXCEEDED",
				"field": "application_id",
				"value": null
			}
		}
		""";

		List<TimeSpan> delays = [];
		Task fakeDelay(TimeSpan delay)
		{
			delays.Add(delay);
			return Task.CompletedTask;
		}

		int maxRetries = 4;
		_loggerMock = Substitute.For<ILogger<WotbConnection>>();
		_connection = new(_httpClient!, _loggerMock, BaseUri, ApplicationId, maxRetries, fakeDelay);

		_mockHttp!.When(HttpMethod.Post, expectedUrl).Respond("application/json", errorJson);

		MultipartFormDataContent form = [];
		form.Add(new StringContent("value"), "key");

		// Act & Assert.
		await Assert.ThrowsExactlyAsync<TimeoutException>(async () =>
		{
			await _connection!.PostAsync(RelativeUrl, form);
		});

		Assert.IsNotEmpty(delays, "No delays were recorded. Retry logic may not have been triggered.");
		Assert.HasCount(maxRetries, delays, "Unexpected number of backoff attempts.");

		// Verify exponential growth pattern
		for (int i = 0; i < delays.Count; i++)
		{
			double maxExpectedSeconds = 0.5 * Math.Pow(2, i);
			Assert.IsGreaterThanOrEqualTo(0d, delays[i].TotalSeconds, $"Delay at attempt {i} was negative.");
			Assert.IsLessThanOrEqualTo(maxExpectedSeconds, delays[i].TotalSeconds,
				$"Delay at attempt {i} ({delays[i].TotalSeconds:F2}s) exceeded max expected ({maxExpectedSeconds:F2}s).");
		}

		// Print delays for visual inspection.
		foreach ((TimeSpan delay, int i) in delays.Select((d, i) => (d, i)))
		{
			double maxExpected = 0.5 * Math.Pow(2, i);
			Console.WriteLine($"Attempt {i}: Delay = {delay.TotalSeconds:F3}s (Max Expected: {maxExpected:F3}s)");
		}
	}
	[TestMethod]
	public async Task PostAsync_StopsRetrying_AfterSuccessfulResponse()
	{
		// Arrange.
		string expectedUrl = BaseUri.TrimEnd('/') + "/" + RelativeUrl.TrimStart('/');
		string rateLimitJson = """
		{
			"status": "error",
			"error": {
				"code": 407,
				"message": "REQUEST_LIMIT_EXCEEDED",
				"field": "application_id",
				"value": null
			}
		}
		""";

		string successJson = """
		{
			"status": "ok",
			"data": []
		}
		""";

		int failAttempts = 2;
		int totalCalls = 0;

		_mockHttp!.When(HttpMethod.Post, expectedUrl)
			.Respond(_ =>
			{
				string responseJson = totalCalls < failAttempts ? rateLimitJson : successJson;
				totalCalls++;
				return new HttpResponseMessage
				{
					Content = new StringContent(responseJson),
					StatusCode = HttpStatusCode.OK
				};
			});

		List<TimeSpan> delays = [];
		Task fakeDelay(TimeSpan delay)
		{
			delays.Add(delay);
			return Task.CompletedTask;
		}

		_loggerMock = Substitute.For<ILogger<WotbConnection>>();
		_connection = new(_httpClient!, _loggerMock, BaseUri, ApplicationId, maxRetries: 5, delayFunc: fakeDelay);

		MultipartFormDataContent form = [];
		form.Add(new StringContent("value"), "key");

		// Act.
		string result = await _connection!.PostAsync(RelativeUrl, form);

		// Assert.
		Assert.AreEqual(successJson, result, "Did not return expected successful response.");
		Assert.HasCount(failAttempts, delays, "Unexpected number of retries before success.");
		Assert.AreEqual(failAttempts + 1, totalCalls, "Unexpected number of total HTTP calls.");
	}

	[TestMethod]
	public async Task PostAsync_ThrowsInvalidOperationException_OnMalformedJson()
	{
		// Arrange.
		string expectedUrl = BaseUri.TrimEnd('/') + "/" + RelativeUrl.TrimStart('/');
		string malformedJson = "{ \"status\": \"ok\", \"data\": [ "; // Incomplete JSON

		_mockHttp!.When(HttpMethod.Post, expectedUrl).Respond("application/json", malformedJson);

		MultipartFormDataContent form = [];
		form.Add(new StringContent("value"), "key");

		// Act & Assert.
		InvalidOperationException ex = await Assert.ThrowsExactlyAsync<InvalidOperationException>(async () =>
		{
			await _connection!.PostAsync(RelativeUrl, form);
		});

		Assert.AreEqual("Failed to parse API response.", ex.Message);
	}

	[TestMethod]
	[DataRow(407, "%FIELD%_LIST_LIMIT_EXCEEDED")]
	[DataRow(504, "SOURCE_NOT_AVAILABLE")]
	public async Task PostAsync_ThrowsWotbApiException_OnUndefinedErrorCode(int errorCode, string message)
	{
		// Arrange.
		string expectedUrl = BaseUri.TrimEnd('/') + "/" + RelativeUrl.TrimStart('/');
		string errorJson = $$"""
		{
			"status": "error",
			"error": {
				"code": {{errorCode}},
				"message": "{{message}}",
				"field": "application_id",
				"value": null
			}
		}
		""";

		_mockHttp!.When(HttpMethod.Post, expectedUrl).Respond("application/json", errorJson);

		MultipartFormDataContent form = [];
		form.Add(new StringContent("value"), "key");

		// Act & Assert.
		WotbApiException ex = await Assert.ThrowsExactlyAsync<WotbApiException>(async () =>
		{
			await _connection!.PostAsync(RelativeUrl, form);
		});

		Assert.AreEqual($"API error {errorCode}: {message}", ex.Message);
		Assert.AreEqual(errorCode, ex.Code);
		Assert.AreEqual(message, ex.Error);
		Assert.IsFalse(ex.IsInvalidSearchTerm);
	}

	[TestMethod]
	[DataRow("INVALID_SEARCH")]
	[DataRow("NOT_ENOUGH_SEARCH_LENGTH")]
	[DataRow("SEARCH_NOT_SPECIFIED")]
	[DataRow("SEARCH_LIST_LIMIT_EXCEEDED")]
	public async Task PostAsync_LogsDebugAndThrowsInvalidSearchTerm_WhenTheSearchTermIsRefused(string message)
	{
		// Arrange.
		string errorJson = $$"""{ "status": "error", "error": { "code": 407, "message": "{{message}}" } }""";
		_mockHttp!.When(HttpMethod.Post, $"{BaseUri}/{RelativeUrl}").Respond("application/json", errorJson);

		// Act.
		WotbApiException ex = await Assert.ThrowsExactlyAsync<WotbApiException>(() => _connection!.PostAsync(RelativeUrl, []));

		// Assert.
		Assert.IsTrue(ex.IsInvalidSearchTerm);
		_loggerMock!.Received(1).Log(
			LogLevel.Debug,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains($"refused the search term: {message}")),
			null,
			Arg.Any<Func<object, Exception?, string>>());
		_loggerMock!.DidNotReceive().Log(
			LogLevel.Warning,
			Arg.Any<EventId>(),
			Arg.Any<object>(),
			Arg.Any<Exception?>(),
			Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public void Constructor_ThrowsArgumentNullException_WhenAnyDependencyIsNull()
	{
		// Act & Assert.
		Assert.ThrowsExactly<ArgumentNullException>(() =>
			  new WotbConnection(null!, _loggerMock!, BaseUri!, ApplicationId!));
		Assert.ThrowsExactly<ArgumentNullException>(() =>
			  new WotbConnection(_httpClient!, null!, BaseUri!, ApplicationId!));
		Assert.ThrowsExactly<ArgumentNullException>(() =>
			  new WotbConnection(_httpClient!, _loggerMock!, null!, ApplicationId!));
		Assert.ThrowsExactly<ArgumentNullException>(() =>
			  new WotbConnection(_httpClient!, _loggerMock!, BaseUri!, null!));
	}
	[TestMethod]
	public async Task PostAsync_LogsWarningWithStatus_OnServerError()
	{
		// Arrange.
		_mockHttp!.When(HttpMethod.Post, $"{BaseUri}/{RelativeUrl}").Respond(HttpStatusCode.BadGateway);
		MultipartFormDataContent form = [];

		// Act.
		InternalServerErrorException ex = await Assert.ThrowsExactlyAsync<InternalServerErrorException>(() => _connection!.PostAsync(RelativeUrl, form));

		// Assert.
		Assert.Contains("502", ex.Message);
		_loggerMock!.Received(1).Log(
			LogLevel.Warning,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains("WotB API endpoint returned 502")),
			null,
			Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task PostAsync_LogsErrorWithoutApplicationId_OnInvalidApplicationId()
	{
		// Arrange.
		string errorJson = "{ \"status\": \"error\", \"error\": { \"code\": 407, \"message\": \"INVALID_APPLICATION_ID\" } }";
		_mockHttp!.When(HttpMethod.Post, $"{BaseUri}/{RelativeUrl}").Respond("application/json", errorJson);
		MultipartFormDataContent form = [];

		// Act.
		await Assert.ThrowsExactlyAsync<UnauthorizedAccessException>(() => _connection!.PostAsync(RelativeUrl, form));

		// Assert.
		_loggerMock!.Received(1).Log(
			LogLevel.Error,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains("refused the request: INVALID_APPLICATION_ID") && !o.ToString()!.Contains(ApplicationId)),
			null,
			Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task PostAsync_LogsWarning_OnOtherApiError()
	{
		// Arrange.
		string errorJson = "{ \"status\": \"error\", \"error\": { \"code\": 402, \"message\": \"ACCOUNT_ID_NOT_SPECIFIED\" } }";
		_mockHttp!.When(HttpMethod.Post, $"{BaseUri}/{RelativeUrl}").Respond("application/json", errorJson);
		MultipartFormDataContent form = [];

		// Act.
		WotbApiException ex = await Assert.ThrowsExactlyAsync<WotbApiException>(() => _connection!.PostAsync(RelativeUrl, form));

		// Assert.
		Assert.AreEqual("API error 402: ACCOUNT_ID_NOT_SPECIFIED", ex.Message);
		_loggerMock!.Received(1).Log(
			LogLevel.Warning,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains("returned error 402: ACCOUNT_ID_NOT_SPECIFIED")),
			null,
			Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task PostAsync_LogsTruncatedContentAndKeepsInnerException_OnInvalidJson()
	{
		// Arrange.
		string content = "<html>" + new string('x', 500);
		_mockHttp!.When(HttpMethod.Post, $"{BaseUri}/{RelativeUrl}").Respond("text/html", content);
		MultipartFormDataContent form = [];

		// Act.
		InvalidOperationException ex = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => _connection!.PostAsync(RelativeUrl, form));

		// Assert.
		Assert.IsNotNull(ex.InnerException);
		_loggerMock!.Received(1).Log(
			LogLevel.Warning,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains("not JSON") && o.ToString()!.Length < 400),
			Arg.Any<JsonException>(),
			Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task PostAsync_LogsWarning_WhenStillRateLimitedAfterMaxRetries()
	{
		// Arrange.
		string errorJson = "{ \"status\": \"error\", \"error\": { \"code\": 407, \"message\": \"REQUEST_LIMIT_EXCEEDED\" } }";
		_connection = new(_httpClient!, _loggerMock!, BaseUri, ApplicationId, maxRetries: 2, delayFunc: _ => Task.CompletedTask);
		_mockHttp!.When(HttpMethod.Post, $"{BaseUri}/{RelativeUrl}").Respond("application/json", errorJson);
		MultipartFormDataContent form = [];

		// Act.
		await Assert.ThrowsExactlyAsync<TimeoutException>(() => _connection!.PostAsync(RelativeUrl, form));

		// Assert.
		_loggerMock!.Received(1).Log(
			LogLevel.Warning,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains("still rate limited after 2 attempts")),
			null,
			Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task PostAsync_LogsDebugWithoutQueryString_OnSuccess()
	{
		// Arrange.
		_mockHttp!.When(HttpMethod.Post, $"{BaseUri}/{RelativeUrl}").Respond("application/json", ExpectedContent);
		MultipartFormDataContent form = [];

		// Act.
		await _connection!.PostAsync(RelativeUrl, form);

		// Assert.
		_loggerMock!.Received(1).Log(
			LogLevel.Debug,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains("WotB API endpoint answered in") && !o.ToString()!.Contains(ApplicationId)),
			null,
			Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	[DataRow("{ \"status\": \"error\" }", DisplayName = "No error object")]
	[DataRow("{ \"status\": \"error\", \"error\": \"REQUEST_LIMIT_EXCEEDED\" }", DisplayName = "Error is not an object")]
	[DataRow("{ \"status\": \"error\", \"error\": { \"message\": \"SOMETHING\" } }", DisplayName = "No error code")]
	[DataRow("{ \"status\": \"error\", \"error\": { \"code\": \"407\" } }", DisplayName = "Error code is not a number")]
	[DataRow("{ \"status\": \"error\", \"error\": { \"code\": 4.5 } }", DisplayName = "Error code is not an integer")]
	public async Task PostAsync_LogsWarningAndThrowsInvalidOperationException_WhenTheErrorHasNoCode(string errorJson)
	{
		// Arrange.
		_mockHttp!.When(HttpMethod.Post, $"{BaseUri}/{RelativeUrl}").Respond("application/json", errorJson);

		// Act.
		InvalidOperationException ex = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => _connection!.PostAsync(RelativeUrl, []));

		// Assert.
		Assert.AreEqual("API error without an error code.", ex.Message);
		_loggerMock!.Received(1).Log(
			LogLevel.Warning,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()! == "WotB API endpoint returned status error without an error code."),
			null,
			Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	[DataRow("{ \"status\": \"error\", \"error\": { \"code\": 500 } }", DisplayName = "No message")]
	[DataRow("{ \"status\": \"error\", \"error\": { \"code\": 500, \"message\": 1 } }", DisplayName = "Message is not a string")]
	public async Task PostAsync_ThrowsWotbApiException_WhenTheErrorHasNoMessage(string errorJson)
	{
		// Arrange.
		_mockHttp!.When(HttpMethod.Post, $"{BaseUri}/{RelativeUrl}").Respond("application/json", errorJson);

		// Act.
		WotbApiException ex = await Assert.ThrowsExactlyAsync<WotbApiException>(() => _connection!.PostAsync(RelativeUrl, []));

		// Assert.
		Assert.AreEqual("API error 500: ", ex.Message);
	}

	[TestMethod]
	public async Task PostAsync_LogsWarningWithoutQueryAndRethrows_WhenTheRequestFails()
	{
		// Arrange.
		HttpRequestException failure = new("Connection refused");
		_mockHttp!.When(HttpMethod.Post, $"{BaseUri}/{RelativeUrl}").Throw(failure);

		// Act.
		HttpRequestException ex = await Assert.ThrowsExactlyAsync<HttpRequestException>(() => _connection!.PostAsync(RelativeUrl + "?search=secret", []));

		// Assert.
		VerifyNotReached(failure, ex);
	}

	[TestMethod]
	public async Task PostAsync_LogsWarningAndRethrows_WhenTheRequestTimesOut()
	{
		// Arrange.
		TaskCanceledException timeout = new("The request timed out.");
		_mockHttp!.When(HttpMethod.Post, $"{BaseUri}/{RelativeUrl}").Throw(timeout);

		// Act.
		TaskCanceledException ex = await Assert.ThrowsExactlyAsync<TaskCanceledException>(() => _connection!.PostAsync(RelativeUrl, []));

		// Assert.
		VerifyNotReached(timeout, ex);
	}

	private static void VerifyNotReached(Exception original, Exception thrown)
	{
		Assert.AreSame(original, thrown.InnerException);
		Assert.StartsWith("WotB API endpoint could not be reached after ", thrown.Message);
		Assert.EndsWith(" ms.", thrown.Message);
	}
}
