namespace NLBE_Bot.Tests.Models;

using DSharpPlus;
using DSharpPlus.Entities;
using DSharpPlus.Net;
using Microsoft.Extensions.Logging;
using NLBE_Bot.Configuration;
using NLBE_Bot.Models;
using NLBE_Bot.Services;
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
	private readonly TaskCompletionSource<(int Code, GatewayCloseRequest? Request)> _firstClose = new(TaskCreationOptions.RunContinuationsAsynchronously);

	private readonly ILoggerFactory _loggerFactory = LoggerFactory.Create(_ => { });
	private FakeDiscordGateway? _gateway;
	private DiscordClient? _client;

	public TestContext TestContext
	{
		get; set;
	} = null!;

	[TestCleanup]
	public void Cleanup()
	{
		_gateway?.Dispose(); // First: DSharpPlus waits for the other side when it closes a connection.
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
		(int _, GatewayCloseRequest? request) = await _firstClose.Task.WaitAsync(Patience, TestContext.CancellationToken);
		await _gateway.Reconnected.WaitAsync(Patience, TestContext.CancellationToken);

		// Assert.
		Assert.AreEqual(new GatewayCloseRequest(4001, "Too many heartbeats missed"), request, "The log must show the cause.");
		Assert.IsTrue(_gateway.ReceivedCloseCodes.TryPeek(out int sentCode));
		Assert.AreEqual(4000, sentCode);
	}

	[TestMethod]
	public async Task Refusal_DoesNotReconnectTheBot()
	{
		// Arrange.
		_gateway = new FakeDiscordGateway(FirstConnectionEnd.Refuse);
		DiscordClient client = CreateDiscordClient();

		// Act.
		await client.ConnectAsync().WaitAsync(Patience, TestContext.CancellationToken);
		(int code, GatewayCloseRequest? request) = await _firstClose.Task.WaitAsync(Patience, TestContext.CancellationToken);

		// Assert.
		Assert.AreEqual(4004, code);
		Assert.IsNull(request);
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
		IDictionary regions = (IDictionary) FindMember(client, "InternalVoiceRegions", member => member is PropertyInfo property ? property.GetValue(client) : ((FieldInfo) member).GetValue(client))!;
		regions["test"] = null;
		client.SocketClosed += (_, e) =>
		{
			_firstClose.TrySetResult((e.CloseCode, _connectionState.TakeCloseRequest()));
			return Task.CompletedTask;
		};
		return client;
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
