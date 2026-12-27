namespace NLBE_Bot.Tests.Jobs;

using NLBE_Bot.Interfaces;
using NLBE_Bot.Jobs;
using NLBE_Bot.Models;
using NSubstitute;
using System;
using System.Threading.Tasks;

[TestClass]
public class BackUpHallOfFameJobTests
{
	private static readonly DateTime Now = new(2026, 12, 27, 17, 0, 0, DateTimeKind.Local);

	private IHallOfFameService _hallOfFameServiceMock = null!;
	private IDiscordGuild _guildMock = null!;
	private BackUpHallOfFameJob _job = null!;

	[TestInitialize]
	public void Setup()
	{
		_hallOfFameServiceMock = Substitute.For<IHallOfFameService>();
		_guildMock = Substitute.For<IDiscordGuild>();
		_job = new BackUpHallOfFameJob(_hallOfFameServiceMock);
	}

	[TestMethod]
	public void Constructor_ThrowsArgumentNullException_WhenTheServiceIsNull()
	{
		// Act & Assert.
		Assert.ThrowsExactly<ArgumentNullException>(() => new BackUpHallOfFameJob(null!));
	}

	[TestMethod]
	public async Task Execute_BacksUpAtTheStart_AndThenOncePerDay()
	{
		// Act.
		await _job.Execute(_guildMock, Now);
		await _job.Execute(_guildMock, Now.Date.AddDays(1).AddMinutes(-1));

		// Assert.
		await _hallOfFameServiceMock.Received(1).BackUpWhenChanged(_guildMock);

		// Act: the next day.
		await _job.Execute(_guildMock, Now.Date.AddDays(1));

		// Assert.
		await _hallOfFameServiceMock.Received(2).BackUpWhenChanged(_guildMock);
	}

	[TestMethod]
	public async Task Execute_TriesAgainAfterAnHour_WhenTheBackupFails()
	{
		// Arrange.
		_hallOfFameServiceMock.BackUpWhenChanged(_guildMock).Returns(Task.FromException(new HofBackupFailedException()), Task.CompletedTask);

		// Act.
		await Assert.ThrowsExactlyAsync<HofBackupFailedException>(() => _job.Execute(_guildMock, Now));
		await _job.Execute(_guildMock, Now.AddMinutes(59));

		// Assert.
		await _hallOfFameServiceMock.Received(1).BackUpWhenChanged(_guildMock);

		// Act: an hour later.
		await _job.Execute(_guildMock, Now.AddHours(1));

		// Assert.
		await _hallOfFameServiceMock.Received(2).BackUpWhenChanged(_guildMock);
	}
}
