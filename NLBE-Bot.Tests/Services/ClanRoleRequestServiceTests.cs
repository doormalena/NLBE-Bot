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
public partial class ClanRoleRequestServiceTests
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
	private const ulong MemberId = 123;
	private const ulong BotId = 900;
	private const ulong MessageId = 5000;

	private BotOptions _options = null!;
	private ILogger<ClanRoleRequestService> _loggerMock = null!;
	private IAccountsRepository _accountsRepositoryMock = null!;
	private IClansRepository _clansRepositoryMock = null!;
	private IDiscordGuild _guildMock = null!;
	private IDiscordChannel _deputiesChannelMock = null!;
	private IDiscordMember _memberMock = null!;
	private IDiscordMessage _requestMessageMock = null!;
	private BotState _botState = null!;
	private ClanRoleRequestService _service = null!;

	[TestInitialize]
	public void Setup()
	{
		_options = new()
		{
			BotUserId = BotId,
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

		foreach (ulong roleId in new[] { DeputyRoleId, DeputyNlbeRoleId, DeputyNlbe2RoleId, DiscordAdminRoleId, NlbeRoleId, Nlbe2RoleId })
		{
			IDiscordRole role = CreateRole(roleId);
			_guildMock.GetRole(roleId).Returns(role);
		}

		_memberMock = Substitute.For<IDiscordMember>();
		_memberMock.Id.Returns(MemberId);
		_memberMock.Mention.Returns("<@123>");
		_memberMock.Username.Returns("DiscordUser");
		_memberMock.DisplayName.Returns("[] Test_Player");
		_memberMock.Roles.Returns([]);
		ArrangeClan(NlbeClanId, "NLBE");

		_guildMock.GetMemberFromDiscordAsync(MemberId).Returns(_memberMock);
		_requestMessageMock = Substitute.For<IDiscordMessage>();
		_requestMessageMock.Id.Returns(MessageId);
		_requestMessageMock.Author.Id.Returns(BotId);
		_requestMessageMock.Reactions.Returns([]);
		_deputiesChannelMock.SendMessageAsync(Arg.Any<string>(), Arg.Any<IDiscordEmbed>()).Returns(_requestMessageMock);
		_deputiesChannelMock.GetMessageFromDiscordAsync(MessageId).Returns(_requestMessageMock);
		_botState = new BotState(Substitute.For<ILogger<BotState>>(), autoSave: false);
		TimeProvider timeProvider = Substitute.For<TimeProvider>();
		timeProvider.GetUtcNow().Returns(new DateTimeOffset(2026, 12, 31, 13, 5, 0, TimeSpan.Zero));
		timeProvider.LocalTimeZone.Returns(TimeZoneInfo.Utc);

		_service = new ClanRoleRequestService(Options.Create(_options), _loggerMock, _accountsRepositoryMock, _clansRepositoryMock, _botState, timeProvider);
	}

	[TestMethod]
	[DataRow(NlbeClanId, "NLBE", "<@&21>")]
	[DataRow(Nlbe2ClanId, "NLBE2", "<@&22>")]
	public async Task RequestClanRoleAsync_AsksTheDeputiesOfTheClanToAnswer_WhenThePlayerIsInAnNlbeClan(long clanId, string clanTag, string expectedMention)
	{
		// Arrange.
		ArrangeClan(clanId, clanTag);

		// Act.
		bool requested = await _service.RequestClanRoleAsync(_guildMock, _memberMock);

		// Assert.
		Assert.IsTrue(requested);
		string title = MessageStyle.AddSymbol(MessageSeverity.Warning, "Clanrol controleren");
		string text = $"<@123> gaf bij de registratie de spelersnaam **Test\\_Player** op. Die speler zit in het spel bij **{clanTag}**, maar het lid heeft de clanrol nog niet.\n\n" +
			"Controleer of het account echt van dit lid is en reageer op dit bericht:\n" +
			$"\u2705 het klopt: de bot geeft de rol **{clanTag}**\n" +
			"\u274C het klopt niet: het lid krijgt de rol niet";
		await _deputiesChannelMock.Received(1).SendMessageAsync(expectedMention, Arg.Is<IDiscordEmbed>(embed => embed!.Title == title && embed.Description == text));
		await _deputiesChannelMock.Received(1).SendMessageAsync(expectedMention, EmbedArg.Contains(MessageSeverity.Warning, clanTag));
		Received.InOrder(() =>
		{
			_requestMessageMock.CreateReactionAsync(Arg.Is<IDiscordEmoji>(emoji => emoji!.Name == Yes));
			_requestMessageMock.CreateReactionAsync(Arg.Is<IDiscordEmoji>(emoji => emoji!.Name == No));
		});
		Assert.AreEqual(new ClanRoleRequest { MessageId = MessageId, MemberId = MemberId, PlayerName = "Test_Player", AccountId = AccountId, ClanId = clanId, ClanTag = clanTag }, _botState.GetClanRoleRequest(MessageId));
		VerifyLogged(LogLevel.Information, "Asked the deputies to confirm DiscordUser");
	}

	[TestMethod]
	[DataRow(NlbeClanId, "NLBE", 0UL, DisplayName = "The deputy role of the clan is not configured")]
	[DataRow(NlbeClanId, "NLBE", 99UL, DisplayName = "The deputy role of the clan does not exist")]
	[DataRow(Nlbe2ClanId, "RENAMED", DeputyNlbeRoleId, DisplayName = "A configured clan without a deputy role of its own")]
	public async Task RequestClanRoleAsync_AsksAnAdminToGiveTheRole_WhenTheClanHasNoDeputyRole(long clanId, string clanTag, ulong deputyNlbeRoleId)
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
		await _deputiesChannelMock.Received(1).SendMessageAsync("<@&20> <@&23>", EmbedArg.Contains(MessageSeverity.Warning, "**Discord-admins:** geef na die bevestiging de rol"));
		await _requestMessageMock.DidNotReceiveWithAnyArgs().CreateReactionAsync(default!);
		Assert.IsEmpty(_botState.GetClanRoleRequests()); // Nobody can answer it.
	}

	[TestMethod]
	[DataRow(false, true, "<@&23>", "Deputy role is missing", DisplayName = "No deputy role: only the Discord admins")]
	[DataRow(true, false, "<@&20>", "Discord admin role is missing", DisplayName = "No Discord admin role: only the deputies")]
	public async Task RequestClanRoleAsync_MentionsTheOtherRole_WhenOneIsMissing(bool deputiesExist, bool adminsExist, string expectedMention, string expectedLog)
	{
		// Arrange.
		_guildMock.GetRole(DeputyNlbeRoleId).Returns((IDiscordRole?) null);

		if (!deputiesExist)
		{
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
		VerifyLogged(LogLevel.Error, "Could not ask the deputies to confirm DiscordUser", exception);
	}

	[TestMethod]
	public void Constructor_ThrowsArgumentNullException_WhenAnyDependencyIsNull()
	{
		// Arrange.
		IOptions<BotOptions> options = Options.Create(_options);

		// Act & Assert.
		BotState botState = _botState;
		TimeProvider time = TimeProvider.System;
		Assert.ThrowsExactly<ArgumentNullException>(() => new ClanRoleRequestService(null!, _loggerMock, _accountsRepositoryMock, _clansRepositoryMock, botState, time));
		Assert.ThrowsExactly<ArgumentNullException>(() => new ClanRoleRequestService(options, null!, _accountsRepositoryMock, _clansRepositoryMock, botState, time));
		Assert.ThrowsExactly<ArgumentNullException>(() => new ClanRoleRequestService(options, _loggerMock, null!, _clansRepositoryMock, botState, time));
		Assert.ThrowsExactly<ArgumentNullException>(() => new ClanRoleRequestService(options, _loggerMock, _accountsRepositoryMock, null!, botState, time));
		Assert.ThrowsExactly<ArgumentNullException>(() => new ClanRoleRequestService(options, _loggerMock, _accountsRepositoryMock, _clansRepositoryMock, null!, time));
		Assert.ThrowsExactly<ArgumentNullException>(() => new ClanRoleRequestService(options, _loggerMock, _accountsRepositoryMock, _clansRepositoryMock, botState, null!));
	}

	[TestMethod]
	public async Task RequestClanRoleAsync_StillCounts_WhenTheReactionsCannotBeAdded()
	{
		// Arrange.
		InvalidOperationException exception = new("no Add Reactions");
		_requestMessageMock.CreateReactionAsync(Arg.Any<IDiscordEmoji>()).ThrowsAsync(exception);

		// Act.
		bool requested = await _service.RequestClanRoleAsync(_guildMock, _memberMock);

		// Assert.
		Assert.IsTrue(requested);
		Assert.IsNotNull(_botState.GetClanRoleRequest(MessageId)); // The deputies can add the reactions themselves.
		VerifyLogged(LogLevel.Error, "Could not add the reactions to the clan role request for DiscordUser", exception);
	}

	[TestMethod]
	public async Task RequestClanRoleAsync_MakesTheEarlierRequestUnanswerable_WhenItsMessageCannotBeRead()
	{
		// Arrange.
		_botState.SetClanRoleRequest(new ClanRoleRequest { MessageId = 4000, MemberId = MemberId, ClanTag = "NLBE" });
		_deputiesChannelMock.GetMessageFromDiscordAsync(4000).ThrowsAsync(new InvalidOperationException("Discord is down"));

		// Act.
		await _service.RequestClanRoleAsync(_guildMock, _memberMock);

		// Assert.
		Assert.IsNull(_botState.GetClanRoleRequest(4000)); // Otherwise it could still be confirmed after a refusal of the new one.
	}

	[TestMethod]
	public async Task RequestClanRoleAsync_ClosesTheEarlierRequest_WhenTheMemberIsAskedAboutAgain()
	{
		// Arrange.
		IDiscordMessage earlierMessage = Substitute.For<IDiscordMessage>();
		earlierMessage.Author.Id.Returns(BotId);
		_deputiesChannelMock.GetMessageFromDiscordAsync(4000).Returns(earlierMessage);
		_botState.SetClanRoleRequest(new ClanRoleRequest { MessageId = 4000, MemberId = MemberId, PlayerName = "Old", ClanTag = "NLBE" });
		_botState.SetClanRoleRequest(new ClanRoleRequest { MessageId = 4001, MemberId = 124, PlayerName = "Other", ClanTag = "NLBE" });

		// Act.
		await _service.RequestClanRoleAsync(_guildMock, _memberMock);

		// Assert.
		CollectionAssert.AreEquivalent(new ulong[] { 4001, MessageId }, _botState.GetClanRoleRequests().Select(request => request.MessageId).ToArray());
		await earlierMessage.Received(1).ModifyAsync(EmbedArg.Contains(MessageSeverity.Information, "vervangen door een nieuwer verzoek"));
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
