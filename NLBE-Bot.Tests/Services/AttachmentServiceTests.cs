namespace NLBE_Bot.Tests.Services;

using Microsoft.Extensions.Logging;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Services;
using NSubstitute;
using RichardSzalay.MockHttp;

[TestClass]
public class AttachmentServiceTests
{
	private MockHttpMessageHandler? _mockHttp;
	private HttpClient? _httpClient;
	private ILogger<AttachmentService>? _loggerMock;
	private AttachmentService? _service;

	[TestInitialize]
	public void Setup()
	{
		_mockHttp = new();
		_httpClient = _mockHttp.ToHttpClient();
		_loggerMock = Substitute.For<ILogger<AttachmentService>>();
		_service = new(_httpClient, _loggerMock);
	}

	[TestMethod]
	public async Task DownloadAttachmentAsync_ReturnsFileNameAndContent()
	{
		// Arrange.
		// Discord signs attachment URLs with a query string.
		string attachmentUrl = "https://cdn.discordapp.com/attachments/123/test.wotbreplay?ex=6b19b46f&is=6b1862ef&hm=ee8cd076";
		byte[] expectedBytes = [1, 2, 3, 4];
		_mockHttp!.When(HttpMethod.Get, attachmentUrl)
				 .Respond(req => new HttpResponseMessage { Content = new ByteArrayContent([1, 2, 3, 4]) });

		IDiscordAttachment attachment = Substitute.For<IDiscordAttachment>();
		attachment.Url.Returns(attachmentUrl);
		attachment.FileName.Returns("test.wotbreplay");

		// Act.
		(string fileName, byte[] content) = await _service!.DownloadAttachmentAsync(attachment);

		// Assert.
		Assert.AreEqual("test.wotbreplay", fileName);
		CollectionAssert.AreEqual(expectedBytes, content);
		_loggerMock!.DidNotReceive().Log(
			Arg.Any<LogLevel>(),
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains("hm=")),
			Arg.Any<Exception?>(),
			Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task DownloadAttachmentAsync_ThrowsArgumentNullException_WhenAttachmentIsNull()
	{
		// Act & Assert.
		await Assert.ThrowsExactlyAsync<ArgumentNullException>(() => _service!.DownloadAttachmentAsync(null!));
	}
}
