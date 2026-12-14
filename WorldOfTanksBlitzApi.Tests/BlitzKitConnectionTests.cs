namespace WorldOfTanksBlitzApi.Tests;

using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NSubstitute;
using RichardSzalay.MockHttp;
using System;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using WorldOfTanksBlitzApi;

[TestClass]
public class BlitzKitConnectionTests
{
	private const string BaseUri = "https://api.blitzkit.test";
	private const string Url = "https://api.blitzkit.test/definitions/tanks.pb";

	private MockHttpMessageHandler _mockHttp = null!;
	private HttpClient _httpClient = null!;
	private ILogger<BlitzKitConnection> _loggerMock = null!;
	private BlitzKitConnection _connection = null!;

	[TestInitialize]
	public void Setup()
	{
		_mockHttp = new();
		_httpClient = _mockHttp.ToHttpClient();
		_loggerMock = Substitute.For<ILogger<BlitzKitConnection>>();
		_connection = new(_httpClient, _loggerMock, BaseUri);
	}

	[TestCleanup]
	public void Cleanup()
	{
		_httpClient.Dispose();
		_mockHttp.Dispose();
	}

	[TestMethod]
	public void Constructor_ThrowsArgumentNullException_WhenAnyDependencyIsNull()
	{
		// Act & Assert.
		Assert.ThrowsExactly<ArgumentNullException>(() => new BlitzKitConnection(null!, _loggerMock, BaseUri));
		Assert.ThrowsExactly<ArgumentNullException>(() => new BlitzKitConnection(_httpClient, null!, BaseUri));
		Assert.ThrowsExactly<ArgumentNullException>(() => new BlitzKitConnection(_httpClient, _loggerMock, null!));
	}

	[TestMethod]
	public async Task GetBytesAsync_ReturnsTheResponseBytes_WhenRequestSucceeds()
	{
		// Arrange.
		_mockHttp.When(HttpMethod.Get, Url).Respond(_ => new HttpResponseMessage { Content = new ByteArrayContent([1, 2, 3]) });

		// Act.
		byte[] result = await _connection.GetBytesAsync("tank definitions", "definitions/tanks.pb");

		// Assert.
		CollectionAssert.AreEqual(new byte[] { 1, 2, 3 }, result);
		_loggerMock.Received(1).Log(LogLevel.Debug, Arg.Any<EventId>(), Arg.Is<object>(o => o!.ToString()!.StartsWith("BlitzKit tank definitions answered")), null, Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task GetBytesAsync_ThrowsHttpRequestException_WhenRequestIsRejected()
	{
		// Arrange.
		_mockHttp.When(HttpMethod.Get, Url).Respond(HttpStatusCode.Forbidden);

		// Act.
		HttpRequestException ex = await Assert.ThrowsExactlyAsync<HttpRequestException>(() => _connection.GetBytesAsync("tank definitions", "definitions/tanks.pb"));

		// Assert.
		Assert.AreEqual(HttpStatusCode.Forbidden, ex.StatusCode);
		Assert.StartsWith("BlitzKit tank definitions", ex.Message);
	}
}
