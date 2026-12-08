namespace NLBE_Bot.Tests.Helpers;

using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NLBE_Bot.Helpers;
using NSubstitute;
using RichardSzalay.MockHttp;
using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;

[TestClass]
public class ApiRequesterTests
{
	private MockHttpMessageHandler? _mockHttp;
	private HttpClient? _client;
	private ILogger<ApiRequester>? _loggerMock;
	private const string Description = "Test request";
	private ApiRequester? _requester;

	[TestInitialize]
	public void Setup()
	{
		_mockHttp = new MockHttpMessageHandler();
		_client = new HttpClient(_mockHttp);
		_loggerMock = Substitute.For<ILogger<ApiRequester>>();
		_requester = new ApiRequester(_client, _loggerMock);
	}

	[TestMethod]
	public async Task GetRequest_AddsHeadersAndReturnsContent()
	{
		// Arrange.
		string url = "https://example.test/api";
		_mockHttp!.When(HttpMethod.Get, url)
			.WithHeaders("X-Api-Key", "abc123")
			.Respond("text/plain", "response body");

		Dictionary<string, string> parameters = new()
		{ { "X-Api-Key", "abc123" } };

		// Act.
		string result = await _requester!.GetRequest(Description, url, parameters);

		// Assert.
		Assert.AreEqual("response body", result);
	}

	[TestMethod]
	public async Task GetRequest_DoesNotKeepHeaders_WhenCalledAgain()
	{
		// Arrange.
		string url = "https://example.test/api";
		_mockHttp!.When(HttpMethod.Get, url).Respond("text/plain", "ok");
		Dictionary<string, string> parameters = new()
		{ { "X-Api-Key", "abc123" } };

		// Act.
		await _requester!.GetRequest(Description, url, parameters);
		await _requester!.GetRequest(Description, url, parameters);

		// Assert.
		Assert.IsFalse(_client!.DefaultRequestHeaders.Contains("X-Api-Key"));
	}

	[TestMethod]
	public async Task GetRequest_NoParameters_ReturnsContent()
	{
		// Arrange.
		string url = "https://example.test/other";
		_mockHttp!.When(HttpMethod.Get, url).Respond("text/plain", "ok");

		// Act.
		string result = await _requester!.GetRequest(Description, url);

		// Assert.
		Assert.AreEqual("ok", result);
	}

	[TestMethod]
	public async Task GetRequest_LogsWarningWithDescriptionInsteadOfUrl_WhenStatusIsNotSuccessful()
	{
		// Arrange.
		string url = "https://example.test/api/123?application_id=secret";
		_mockHttp!.When(HttpMethod.Get, "https://example.test/api/123").Respond(HttpStatusCode.NotFound, "text/plain", "missing");

		// Act.
		string result = await _requester!.GetRequest(Description, url);

		// Assert.
		Assert.AreEqual("missing", result);
		_loggerMock!.Received(1).Log(
			LogLevel.Warning,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains("Test request returned 404") && !o!.ToString()!.Contains("example.test") && !o!.ToString()!.Contains("123")),
			null,
			Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task GetRequest_ThrowsWithRequestDescription_WhenRequestFails()
	{
		// Arrange.
		string url = "https://example.test/api";
		HttpRequestException exception = new("Network error");
		_mockHttp!.When(HttpMethod.Get, url).Throw(exception);

		// Act.
		HttpRequestException thrown = await Assert.ThrowsExactlyAsync<HttpRequestException>(() => _requester!.GetRequest(Description, url));

		// Assert.
		Assert.StartsWith("Test request failed after", thrown.Message);
		Assert.AreSame(exception, thrown.InnerException);
		Assert.DoesNotContain("example.test", thrown.Message);
	}

	[TestMethod]
	public async Task GetRequest_ThrowsWithRequestDescription_WhenRequestTimesOut()
	{
		// Arrange.
		string url = "https://example.test/api";
		TaskCanceledException exception = new("Timeout");
		_mockHttp!.When(HttpMethod.Get, url).Throw(exception);

		// Act.
		HttpRequestException thrown = await Assert.ThrowsExactlyAsync<HttpRequestException>(() => _requester!.GetRequest(Description, url));

		// Assert.
		Assert.AreSame(exception, thrown.InnerException);
	}
}
