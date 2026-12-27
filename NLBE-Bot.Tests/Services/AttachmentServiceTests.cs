namespace NLBE_Bot.Tests.Services;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NLBE_Bot.Configuration;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Models;
using NLBE_Bot.Services;
using NSubstitute;
using RichardSzalay.MockHttp;
using System.Net;
using System.Text.Json;
using WorldOfTanksBlitzApi.Exceptions;
using WorldOfTanksBlitzApi.Interfaces;
using WorldOfTanksBlitzApi.Models;

[TestClass]
public class AttachmentServiceTests
{
	private const string AttachmentUrl = "https://cdn.discordapp.com/attachments/123/test.wotbreplay";
	private static readonly byte[] Replay = [(byte) 'P', (byte) 'K', 3, 4, 20, 0];

	private MockHttpMessageHandler? _mockHttp;
	private HttpClient? _httpClient;
	private ILogger<AttachmentService>? _loggerMock;
	private IBattleRepository? _battleRepositoryMock;
	private BotOptions? _options;
	private IDiscordMember? _memberMock;
	private AttachmentService? _service;

	[TestInitialize]
	public void Setup()
	{
		_mockHttp = new();
		_httpClient = _mockHttp.ToHttpClient();
		_loggerMock = Substitute.For<ILogger<AttachmentService>>();
		_battleRepositoryMock = Substitute.For<IBattleRepository>();
		_options = new BotOptions { Replays = new ReplaysOptions { MaxSizeInBytes = 100, MaxPerMemberPerMinute = 2 } };
		_memberMock = Substitute.For<IDiscordMember>();
		_memberMock.Id.Returns(42UL);
		_memberMock.Username.Returns("player");
		_service = CreateService();
	}

	private AttachmentService CreateService()
	{
		return new(_httpClient!, _loggerMock!, _battleRepositoryMock!, Options.Create(_options!));
	}

	private static IDiscordAttachment CreateAttachment(string fileName = "test.wotbreplay", int fileSize = 6, string url = AttachmentUrl)
	{
		IDiscordAttachment attachment = Substitute.For<IDiscordAttachment>();
		attachment.Url.Returns(url);
		attachment.FileName.Returns(fileName);
		attachment.FileSize.Returns(fileSize);
		return attachment;
	}

	private void RespondWith(byte[] content)
	{
		_mockHttp!.When(HttpMethod.Get, AttachmentUrl).Respond(_ => new HttpResponseMessage { Content = new ByteArrayContent(content) });
	}

	private void VerifyRefusalLogged(string reason)
	{
		_loggerMock!.Received(1).Log(
			LogLevel.Information,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains("from player refused: " + reason)),
			null,
			Arg.Any<Func<object, Exception?, string>>());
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

		IDiscordAttachment attachment = CreateAttachment(url: attachmentUrl);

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

	[TestMethod]
	public async Task DownloadAttachmentAsync_Throws_WhenTheDownloadIsLargerThanTheMaximum()
	{
		// Arrange.
		RespondWith(new byte[101]);

		// Act & Assert.
		await Assert.ThrowsExactlyAsync<InvalidDataException>(() => _service!.DownloadAttachmentAsync(CreateAttachment()));
	}

	[TestMethod]
	public async Task DownloadAttachmentAsync_Throws_WhenTheStreamIsLargerThanTheMaximum()
	{
		// Arrange.
		// No Content-Length: the size is only known while reading.
		_mockHttp!.When(HttpMethod.Get, AttachmentUrl)
				 .Respond(_ => new HttpResponseMessage { Content = new StreamContent(new UnknownLengthStream(new byte[101])) });

		// Act & Assert.
		await Assert.ThrowsExactlyAsync<InvalidDataException>(() => _service!.DownloadAttachmentAsync(CreateAttachment()));
	}

	[TestMethod]
	public async Task DownloadAttachmentAsync_CleansTheFileName()
	{
		// Arrange.
		RespondWith(Replay);

		// Act.
		(string fileName, _) = await _service!.DownloadAttachmentAsync(CreateAttachment("evil\n[ERR] line\u202E.wotbreplay"));

		// Assert.
		Assert.AreEqual("evil[ERR] line.wotbreplay", fileName);
	}

	[TestMethod]
	public async Task ReadReplayAsync_ReturnsTheBattleThatWotInspectorReadFromTheDownload()
	{
		// Arrange.
		RespondWith(Replay);
		WotInspectorBattle battle = new()
		{
			Title = "title"
		};
		_battleRepositoryMock!.GetBattleAsync("test.wotbreplay", Arg.Is<byte[]>(content => content.SequenceEqual(Replay)), "title")
			.Returns(Task.FromResult<WotInspectorBattle?>(battle));

		// Act.
		WotInspectorBattle? result = await _service!.ReadReplayAsync(ReplaySource.OfFile(CreateAttachment()), _memberMock!, "title");

		// Assert.
		Assert.AreSame(battle, result);
	}

	[TestMethod]
	public async Task ReadReplayAsync_RefusesWithoutDownloading_WhenTheReportedSizeIsLargerThanTheMaximum()
	{
		// Act.
		ReplayRefusedException ex = await Assert.ThrowsExactlyAsync<ReplayRefusedException>(() => _service!.ReadReplayAsync(ReplaySource.OfFile(CreateAttachment(fileSize: 2 * 1024 * 1024)), _memberMock!, string.Empty));

		// Assert.
		Assert.AreEqual("Deze replay is te groot (2 MB; het maximum is 0 MB). Een replay is meestal kleiner dan 1 MB.", ex.Message);
		VerifyRefusalLogged("larger than the maximum.");
		await _battleRepositoryMock!.DidNotReceiveWithAnyArgs().GetBattleAsync(default!, default!, default!);
	}

	[TestMethod]
	public async Task ReadReplayAsync_Refuses_WhenTheDownloadIsLargerThanReported()
	{
		// Arrange.
		RespondWith(new byte[101]);

		// Act.
		ReplayRefusedException ex = await Assert.ThrowsExactlyAsync<ReplayRefusedException>(() => _service!.ReadReplayAsync(ReplaySource.OfFile(CreateAttachment()), _memberMock!, string.Empty));

		// Assert.
		Assert.StartsWith("Deze replay is te groot", ex.Message);
		VerifyRefusalLogged("larger than the maximum while downloading.");
	}

	[TestMethod]
	public async Task ReadReplayAsync_RefusesWithoutUploading_WhenTheFileIsNoZipArchive()
	{
		// Arrange.
		RespondWith([1, 2, 3, 4]);

		// Act.
		ReplayRefusedException ex = await Assert.ThrowsExactlyAsync<ReplayRefusedException>(() => _service!.ReadReplayAsync(ReplaySource.OfFile(CreateAttachment()), _memberMock!, string.Empty));

		// Assert.
		Assert.AreEqual("Dit bestand is geen geldige replay van World of Tanks Blitz.", ex.Message);
		VerifyRefusalLogged("not a replay (no zip archive).");
		await _battleRepositoryMock!.DidNotReceiveWithAnyArgs().GetBattleAsync(default!, default!, default!);
	}

	[TestMethod]
	public async Task ReadReplayAsync_Refuses_WhenTheMemberPostedTooManyReplaysThisMinute()
	{
		// Arrange.
		RespondWith(Replay);
		IDiscordMember otherMember = Substitute.For<IDiscordMember>();
		otherMember.Id.Returns(43UL);

		// Act.
		await _service!.ReadReplayAsync(ReplaySource.OfFile(CreateAttachment()), _memberMock!, string.Empty);
		await _service.ReadReplayAsync(ReplaySource.OfFile(CreateAttachment()), _memberMock!, string.Empty);
		ReplayRefusedException ex = await Assert.ThrowsExactlyAsync<ReplayRefusedException>(() => _service.ReadReplayAsync(ReplaySource.OfFile(CreateAttachment()), _memberMock!, string.Empty));
		await _service.ReadReplayAsync(ReplaySource.OfFile(CreateAttachment()), otherMember, string.Empty); // Another member is not limited.

		// Assert.
		Assert.AreEqual("Je hebt de afgelopen minuut al 2 replay(s) gestuurd. Wacht even en stuur de replay dan opnieuw.", ex.Message);
		VerifyRefusalLogged("too many replays from this member.");
		await _battleRepositoryMock!.ReceivedWithAnyArgs(3).GetBattleAsync(default!, default!, default!);
	}

	[TestMethod]
	public async Task ReadReplayAsync_Refuses_WhenTooManyReplaysAreWaiting()
	{
		// Arrange.
		_options!.Replays.MaxConcurrentReads = 1;
		_options.Replays.MaxPerMemberPerMinute = 10;
		_service = CreateService();
		RespondWith(Replay);
		TaskCompletionSource<WotInspectorBattle?> blocked = new();
		_battleRepositoryMock!.GetBattleAsync(Arg.Any<string>(), Arg.Any<byte[]>(), Arg.Any<string>()).Returns(blocked.Task);
		Task<WotInspectorBattle?> first = _service.ReadReplayAsync(ReplaySource.OfFile(CreateAttachment()), _memberMock!, string.Empty);
		using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(10));

		while (!_battleRepositoryMock.ReceivedCalls().Any() && !timeout.IsCancellationRequested)
		{
			await Task.Yield();
		}

		// Act.
		Task<WotInspectorBattle?> second = _service.ReadReplayAsync(ReplaySource.OfFile(CreateAttachment()), _memberMock!, string.Empty, TimeSpan.Zero);

		// Assert.
		ReplayRefusedException ex = await Assert.ThrowsExactlyAsync<ReplayRefusedException>(() => second);
		Assert.AreEqual("De bot is druk bezig met andere replays. Stuur de replay over een paar minuten opnieuw.", ex.Message);
		VerifyRefusalLogged("too many replays waiting to be read.");
		blocked.SetResult(null);
		Assert.IsNull(await first);
	}

	[TestMethod]
	public async Task ReadReplayAsync_LogsWarningAndReturnsNull_WhenReadingTakesTooLong()
	{
		// Arrange.
		RespondWith(Replay);
		TaskCanceledException timeout = new("The request was canceled due to the configured HttpClient.Timeout.");
		_battleRepositoryMock!.GetBattleAsync(Arg.Any<string>(), Arg.Any<byte[]>(), Arg.Any<string>()).Returns(Task.FromException<WotInspectorBattle?>(timeout));

		// Act.
		WotInspectorBattle? result = await _service!.ReadReplayAsync(ReplaySource.OfFile(CreateAttachment()), _memberMock!, string.Empty);

		// Assert.
		Assert.IsNull(result);
		_loggerMock!.Received(1).Log(
			LogLevel.Warning,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()! == "Replay test.wotbreplay from player could not be read in time."),
			timeout,
			Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task ReadReplayAsync_Refuses_WhenWotInspectorCannotReadTheReplay()
	{
		// Arrange.
		RespondWith(Replay);
		SetupReadFailure(new ReplayNotReadableException("Can't parse replay file"));

		// Act.
		ReplayRefusedException ex = await Assert.ThrowsExactlyAsync<ReplayRefusedException>(() => _service!.ReadReplayAsync(ReplaySource.OfFile(CreateAttachment()), _memberMock!, string.Empty));

		// Assert.
		Assert.StartsWith("WotInspector kan deze replay niet lezen", ex.Message);
		VerifyRefusalLogged("WotInspector cannot read it");
	}

	private static IEnumerable<object[]> ReadFailures =>
	[
		[new InternalServerErrorException("WotInspector returned 503."), LogLevel.Warning],
		[new HttpRequestException("Connection refused"), LogLevel.Warning],
		[new HttpRequestException("Slow down", null, HttpStatusCode.TooManyRequests), LogLevel.Warning],
		[new HttpRequestException("Bad gateway", null, HttpStatusCode.BadGateway), LogLevel.Warning],
		[new IOException("Connection reset"), LogLevel.Warning],
		[new HttpRequestException("Upload failed", null, HttpStatusCode.BadRequest), LogLevel.Error],
		[new JsonException("Not the expected JSON"), LogLevel.Error],
	];

	[TestMethod]
	[DynamicData(nameof(ReadFailures))]
	public async Task ReadReplayAsync_LogsAndReturnsNull_WhenReadingFails(Exception failure, LogLevel expectedLevel)
	{
		// Arrange.
		RespondWith(Replay);
		SetupReadFailure(failure);

		// Act.
		WotInspectorBattle? result = await _service!.ReadReplayAsync(ReplaySource.OfFile(CreateAttachment()), _memberMock!, string.Empty);

		// Assert.
		Assert.IsNull(result);
		_loggerMock!.Received(1).Log(
			expectedLevel,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.StartsWith("Replay test.wotbreplay from player could not be read")),
			failure,
			Arg.Any<Func<object, Exception?, string>>());
	}

	private void SetupReadFailure(Exception failure)
	{
		_battleRepositoryMock!.GetBattleAsync(Arg.Any<string>(), Arg.Any<byte[]>(), Arg.Any<string>()).Returns(Task.FromException<WotInspectorBattle?>(failure));
	}

	[TestMethod]
	public async Task ReadReplayAsync_ThrowsArgumentNullException_WhenAnArgumentIsNull()
	{
		// Act & Assert.
		await Assert.ThrowsExactlyAsync<ArgumentNullException>(() => _service!.ReadReplayAsync(null!, _memberMock!, string.Empty));
		await Assert.ThrowsExactlyAsync<ArgumentNullException>(() => _service!.ReadReplayAsync(ReplaySource.OfFile(CreateAttachment()), null!, string.Empty));
	}

	[TestMethod]
	public void Constructor_ThrowsArgumentNullException_WhenOptionsAreNull()
	{
		// Act & Assert.
		Assert.ThrowsExactly<ArgumentNullException>(() => new AttachmentService(_httpClient!, _loggerMock!, _battleRepositoryMock!, null!));
	}

	[TestMethod]
	[DataRow(512 * 1024, "0,5 MB")]
	[DataRow(5 * 1024 * 1024, "5 MB")]
	public void FormatSize_ShowsMegabytesInDutch(int bytes, string expected)
	{
		// Act & Assert.
		Assert.AreEqual(expected, AttachmentService.FormatSize(bytes));
	}

	/// <summary>
	/// A stream that does not report its length, like a chunked download.
	/// </summary>
	private sealed class UnknownLengthStream(byte[] content) : MemoryStream(content)
	{
		public override bool CanSeek => false;
	}

	private const string LinkedReplayId = "0123456789abcdef0123456789abcdef";

	[TestMethod]
	public async Task ReadReplayAsync_GetsALinkedReplayFromWotInspector_WithoutDownloadingOrUploading()
	{
		// Arrange.
		WotInspectorBattle battle = new();
		_battleRepositoryMock!.GetBattleByIdAsync(LinkedReplayId).Returns(battle);

		// Act.
		WotInspectorBattle? result = await _service!.ReadReplayAsync(ReplaySource.OfLink(LinkedReplayId), _memberMock!, string.Empty);

		// Assert.
		Assert.AreSame(battle, result);
		await _battleRepositoryMock.DidNotReceiveWithAnyArgs().GetBattleAsync(default!, default!, default!);
	}

	[TestMethod]
	public async Task ReadReplayAsync_Refuses_WhenTheLinkedReplayIsNotOnWotInspector()
	{
		// Arrange.
		_battleRepositoryMock!.GetBattleByIdAsync(LinkedReplayId)
			.Returns(Task.FromException<WotInspectorBattle?>(new HttpRequestException("Not found", null, HttpStatusCode.NotFound)));

		// Act.
		ReplayRefusedException ex = await Assert.ThrowsExactlyAsync<ReplayRefusedException>(() => _service!.ReadReplayAsync(ReplaySource.OfLink(LinkedReplayId), _memberMock!, string.Empty));

		// Assert.
		Assert.AreEqual("Deze replay staat niet (meer) op WotInspector. Controleer de link, of stuur het bestand van de replay.", ex.Message);
		VerifyRefusalLogged("not on WotInspector.");
	}

	[TestMethod]
	public async Task ReadReplayAsync_CountsLinksAndFilesTogether_ForTheLimitPerMember()
	{
		// Arrange.
		RespondWith(Replay);
		await _service!.ReadReplayAsync(ReplaySource.OfFile(CreateAttachment()), _memberMock!, string.Empty);
		await _service.ReadReplayAsync(ReplaySource.OfLink(LinkedReplayId), _memberMock!, string.Empty);

		// Act & Assert.
		await Assert.ThrowsExactlyAsync<ReplayRefusedException>(() => _service.ReadReplayAsync(ReplaySource.OfLink(LinkedReplayId), _memberMock!, string.Empty));
		VerifyRefusalLogged("too many replays from this member.");
		await _battleRepositoryMock!.ReceivedWithAnyArgs(1).GetBattleByIdAsync(default!);
	}

	[TestMethod]
	public async Task ReadReplayAsync_Refuses_WhenALinkedReplayWaitsTooLongForItsTurn()
	{
		// Arrange.
		_options!.Replays.MaxConcurrentReads = 1;
		_service = CreateService();
		TaskCompletionSource<WotInspectorBattle?> blocked = new();
		_battleRepositoryMock!.GetBattleByIdAsync(LinkedReplayId).Returns(blocked.Task);
		Task<WotInspectorBattle?> first = _service.ReadReplayAsync(ReplaySource.OfLink(LinkedReplayId), _memberMock!, string.Empty);

		// Act & Assert.
		await Assert.ThrowsExactlyAsync<ReplayRefusedException>(() => _service.ReadReplayAsync(ReplaySource.OfLink(LinkedReplayId), _memberMock!, string.Empty, TimeSpan.Zero));
		VerifyRefusalLogged("too many replays waiting to be read.");
		blocked.SetResult(null);
		Assert.IsNull(await first);
	}

	[TestMethod]
	public async Task ReadReplayAsync_LogsWarningAndReturnsNull_WhenGettingALinkedReplayTakesTooLong()
	{
		// Arrange. A GET request wraps the timeout to say which request it was.
		HttpRequestException timeout = new("WotInspector replay failed", new TaskCanceledException("timeout"));
		_battleRepositoryMock!.GetBattleByIdAsync(LinkedReplayId).Returns(Task.FromException<WotInspectorBattle?>(timeout));

		// Act.
		WotInspectorBattle? result = await _service!.ReadReplayAsync(ReplaySource.OfLink(LinkedReplayId), _memberMock!, string.Empty);

		// Assert.
		Assert.IsNull(result);
		_loggerMock!.Received(1).Log(
			LogLevel.Warning,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()! == $"Replay {LinkedReplayId} from player could not be read in time."),
			timeout,
			Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task ReadReplayAsync_LogsWarningAndReturnsNull_WhenWotInspectorIsDownForALinkedReplay()
	{
		// Arrange.
		InternalServerErrorException outage = new("WotInspector replay returned 503.");
		_battleRepositoryMock!.GetBattleByIdAsync(LinkedReplayId).Returns(Task.FromException<WotInspectorBattle?>(outage));

		// Act.
		WotInspectorBattle? result = await _service!.ReadReplayAsync(ReplaySource.OfLink(LinkedReplayId), _memberMock!, string.Empty);

		// Assert.
		Assert.IsNull(result);
		_loggerMock!.Received(1).Log(
			LogLevel.Warning,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()! == $"Replay {LinkedReplayId} from player could not be read: Discord or WotInspector is not available."),
			outage,
			Arg.Any<Func<object, Exception?, string>>());
	}
}
