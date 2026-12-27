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
public class WotInspectorConnectionTests
{
	public TestContext TestContext { get; set; } = null!;

	private const string BaseUri = "https://api.test.com";
	private const string RelativeUrl = "replay/upload";
	private readonly byte[] ExpectedFileContent = [1, 2, 3, 4];
	private const string ExpectedFileName = "file.wotbreplay";
	private const string ExpectedResponse = "{\"status\":\"ok\"}";

	private MockHttpMessageHandler? _mockHttp;
	private HttpClient? _httpClient;
	private ILogger<WotInspectorConnection>? _loggerMock;
	private WotInspectorConnection? _connection;

	[TestInitialize]
	public void Setup()
	{
		_mockHttp = new();
		_httpClient = _mockHttp.ToHttpClient();
		_loggerMock = Substitute.For<ILogger<WotInspectorConnection>>();
		_connection = new(_httpClient, _loggerMock, BaseUri);
	}

	[TestMethod]
	public async Task UploadReplayAsync_WithAllParameters_SendsCorrectFormFields_And_ReturnsExpectedJson()
	{
		// Arrange.
		HttpRequestMessage? capturedRequest = null;
		_mockHttp!.When(HttpMethod.Post, $"{BaseUri}/{RelativeUrl}")
				.Respond(req =>
				{
					capturedRequest = req;
					return new HttpResponseMessage
					{
						Content = new StringContent(ExpectedResponse, Encoding.UTF8, "application/json")
					};
				});

		// Act.
		string result = await _connection!.UploadReplayAsync(RelativeUrl, ExpectedFileName, ExpectedFileContent, "Battle Title");

		// Assert.
		Assert.AreEqual(ExpectedResponse, result);
		Assert.IsNotNull(capturedRequest);
		MultipartFormDataContent? formData = capturedRequest.Content as MultipartFormDataContent;
		Assert.IsNotNull(formData);

		foreach (HttpContent part in formData)
		{
			Assert.IsNotNull(part.Headers.ContentDisposition);
			string? name = part.Headers.ContentDisposition.Name?.Trim('"');
			string? value = await part.ReadAsStringAsync(TestContext.CancellationToken);

			Assert.IsNotNull(name);
			Assert.IsFalse(string.IsNullOrWhiteSpace(value));

			if (name == "filename")
			{
				Assert.AreEqual("file.wotbreplay", value);
			}

			if (name == "title")
			{
				Assert.AreEqual("Battle Title", value);
			}
		}
	}

	[TestMethod]
	public async Task UploadReplayAsync_ThrowsInternalServerErrorException_OnServerError()
	{
		// Arrange.
		_mockHttp!.When($"{BaseUri}/{RelativeUrl}")
				.Respond(HttpStatusCode.InternalServerError);

		// Act & Assert.
		await Assert.ThrowsExactlyAsync<InternalServerErrorException>(async () =>
		{
			await _connection!.UploadReplayAsync(RelativeUrl, ExpectedFileName, ExpectedFileContent, "Title");
		});
	}

	[TestMethod]
	public async Task UploadReplayAsync_ThrowsHttpRequestException_OnValidationErrorJson()
	{
		// Arrange.
		const string errorJson = @"{
		  ""title"": [""This field may not be null.""],
		  ""upload_file"": [""The submitted data was not a file. Check the encoding type on the form.""]
		}";

		_mockHttp!.When(HttpMethod.Post, $"{BaseUri}/{RelativeUrl}")
			.Respond(req => new HttpResponseMessage(HttpStatusCode.BadRequest)
			{
				Content = new StringContent(errorJson, Encoding.UTF8, "application/json")
			});

		// Act & Assert.
		HttpRequestException ex = await Assert.ThrowsExactlyAsync<HttpRequestException>(async () =>
		{
			await _connection!.UploadReplayAsync(RelativeUrl, ExpectedFileName, ExpectedFileContent, null!);
		});

		Assert.Contains("Upload failed: 400 Bad Request", ex.Message);
		Assert.Contains("\ntitle: This field may not be null.", ex.Message);
		Assert.Contains("\nupload_file: The submitted data was not a file. Check the encoding type on the form.", ex.Message);
	}

	[TestMethod]
	public async Task UploadReplayAsync_ThrowsHttpRequestException_OnMissingErrorJson()
	{
		// Arrange.
		const string errorJson = @"{}";

		_mockHttp!.When(HttpMethod.Post, $"{BaseUri}/{RelativeUrl}")
			.Respond(req => new HttpResponseMessage(HttpStatusCode.BadRequest)
			{
				Content = new StringContent(errorJson, Encoding.UTF8, "application/json")
			});

		// Act & Assert.
		HttpRequestException ex = await Assert.ThrowsExactlyAsync<HttpRequestException>(async () =>
		{
			await _connection!.UploadReplayAsync(RelativeUrl, ExpectedFileName, ExpectedFileContent, null!);
		});

		Assert.IsTrue(ex.Message.Equals("Upload failed: 400 Bad Request"));
	}

	[TestMethod]
	public void Constructor_ThrowsArgumentNullException_WhenAnyDependencyIsNull()
	{
		// Act & Assert.
		Assert.ThrowsExactly<ArgumentNullException>(() =>
			  new WotInspectorConnection(null!, _loggerMock!, BaseUri!));
		Assert.ThrowsExactly<ArgumentNullException>(() =>
			  new WotInspectorConnection(_httpClient!, null!, BaseUri!));
		Assert.ThrowsExactly<ArgumentNullException>(() =>
			  new WotInspectorConnection(_httpClient!, _loggerMock!, null!));
	}
	[TestMethod]
	public async Task UploadReplayAsync_LogsWarningWithStatus_OnServerError()
	{
		// Arrange.
		_mockHttp!.When($"{BaseUri}/{RelativeUrl}").Respond(HttpStatusCode.ServiceUnavailable);

		// Act.
		InternalServerErrorException ex = await Assert.ThrowsExactlyAsync<InternalServerErrorException>(() => _connection!.UploadReplayAsync(RelativeUrl, ExpectedFileName, ExpectedFileContent, "Title"));

		// Assert.
		Assert.Contains("503", ex.Message);
		_loggerMock!.Received(1).Log(
			LogLevel.Warning,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains("WotInspector returned 503") && o.ToString()!.Contains(ExpectedFileName)),
			null,
			Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task UploadReplayAsync_LogsWarning_WhenReplayIsRejected()
	{
		// Arrange.
		const string errorJson = "{ \"title\": [\"This field may not be null.\"] }";
		_mockHttp!.When(HttpMethod.Post, $"{BaseUri}/{RelativeUrl}")
			.Respond(req => new HttpResponseMessage(HttpStatusCode.BadRequest)
			{
				Content = new StringContent(errorJson, Encoding.UTF8, "application/json")
			});

		// Act.
		await Assert.ThrowsExactlyAsync<HttpRequestException>(() => _connection!.UploadReplayAsync(RelativeUrl, ExpectedFileName, ExpectedFileContent, null!));

		// Assert.
		_loggerMock!.Received(1).Log(
			LogLevel.Warning,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains("WotInspector rejected replay file.wotbreplay: 400") && o.ToString()!.Contains("title: This field may not be null.")),
			null,
			Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task UploadReplayAsync_ThrowsReplayNotReadableException_WhenWotInspectorCannotReadTheReplay()
	{
		// Arrange.
		_mockHttp!.When($"{BaseUri}/{RelativeUrl}").Respond(HttpStatusCode.BadRequest, "application/json", "{\"detail\":\"Can't parse replay file\"}");

		// Act.
		ReplayNotReadableException ex = await Assert.ThrowsExactlyAsync<ReplayNotReadableException>(() => _connection!.UploadReplayAsync(RelativeUrl, ExpectedFileName, ExpectedFileContent, "Title"));

		// Assert.
		Assert.Contains("Can't parse replay file", ex.Message);
		_loggerMock!.Received(1).Log(
			LogLevel.Warning,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()! == "WotInspector rejected replay file.wotbreplay: 400 Bad Request.\ndetail: Can't parse replay file"),
			null,
			Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	[DataRow("<html>", "\n<html>", DisplayName = "Not JSON")]
	[DataRow("", "", DisplayName = "Empty")]
	[DataRow("[\"No\"]", "\n[\"No\"]", DisplayName = "Not an object")]
	[DataRow("{\"code\":7,\"title\":[\"Too long.\",\"Not text.\"]}", "\ncode: 7\ntitle: Too long.; Not text.", DisplayName = "Other values")]
	public async Task UploadReplayAsync_ThrowsHttpRequestExceptionWithTheStatus_OnAnyOtherErrorFormat(string body, string expectedErrors)
	{
		// Arrange.
		_mockHttp!.When($"{BaseUri}/{RelativeUrl}").Respond(HttpStatusCode.BadRequest, "application/json", body);

		// Act.
		HttpRequestException ex = await Assert.ThrowsExactlyAsync<HttpRequestException>(() => _connection!.UploadReplayAsync(RelativeUrl, ExpectedFileName, ExpectedFileContent, "Title"));

		// Assert.
		Assert.AreEqual(HttpStatusCode.BadRequest, ex.StatusCode);
		Assert.AreEqual("Upload failed: 400 Bad Request" + expectedErrors, ex.Message);
	}

	[TestMethod]
	public async Task UploadReplayAsync_LogsWarningWithTruncatedErrors_WhenAccessIsRefused()
	{
		// Arrange.
		string body = "{\"detail\":\"" + new string('x', 300) + "\"}";
		_mockHttp!.When($"{BaseUri}/{RelativeUrl}").Respond(HttpStatusCode.Forbidden, "application/json", body);
		string expected = "WotInspector rejected replay file.wotbreplay: 403 Forbidden.\n" + ("detail: " + new string('x', 300))[..200] + "…";

		// Act.
		await Assert.ThrowsExactlyAsync<HttpRequestException>(() => _connection!.UploadReplayAsync(RelativeUrl, ExpectedFileName, ExpectedFileContent, "Title"));

		// Assert.
		_loggerMock!.Received(1).Log(
			LogLevel.Warning,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()! == expected),
			null,
			Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task UploadReplayAsync_LogsWarningAndRethrows_WhenTheRequestFails()
	{
		// Arrange.
		HttpRequestException failure = new("Connection refused");
		_mockHttp!.When($"{BaseUri}/{RelativeUrl}").Throw(failure);

		// Act.
		HttpRequestException ex = await Assert.ThrowsExactlyAsync<HttpRequestException>(() => _connection!.UploadReplayAsync(RelativeUrl, ExpectedFileName, ExpectedFileContent, "Title"));

		// Assert.
		VerifyNotReached(failure, ex);
	}

	[TestMethod]
	public async Task UploadReplayAsync_LogsWarningAndRethrows_WhenTheRequestTimesOut()
	{
		// Arrange.
		TaskCanceledException timeout = new("The request timed out.");
		_mockHttp!.When($"{BaseUri}/{RelativeUrl}").Throw(timeout);

		// Act.
		TaskCanceledException ex = await Assert.ThrowsExactlyAsync<TaskCanceledException>(() => _connection!.UploadReplayAsync(RelativeUrl, ExpectedFileName, ExpectedFileContent, "Title"));

		// Assert.
		VerifyNotReached(timeout, ex);
	}

	private static void VerifyNotReached(Exception original, Exception thrown)
	{
		Assert.AreSame(original, thrown.InnerException);
		Assert.StartsWith("WotInspector replay/upload could not be reached for replay file.wotbreplay after ", thrown.Message);
		Assert.EndsWith(" ms.", thrown.Message);
	}

	[TestMethod]
	public async Task GetReplayAsync_ReturnsTheResponse()
	{
		// Arrange.
		_mockHttp!.When(HttpMethod.Get, $"{BaseUri}/v2/blitz/replays/abc/").Respond("application/json", ExpectedResponse);

		// Act.
		string result = await _connection!.GetReplayAsync("/v2/blitz/replays/abc/", "abc");

		// Assert.
		Assert.AreEqual(ExpectedResponse, result);
	}

	[TestMethod]
	public async Task GetReplayAsync_ThrowsWithTheStatus_WhenTheReplayIsUnknown()
	{
		// Arrange.
		_mockHttp!.When(HttpMethod.Get, $"{BaseUri}/v2/blitz/replays/abc/").Respond(HttpStatusCode.NotFound, "application/json", "{\"detail\":\"Not found.\"}");

		// Act.
		HttpRequestException ex = await Assert.ThrowsExactlyAsync<HttpRequestException>(() => _connection!.GetReplayAsync("/v2/blitz/replays/abc/", "abc"));

		// Assert.
		Assert.AreEqual(HttpStatusCode.NotFound, ex.StatusCode);
		_loggerMock!.Received(1).Log(
			LogLevel.Warning,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.StartsWith("WotInspector replay abc rejected the request: 404")),
			null,
			Arg.Any<Func<object, Exception?, string>>());
	}
}
