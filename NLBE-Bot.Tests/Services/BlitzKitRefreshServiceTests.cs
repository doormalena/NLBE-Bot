namespace NLBE_Bot.Tests.Services;

using Microsoft.Extensions.Logging;
using NLBE_Bot.Services;
using NSubstitute;
using System;
using System.Threading;
using System.Threading.Tasks;
using WorldOfTanksBlitzApi.Interfaces;

[TestClass]
public class BlitzKitRefreshServiceTests
{
	private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

	private IBlitzKitRepository _repositoryMock = null!;
	private ILogger<BlitzKitRefreshService> _loggerMock = null!;

	public TestContext TestContext { get; set; } = null!;

	[TestInitialize]
	public void Setup()
	{
		_repositoryMock = Substitute.For<IBlitzKitRepository>();
		_loggerMock = Substitute.For<ILogger<BlitzKitRefreshService>>();
	}

	[TestMethod]
	public void Constructor_ThrowsArgumentNullException_WhenAnyDependencyIsNull()
	{
		// Act & Assert.
		Assert.ThrowsExactly<ArgumentNullException>(() => new BlitzKitRefreshService(null!, _loggerMock));
		Assert.ThrowsExactly<ArgumentNullException>(() => new BlitzKitRefreshService(_repositoryMock, null!));
	}

	[TestMethod]
	public async Task ExecuteAsync_RefreshesAtStartupAndAfterEveryInterval_AlsoWhenARefreshFails()
	{
		// Arrange.
		int refreshes = 0;
		TaskCompletionSource thirdRefresh = new(TaskCreationOptions.RunContinuationsAsynchronously);
		_repositoryMock.RefreshAsync().Returns(_ =>
		{
			refreshes++;

			if (refreshes == 3)
			{
				thirdRefresh.SetResult();
			}

			return refreshes == 1 ? Task.FromException(new InvalidOperationException("unexpected")) : Task.CompletedTask;
		});
		using BlitzKitRefreshService service = new(_repositoryMock, _loggerMock)
		{
			CheckInterval = TimeSpan.FromMilliseconds(1)
		};

		// Act.
		await service.StartAsync(TestContext.CancellationToken);
		await thirdRefresh.Task.WaitAsync(Timeout, TestContext.CancellationToken);
		await service.StopAsync(TestContext.CancellationToken);

		// Assert.
		_loggerMock.Received(1).Log(LogLevel.Error, Arg.Any<EventId>(), Arg.Any<object>(), Arg.Any<InvalidOperationException>(), Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task StopAsync_DoesNotWaitForADownload()
	{
		// Arrange.
		TaskCompletionSource download = new();
		_repositoryMock.RefreshAsync().Returns(download.Task);
		using BlitzKitRefreshService service = new(_repositoryMock, _loggerMock);
		await service.StartAsync(TestContext.CancellationToken);

		// Act & Assert.
		await service.StopAsync(TestContext.CancellationToken).WaitAsync(Timeout, TestContext.CancellationToken);
		_loggerMock.DidNotReceive().Log(LogLevel.Error, Arg.Any<EventId>(), Arg.Any<object>(), Arg.Any<Exception?>(), Arg.Any<Func<object, Exception?, string>>());
	}
}
