namespace NLBE_Bot.Tests.Services;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NLBE_Bot.Configuration;
using NLBE_Bot.Helpers;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Models;
using NLBE_Bot.Services;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using WorldOfTanksBlitzApi;
using WorldOfTanksBlitzApi.Interfaces;
using WorldOfTanksBlitzApi.Models;

[TestClass]
public class ClanRoleRequestServiceTests
{
	private const long NlbeClanId = 865;
	private const long Nlbe2ClanId = 48814;
	private const long OtherClanId = 1;
	private const long AccountId = 42;
	private const ulong DeputiesChannelId = 10;
	private const ulong DeputyRoleId = 20;
	private const ulong DeputyNlbeRoleId = 21;
	private const ulong DeputyNlbe2RoleId = 22;
	private const ulong DiscordAdminRoleId = 23;
	private const ulong NlbeRoleId = 31;
	private const ulong Nlbe2RoleId = 32;

	private BotOptions _options = null!;
	private ILogger<ClanRoleRequestService> _loggerMock = null!;
	private IAccountsRepository _accountsRepositoryMock = null!;
	private IClansRepository _clansRepositoryMock = null!;
	private IDiscordGuild _guildMock = null!;
	private IDiscordChannel _deputiesChannelMock = null!;
	private IDiscordMember _memberMock = null!;
	private ClanRoleRequestService _service = null!;

	[TestInitialize]
	public void Setup()
	{
		_options = new()
		{
			ClanIds = [NlbeClanId, Nlbe2ClanId],
			ChannelIds = new()
			{
				Deputies = DeputiesChannelId
			},
			RoleIds = new()
			{
				Deputy = DeputyRoleId,
				DeputyNlbe = DeputyNlbeRoleId,
				DeputyNlbe2 = DeputyNlbe2RoleId,
				DiscordAdmin = DiscordAdminRoleId,
				Nlbe = NlbeRoleId,
				Nlbe2 = Nlbe2RoleId
			}
		};
		_loggerMock = Substitute.For<ILogger<ClanRoleRequestService>>();
		_accountsRepositoryMock = Substitute.For<IAccountsRepository>();
		_clansRepositoryMock = Substitute.For<IClansRepository>();
		_deputiesChannelMock = Substitute.For<IDiscordChannel>();
		_guildMock = Substitute.For<IDiscordGuild>();
		_guildMock.GetChannel(DeputiesChannelId).Returns(_deputiesChannelMock);

		foreach (ulong roleId in new[] { DeputyRoleId, DeputyNlbeRoleId, DeputyNlbe2RoleId, DiscordAdminRoleId })
		{
			IDiscordRole role = CreateRole(roleId);
			_guildMock.GetRole(roleId).Returns(role);
		}

		_memberMock = Substitute.For<IDiscordMember>();
		_memberMock.Mention.Returns("<@123>");
		_memberMock.Username.Returns("DiscordUser");
		_memberMock.DisplayName.Returns("[] Test_Player");
		_memberMock.Roles.Returns([]);
		ArrangeClan(NlbeClanId, "NLBE");

		_service = new ClanRoleRequestService(Options.Create(_options), _loggerMock, _accountsRepositoryMock, _clansRepositoryMock);
	}

	[TestMethod]
	[DataRow(NlbeClanId, "NLBE", "<@&21> <@&23>")]
	[DataRow(Nlbe2ClanId, "NLBE2", "<@&22> <@&23>")]
	public async Task RequestClanRoleAsync_AsksTheDeputiesOfTheClanAndTheAdmins_WhenThePlayerIsInAnNlbeClan(long clanId, string clanTag, string expectedMention)
	{
		// Arrange.
		ArrangeClan(clanId, clanTag);

		// Act.
		bool requested = await _service.RequestClanRoleAsync(_guildMock, _memberMock);

		// Assert.
		Assert.IsTrue(requested);
		string title = MessageStyle.AddSymbol(MessageSeverity.Warning, "Clanrol controleren");
		string text = $"<@123> gaf bij de registratie de spelersnaam **Test\\_Player** op. Die speler zit in het spel bij **{clanTag}**, maar het lid heeft de clanrol nog niet.\n\n" +
			"**Deputies:** controleer of het account echt van dit lid is en meld dat hier.\n" +
			$"**Discord-admins:** geef na die bevestiging de rol **{clanTag}**. De bot zet de clantag er daarna zelf bij.";
		await _deputiesChannelMock.Received(1).SendMessageAsync(expectedMention, Arg.Is<IDiscordEmbed>(embed => embed!.Title == title && embed.Description == text));
		await _deputiesChannelMock.Received(1).SendMessageAsync(expectedMention, EmbedArg.Contains(MessageSeverity.Warning, clanTag));
		VerifyLogged(LogLevel.Information, "Asked the deputies to check DiscordUser");
	}

	[TestMethod]
	[DataRow(NlbeClanId, "NLBE", 0UL, DisplayName = "The deputy role of the clan is not configured")]
	[DataRow(NlbeClanId, "NLBE", 99UL, DisplayName = "The deputy role of the clan does not exist")]
	[DataRow(Nlbe2ClanId, "RENAMED", DeputyNlbeRoleId, DisplayName = "A configured clan without a deputy role of its own")]
	public async Task RequestClanRoleAsync_AsksAllDeputies_WhenTheClanHasNoDeputyRole(long clanId, string clanTag, ulong deputyNlbeRoleId)
	{
		// Arrange.
		_options.RoleIds.DeputyNlbe = deputyNlbeRoleId;
		_guildMock.GetRole(0).Returns((IDiscordRole?) null);
		_guildMock.GetRole(99).Returns((IDiscordRole?) null);
		ArrangeClan(clanId, clanTag);

		// Act.
		bool requested = await _service.RequestClanRoleAsync(_guildMock, _memberMock);

		// Assert.
		Assert.IsTrue(requested);
		await _deputiesChannelMock.Received(1).SendMessageAsync("<@&20> <@&23>", Arg.Any<IDiscordEmbed>());
	}

	[TestMethod]
	[DataRow(false, true, "<@&23>", "Deputy role is missing", DisplayName = "No deputy role: only the Discord admins")]
	[DataRow(true, false, "<@&21>", "Discord admin role is missing", DisplayName = "No Discord admin role: only the deputies")]
	public async Task RequestClanRoleAsync_MentionsTheOtherRole_WhenOneIsMissing(bool deputiesExist, bool adminsExist, string expectedMention, string expectedLog)
	{
		// Arrange.
		if (!deputiesExist)
		{
			_guildMock.GetRole(DeputyNlbeRoleId).Returns((IDiscordRole?) null);
			_guildMock.GetRole(DeputyRoleId).Returns((IDiscordRole?) null);
		}

		if (!adminsExist)
		{
			_guildMock.GetRole(DiscordAdminRoleId).Returns((IDiscordRole?) null);
		}

		// Act.
		bool requested = await _service.RequestClanRoleAsync(_guildMock, _memberMock);

		// Assert.
		Assert.IsTrue(requested);
		await _deputiesChannelMock.Received(1).SendMessageAsync(expectedMention, Arg.Any<IDiscordEmbed>());
		VerifyLogged(LogLevel.Error, expectedLog);
	}

	[TestMethod]
	public async Task RequestClanRoleAsync_PostsWithoutAMention_WhenNoneOfTheRolesExists()
	{
		// Arrange.
		_guildMock.GetRole(Arg.Any<ulong>()).Returns((IDiscordRole?) null);

		// Act.
		bool requested = await _service.RequestClanRoleAsync(_guildMock, _memberMock);

		// Assert.
		Assert.IsTrue(requested);
		await _deputiesChannelMock.Received(1).SendMessageAsync(EmbedArg.Contains(MessageSeverity.Warning, "NLBE"));
		VerifyLogged(LogLevel.Error, "Deputy role is missing");
	}

	[TestMethod]
	[DataRow(OtherClanId, "OTHER", DisplayName = "Another clan")]
	[DataRow(null, null, DisplayName = "No clan")]
	public async Task RequestClanRoleAsync_AsksNothing_WhenThePlayerIsNotInAnNlbeClan(long? clanId, string? clanTag)
	{
		// Arrange.
		ArrangeClan(clanId, clanTag);

		// Act.
		bool requested = await _service.RequestClanRoleAsync(_guildMock, _memberMock);

		// Assert.
		Assert.IsFalse(requested);
		await VerifyNothingPosted();
	}

	[TestMethod]
	public async Task RequestClanRoleAsync_AsksNothing_WhenThereIsNoClanInformation()
	{
		// Arrange.
		_clansRepositoryMock.GetAccountClanInfoAsync(AccountId).Returns((WotbAccountClanInfo?) null);

		// Act.
		bool requested = await _service.RequestClanRoleAsync(_guildMock, _memberMock);

		// Assert.
		Assert.IsFalse(requested);
		await VerifyNothingPosted();
	}

	[TestMethod]
	public async Task RequestClanRoleAsync_AsksNothing_WhenNoWotbPlayerMatches()
	{
		// Arrange.
		_accountsRepositoryMock.SearchByNameAsync(SearchType.Exact, "Test_Player", 1).Returns([]);

		// Act.
		bool requested = await _service.RequestClanRoleAsync(_guildMock, _memberMock);

		// Assert.
		Assert.IsFalse(requested);
		await VerifyNothingPosted();
	}

	[TestMethod]
	[DataRow(NlbeRoleId)]
	[DataRow(Nlbe2RoleId)]
	public async Task RequestClanRoleAsync_AsksNothing_WhenTheMemberHasAClanRole(ulong roleId)
	{
		// Arrange.
		IDiscordRole clanRole = CreateRole(roleId);
		_memberMock.Roles.Returns([clanRole]);

		// Act.
		bool requested = await _service.RequestClanRoleAsync(_guildMock, _memberMock);

		// Assert.
		Assert.IsFalse(requested);
		await VerifyNothingPosted();
		await _accountsRepositoryMock.DidNotReceiveWithAnyArgs().SearchByNameAsync(default, default!, default);
	}

	[TestMethod]
	public async Task RequestClanRoleAsync_LogsAWarning_WhenTheClanLookupFails()
	{
		// Arrange.
		InvalidOperationException exception = new("API down");
		_clansRepositoryMock.GetAccountClanInfoAsync(AccountId).ThrowsAsync(exception);

		// Act.
		bool requested = await _service.RequestClanRoleAsync(_guildMock, _memberMock);

		// Assert.
		Assert.IsFalse(requested);
		await VerifyNothingPosted();
		VerifyLogged(LogLevel.Warning, "Could not look up the clan of DiscordUser", exception);
	}

	[TestMethod]
	public async Task RequestClanRoleAsync_LogsAnError_WhenTheDeputiesChannelIsMissing()
	{
		// Arrange.
		_guildMock.GetChannel(DeputiesChannelId).Returns((IDiscordChannel?) null);

		// Act.
		bool requested = await _service.RequestClanRoleAsync(_guildMock, _memberMock);

		// Assert.
		Assert.IsFalse(requested);
		VerifyLogged(LogLevel.Error, "Deputies channel is missing");
	}

	[TestMethod]
	public async Task RequestClanRoleAsync_LogsAnError_WhenThePostFails()
	{
		// Arrange.
		InvalidOperationException exception = new("no access");
		_deputiesChannelMock.SendMessageAsync(Arg.Any<string>(), Arg.Any<IDiscordEmbed>()).ThrowsAsync(exception);

		// Act.
		bool requested = await _service.RequestClanRoleAsync(_guildMock, _memberMock);

		// Assert.
		Assert.IsFalse(requested);
		VerifyLogged(LogLevel.Error, "Could not ask the deputies to check DiscordUser", exception);
	}

	[TestMethod]
	public void Constructor_ThrowsArgumentNullException_WhenAnyDependencyIsNull()
	{
		// Arrange.
		IOptions<BotOptions> options = Options.Create(_options);

		// Act & Assert.
		Assert.ThrowsExactly<ArgumentNullException>(() => new ClanRoleRequestService(null!, _loggerMock, _accountsRepositoryMock, _clansRepositoryMock));
		Assert.ThrowsExactly<ArgumentNullException>(() => new ClanRoleRequestService(options, null!, _accountsRepositoryMock, _clansRepositoryMock));
		Assert.ThrowsExactly<ArgumentNullException>(() => new ClanRoleRequestService(options, _loggerMock, null!, _clansRepositoryMock));
		Assert.ThrowsExactly<ArgumentNullException>(() => new ClanRoleRequestService(options, _loggerMock, _accountsRepositoryMock, null!));
	}

	private void ArrangeClan(long? clanId, string? clanTag)
	{
		_accountsRepositoryMock.SearchByNameAsync(SearchType.Exact, "Test_Player", 1).Returns([new WotbAccountListItem { Nickname = "Test_Player", AccountId = AccountId }]);
		_clansRepositoryMock.GetAccountClanInfoAsync(AccountId).Returns(new WotbAccountClanInfo
		{
			ClanId = clanId,
			Clan = new WotbClanInfo { Tag = clanTag! }
		});
	}

	private static IDiscordRole CreateRole(ulong roleId)
	{
		IDiscordRole role = Substitute.For<IDiscordRole>();
		role.Id.Returns(roleId);
		role.Mention.Returns($"<@&{roleId}>");
		return role;
	}

	private async Task VerifyNothingPosted()
	{
		await _deputiesChannelMock.DidNotReceiveWithAnyArgs().SendMessageAsync(Arg.Any<string>(), Arg.Any<IDiscordEmbed>());
		await _deputiesChannelMock.DidNotReceiveWithAnyArgs().SendMessageAsync(Arg.Any<IDiscordEmbed>());
	}

	private void VerifyLogged(LogLevel level, string text, Exception? exception = null)
	{
		_loggerMock.Received(1).Log(
			level,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains(text)),
			exception,
			Arg.Any<Func<object, Exception?, string>>());
	}
}
