namespace WorldOfTanksBlitzApi.Tests.Tools;

using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NSubstitute;
using RichardSzalay.MockHttp;
using System;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using WorldOfTanksBlitzApi.Exceptions;
using WorldOfTanksBlitzApi.Tools;

[TestClass]
public class HttpGetRequestTests
{
	private const string BaseUri = "https://api.example.test/api/";
	private const string Description = "player";
	private const string RelativeUrl = "/players/123";
	private const string Url = "https://api.example.test/api/players/123";

	private MockHttpMessageHandler? _mockHttp;
	private HttpClient? _httpClient;
	private ILogger? _loggerMock;

	[TestInitialize]
	public void Setup()
	{
		_mockHttp = new();
		_httpClient = _mockHttp.ToHttpClient();
		_loggerMock = Substitute.For<ILogger>();
	}

	[TestCleanup]
	public void Cleanup()
	{
		_httpClient?.Dispose();
		_mockHttp?.Dispose();
	}

	[TestMethod]
	public async Task SendAsync_ReturnsContentAndLogsDebug_WhenRequestSucceeds()
	{
		// Arrange.
		_mockHttp!.When(HttpMethod.Get, Url).Respond("application/json", "[]");

		// Act.
		string result = await GetAsync(Description, RelativeUrl);

		// Assert.
		Assert.AreEqual("[]", result);
		VerifyLogged(LogLevel.Debug, "answered");
	}

	[TestMethod]
	public async Task SendAsync_ThrowsInternalServerErrorExceptionAndLogsWarning_WhenServerFails()
	{
		// Arrange.
		_mockHttp!.When(HttpMethod.Get, Url).Respond(HttpStatusCode.BadGateway);

		// Act & Assert.
		await Assert.ThrowsExactlyAsync<InternalServerErrorException>(() => GetAsync(Description, RelativeUrl));
		VerifyLogged(LogLevel.Warning, "502");
	}

	[TestMethod]
	public async Task SendAsync_ThrowsHttpRequestExceptionAndLogsWarning_WhenRequestIsRejected()
	{
		// Arrange.
		_mockHttp!.When(HttpMethod.Get, Url).Respond(HttpStatusCode.NotFound);

		// Act.
		HttpRequestException ex = await Assert.ThrowsExactlyAsync<HttpRequestException>(() => GetAsync(Description, RelativeUrl));

		// Assert.
		Assert.AreEqual(HttpStatusCode.NotFound, ex.StatusCode);
		VerifyLogged(LogLevel.Warning, "rejected");
	}

	[TestMethod]
	public async Task SendAsync_ThrowsHttpRequestExceptionWithTheRequest_WhenConnectionFails()
	{
		// Arrange.
		_mockHttp!.When(HttpMethod.Get, Url).Throw(new HttpRequestException("down"));

		// Act.
		HttpRequestException ex = await Assert.ThrowsExactlyAsync<HttpRequestException>(() => GetAsync(Description, RelativeUrl));

		// Assert.
		Assert.Contains(Description, ex.Message);
		Assert.DoesNotContain("123", ex.Message);
		Assert.IsInstanceOfType<HttpRequestException>(ex.InnerException);
	}

	[TestMethod]
	public async Task SendAsync_ThrowsArgumentNullException_WhenAnArgumentIsNull()
	{
		// Act & Assert.
		await Assert.ThrowsExactlyAsync<ArgumentNullException>(() => GetAsync(null!, RelativeUrl));
		await Assert.ThrowsExactlyAsync<ArgumentNullException>(() => GetAsync(Description, null!));
	}

	[TestMethod]
	[DataRow(HttpStatusCode.OK)]
	[DataRow(HttpStatusCode.NotFound)]
	[DataRow(HttpStatusCode.BadGateway)]
	public async Task SendAsync_LogsTheDescriptionAndNotTheUrl_WhenRequestIsSent(HttpStatusCode statusCode)
	{
		// Arrange.
		_mockHttp!.When(HttpMethod.Get, Url).Respond(statusCode);

		// Act.
		try
		{
			await GetAsync(Description, RelativeUrl);
		}
		catch (Exception ex) when (ex is HttpRequestException or InternalServerErrorException)
		{
			// Only the logging matters here.
		}

		// Assert.
		// The URL contains the account ID, which must not end up in the logs.
		_loggerMock!.Received(1).Log(
			Arg.Any<LogLevel>(),
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains(Description) && !o.ToString()!.Contains("123")),
			Arg.Any<Exception?>(),
			Arg.Any<Func<object, Exception?, string>>());
	}

	private Task<string> GetAsync(string description, string relativeUrl)
	{
		return HttpGetRequest.SendAsync(_httpClient!, _loggerMock!, "Example", BaseUri, description, relativeUrl, content => content.ReadAsStringAsync());
	}

	private void VerifyLogged(LogLevel level, string text)
	{
		_loggerMock!.Received(1).Log(
			level,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains(text)),
			Arg.Any<Exception?>(),
			Arg.Any<Func<object, Exception?, string>>());
	}
}
