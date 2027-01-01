namespace NLBE_Bot.Tests.Models;

using DSharpPlus;
using DSharpPlus.Entities;
using DSharpPlus.Net;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NLBE_Bot.Configuration;
using NLBE_Bot.EventHandlers;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Models;
using NLBE_Bot.Services;
using NSubstitute;
using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;

/// <summary>
/// Runs the real DSharpPlus against a gateway on this computer.
/// </summary>
[TestClass]
public class GatewayReconnectTests
{
	private const BindingFlags AllMembers = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
	private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30); // The bot waits 10 seconds for a confirmation, and DSharpPlus 5 seconds between two logins.

	private readonly DiscordConnectionState _connectionState = new();
	private readonly ILogger<BotEventHandler> _logger = Substitute.For<ILogger<BotEventHandler>>();
	private readonly TaskCompletionSource<string> _firstCloseLog = new(TaskCreationOptions.RunContinuationsAsynchronously);

	private readonly ILoggerFactory _loggerFactory = LoggerFactory.Create(_ => { });
	private FakeDiscordGateway? _gateway;
	private DiscordClient? _client;

	public TestContext TestContext
	{
		get; set;
	} = null!;

	[TestCleanup]
	public async Task Cleanup()
	{
		if (_gateway != null)
		{
			await _gateway.DisposeAsync(); // First: DSharpPlus waits for the other side when it closes a connection.
		}

		_client?.Dispose();
		_loggerFactory.Dispose();
	}

	[TestMethod]
	[DataRow(FirstConnectionEnd.Confirm)]
	[DataRow(FirstConnectionEnd.StaySilent)]
	public async Task MissedHeartbeats_ReconnectTheBot(object end)
	{
		// Arrange.
		_gateway = new FakeDiscordGateway((FirstConnectionEnd) end);
		DiscordClient client = CreateDiscordClient();

		// Act.
		await client.ConnectAsync().WaitAsync(Patience, TestContext.CancellationToken);
		string log = await _firstCloseLog.Task.WaitAsync(Patience, TestContext.CancellationToken);
		await _gateway.Reconnected.WaitAsync(Patience, TestContext.CancellationToken);

		// Assert.
		Assert.AreEqual("Warning: The bot closed the connection to Discord. Code: 4001. Reason: Too many heartbeats missed. DSharpPlus reconnects.", log);
		Assert.IsTrue(_gateway.ReceivedCloseCodes.TryPeek(out int sentCode));
		Assert.AreEqual(4000, sentCode);
	}

	[TestMethod]
	[DataRow(4001, FakeDiscordGateway.ResumeOpCode)]
	[DataRow(4002, FakeDiscordGateway.ResumeOpCode)]
	[DataRow(4003, FakeDiscordGateway.IdentifyOpCode)]
	[DataRow(4005, FakeDiscordGateway.ResumeOpCode)]
	[DataRow(4007, FakeDiscordGateway.IdentifyOpCode)]
	[DataRow(4008, FakeDiscordGateway.ResumeOpCode)]
	[DataRow(4009, FakeDiscordGateway.IdentifyOpCode)]
	public async Task CloseByDiscord_ReconnectsTheBot_WhenDiscordAllowsIt(int closeCode, int expectedLogin)
	{
		// Arrange.
		_gateway = new FakeDiscordGateway(FirstConnectionEnd.CloseItself, closeCode);
		DiscordClient client = CreateDiscordClient();

		// Act.
		await client.ConnectAsync().WaitAsync(Patience, TestContext.CancellationToken);
		int login = await ReadLoginAsync(_gateway);

		// Assert.
		Assert.AreEqual(expectedLogin, login);
		Assert.AreEqual($"Warning: Discord closed the connection. Code: {closeCode}. Reason: Closed by test. DSharpPlus reconnects.", await _firstCloseLog.Task);
	}

	[TestMethod]
	public async Task CloseByDiscord_StartsANewSession_WhenTheOldOneCannotBeResumed()
	{
		// Arrange.
		_gateway = new FakeDiscordGateway(FirstConnectionEnd.CloseItself, 4000, acceptsResume: false);
		DiscordClient client = CreateDiscordClient();

		// Act.
		await client.ConnectAsync().WaitAsync(Patience, TestContext.CancellationToken);
		int firstLogin = await ReadLoginAsync(_gateway);
		int secondLogin = await ReadLoginAsync(_gateway);

		// Assert.
		Assert.AreEqual(FakeDiscordGateway.ResumeOpCode, firstLogin);
		Assert.AreEqual(FakeDiscordGateway.IdentifyOpCode, secondLogin);
	}

	private async Task<int> ReadLoginAsync(FakeDiscordGateway gateway)
	{
		return await gateway.Logins.Reader.ReadAsync(TestContext.CancellationToken).AsTask().WaitAsync(Patience, TestContext.CancellationToken);
	}

	[TestMethod]
	[DataRow(4004)]
	[DataRow(4014)]
	public async Task Refusal_DoesNotReconnectTheBot(int closeCode)
	{
		// Arrange.
		_gateway = new FakeDiscordGateway(FirstConnectionEnd.CloseItself, closeCode);
		DiscordClient client = CreateDiscordClient();

		// Act.
		await client.ConnectAsync().WaitAsync(Patience, TestContext.CancellationToken);
		string log = await _firstCloseLog.Task.WaitAsync(Patience, TestContext.CancellationToken);

		// Assert.
		Assert.StartsWith($"Error: Socket closed unexpectedly. Code: {closeCode}. Reason: Closed by test.", log);
		await Assert.ThrowsExactlyAsync<TimeoutException>(() => _gateway.Reconnected.WaitAsync(TimeSpan.FromSeconds(7), TestContext.CancellationToken));
	}

	/// <summary>
	/// A client that skips the calls to the REST API of Discord, because it already has what they would return.
	/// </summary>
	private DiscordClient CreateDiscordClient()
	{
		DiscordConfiguration configuration = Program.CreateDiscordConfiguration(new BotOptions { DiscordToken = "dummy-token" }, _loggerFactory, _connectionState);
		DiscordClient client = new(configuration);
		_client = client;
		object application = RuntimeHelpers.GetUninitializedObject(typeof(DiscordApplication));
		SetMember(application, "Id", (ulong) Random.Shared.NextInt64(1, long.MaxValue)); // The wait between two logins is per application.
		object sessionBucket = RuntimeHelpers.GetUninitializedObject(typeof(SessionBucket));
		SetMember(sessionBucket, "MaxConcurrency", 1);
		object gatewayInfo = RuntimeHelpers.GetUninitializedObject(typeof(GatewayInfo));
		SetMember(gatewayInfo, "SessionBucket", sessionBucket);
		SetMember(client, "CurrentUser", RuntimeHelpers.GetUninitializedObject(typeof(DiscordUser)));
		SetMember(client, "CurrentApplication", application);
		SetMember(client, "GatewayInfo", gatewayInfo);
		SetMember(client, "GatewayUri", _gateway!.Uri);
		SetMember(client, "_guildDownloadCompleted", true);
		SetMember(client, "_sessionId", "old-session");
		IDictionary regions = (IDictionary) FindMember(client, "InternalVoiceRegions", member => member is PropertyInfo property ? property.GetValue(client) : ((FieldInfo) member).GetValue(client))!;
		regions["test"] = null;
		BotEventHandler handler = CreateBotEventHandler();
		client.SocketClosed += async (sender, e) =>
		{
			await handler.HandleSocketClosed(new DiscordClientWrapper(sender), e.CloseCode, e.CloseMessage, DateTimeOffset.Now);
			object?[] entry = _logger.ReceivedCalls().First(call => call.GetMethodInfo().Name == nameof(ILogger.Log)).GetArguments();
			_firstCloseLog.TrySetResult($"{entry[0]}: {entry[2]}");
		};
		return client;
	}

	private BotEventHandler CreateBotEventHandler()
	{
		BotJobs jobs = new(Substitute.For<IVerifyServerNicknamesJob>(), Substitute.For<IAnnounceWeeklyWinnerJob>(), Substitute.For<IReportDeploymentJob>(), Substitute.For<IBackUpHallOfFameJob>(), Substitute.For<IMoveHallOfFameTanksJob>());
		return new BotEventHandler(Substitute.For<ICommandEventHandler>(), Substitute.For<IGuildMemberEventHandler>(), Substitute.For<IMessageEventHandler>(), jobs, Substitute.For<IPermissionCheckService>(), Substitute.For<ICatchUpService>(), _connectionState, _logger, Options.Create(new BotOptions()));
	}

	private static void SetMember(object target, string name, object value)
	{
		FindMember(target, name, member =>
		{
			if (member is PropertyInfo property)
			{
				property.SetValue(target, value);
			}
			else
			{
				((FieldInfo) member).SetValue(target, value);
			}

			return null;
		});
	}

	private static object? FindMember(object target, string name, Func<MemberInfo, object?> use)
	{
		for (Type? type = target.GetType(); type != null; type = type.BaseType)
		{
			MemberInfo? member = type.GetMember(name, MemberTypes.Property | MemberTypes.Field, AllMembers | BindingFlags.DeclaredOnly).FirstOrDefault();

			if (member != null)
			{
				return use(member);
			}
		}

		throw new MissingMemberException(target.GetType().Name, name);
	}
}
