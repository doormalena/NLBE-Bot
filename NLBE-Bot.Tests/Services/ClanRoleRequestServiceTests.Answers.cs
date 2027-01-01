namespace NLBE_Bot.Tests.Services;

using Microsoft.Extensions.Logging;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Models;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using System.Collections.Generic;
using System.Linq;

/// <summary>
/// The answers on a request: who may give one, and what the bot does with it.
/// </summary>
public partial class ClanRoleRequestServiceTests
{
	private const string Yes = "\u2705";
	private const string No = "\u274C";
	private const ulong DeputyId = 501;
	private const ulong SecondDeputyId = 502;

	/// <summary>How an answer reaches the bot: at once, or found in the catch-up after the bot was offline.</summary>
	public enum Route
	{
		Live,
		CatchUp
	}

	public static IEnumerable<object[]> RefusedAnswers
	{
		get
		{
			ulong[][] roleSets =
			[
				[],
				[DeputyRoleId],
				[DiscordAdminRoleId],
				[DeputyNlbe2RoleId],
				[NlbeRoleId],
				[DeputyRoleId, DiscordAdminRoleId, DeputyNlbe2RoleId, NlbeRoleId, Nlbe2RoleId]
			];

			return from roles in roleSets
				   from route in new[] { Route.Live, Route.CatchUp }
				   from emoji in new[] { Yes, No }
				   select new object[] { route, emoji, roles };
		}
	}

	[TestMethod]
	[DataRow(Route.Live, NlbeClanId, "NLBE", DeputyNlbeRoleId, NlbeRoleId)]
	[DataRow(Route.CatchUp, NlbeClanId, "NLBE", DeputyNlbeRoleId, NlbeRoleId)]
	[DataRow(Route.Live, Nlbe2ClanId, "NLBE2", DeputyNlbe2RoleId, Nlbe2RoleId)]
	[DataRow(Route.CatchUp, Nlbe2ClanId, "NLBE2", DeputyNlbe2RoleId, Nlbe2RoleId)]
	public async Task Yes_GivesTheClanRole_WhenADeputyOfTheClanConfirms(Route route, long clanId, string clanTag, ulong deputyRoleId, ulong clanRoleId)
	{
		// Arrange.
		ArrangeRequest(clanId, clanTag);
		IDiscordUser deputy = CreateUser(DeputyId, deputyRoleId);

		// Act.
		await AnswerAsync(route, (Yes, deputy));

		// Assert.
		await _memberMock.Received(1).GrantRoleAsync(Arg.Is<IDiscordRole>(role => role!.Id == clanRoleId));
		await _memberMock.Received(1).GrantRoleAsync(Arg.Any<IDiscordRole>());
		await _requestMessageMock.Received(1).ModifyAsync(EmbedArg.Contains(MessageSeverity.Information, "<@123>", "**Test\\_Player**",
			$"\u2705 Bevestigd door Deputy 501 op 31-12-2026 om 13:05. De bot heeft de rol **{clanTag}** gegeven."));
		Assert.IsEmpty(_botState.GetClanRoleRequests());
		await VerifyNoReactionRemoved();
	}

	[TestMethod]
	[DynamicData(nameof(RefusedAnswers))]
	public async Task Answer_DoesNotCountAndIsRemoved_WhenItIsNotFromADeputyOfTheClan(Route route, string emoji, ulong[] roles)
	{
		// Arrange.
		ArrangeRequest();
		IDiscordUser user = CreateUser(DeputyId, roles);

		// Act.
		await AnswerAsync(route, (emoji, user));

		// Assert.
		await VerifyStillOpen();
		await _requestMessageMock.Received(1).DeleteReactionAsync(Arg.Is<IDiscordEmoji>(removed => removed!.Name == emoji), user);
	}

	[TestMethod]
	[DataRow(Route.Live)]
	[DataRow(Route.CatchUp)]
	public async Task Answer_UsesTheRolesDiscordHasNow_WhenTheCacheIsOutdated(Route route)
	{
		// Arrange.
		ArrangeRequest();
		IDiscordUser formerDeputy = CreateUser(DeputyId); // The role was just taken away,
		IDiscordMember cached = CreateMember(DeputyId, DeputyNlbeRoleId); // but the cache still has it.
		_guildMock.GetMemberAsync(DeputyId).Returns(cached);

		// Act.
		await AnswerAsync(route, (Yes, formerDeputy));

		// Assert.
		await VerifyStillOpen();
		await _requestMessageMock.ReceivedWithAnyArgs(1).DeleteReactionAsync(default!, default!);
	}

	[TestMethod]
	[DataRow(Route.Live, Yes)]
	[DataRow(Route.Live, No)]
	[DataRow(Route.CatchUp, Yes)]
	[DataRow(Route.CatchUp, No)]
	public async Task Answer_DoesNotCount_WhenTheMemberAnswersForThemselves(Route route, string emoji)
	{
		// Arrange.
		ArrangeRequest();
		IDiscordRole deputyRole = CreateRole(DeputyNlbeRoleId);
		_memberMock.Roles.Returns([deputyRole]);
		IDiscordUser self = Substitute.For<IDiscordUser>();
		self.Id.Returns(MemberId);

		// Act.
		await AnswerAsync(route, (emoji, self));

		// Assert.
		await VerifyStillOpen();
		await _requestMessageMock.ReceivedWithAnyArgs(1).DeleteReactionAsync(default!, self);
	}

	[TestMethod]
	[DataRow(Route.Live, true, false)]
	[DataRow(Route.Live, false, true)]
	[DataRow(Route.CatchUp, true, false)]
	[DataRow(Route.CatchUp, false, true)]
	public async Task Answer_DoesNotCount_WhenItIsFromABot(Route route, bool userIsBot, bool memberIsBot)
	{
		// Arrange.
		ArrangeRequest();
		IDiscordUser otherBot = CreateUser(DeputyId, DeputyNlbeRoleId);
		otherBot.IsBot.Returns(userIsBot);
		(await _guildMock.GetMemberFromDiscordAsync(DeputyId))!.IsBot.Returns(memberIsBot);

		// Act.
		await AnswerAsync(route, (Yes, otherBot));

		// Assert.
		await VerifyStillOpen();
		await _requestMessageMock.ReceivedWithAnyArgs(1).DeleteReactionAsync(default!, otherBot);
	}

	[TestMethod]
	[DataRow(Route.Live)]
	[DataRow(Route.CatchUp)]
	public async Task Answer_DoesNotCount_WhenTheUserLeftTheServer(Route route)
	{
		// Arrange.
		ArrangeRequest();
		IDiscordUser user = CreateUser(DeputyId, DeputyNlbeRoleId);
		_guildMock.GetMemberFromDiscordAsync(DeputyId).Returns((IDiscordMember?) null);

		// Act.
		await AnswerAsync(route, (Yes, user));

		// Assert.
		await VerifyStillOpen();
	}

	[TestMethod]
	[DataRow(Route.Live)]
	[DataRow(Route.CatchUp)]
	public async Task OwnReactions_AreLeftAlone_AndNeverCount(Route route)
	{
		// Arrange.
		ArrangeRequest();
		IDiscordUser bot = CreateUser(BotId, DeputyNlbeRoleId);

		// Act.
		await AnswerAsync(route, (Yes, bot), (No, bot));

		// Assert.
		await VerifyStillOpen();
		await VerifyNoReactionRemoved();
	}

	[TestMethod]
	[DataRow(Route.Live)]
	[DataRow(Route.CatchUp)]
	public async Task OtherEmoji_IsRemoved_WhenADeputyOfTheClanUsesIt(Route route)
	{
		// Arrange.
		ArrangeRequest();
		IDiscordUser deputy = CreateUser(DeputyId, DeputyNlbeRoleId);

		// Act.
		await AnswerAsync(route, ("\U0001F44D", deputy));

		// Assert.
		await VerifyStillOpen();
		await _requestMessageMock.Received(1).DeleteReactionAsync(Arg.Is<IDiscordEmoji>(removed => removed!.Name == "\U0001F44D"), deputy);
	}

	[TestMethod]
	public async Task Answer_StillDoesNotCount_WhenTheReactionCannotBeRemoved()
	{
		// Arrange.
		ArrangeRequest();
		InvalidOperationException exception = new("no Manage Messages");
		_requestMessageMock.DeleteReactionAsync(Arg.Any<IDiscordEmoji>(), Arg.Any<IDiscordUser>()).ThrowsAsync(exception);

		// Act.
		await AnswerAsync(Route.Live, (Yes, CreateUser(DeputyId, DeputyRoleId)));

		// Assert.
		await VerifyStillOpen();
		VerifyLogged(LogLevel.Error, "Could not remove the reaction", exception);
	}

	[TestMethod]
	[DataRow(Route.Live)]
	[DataRow(Route.CatchUp)]
	public async Task Yes_GivesNothing_WhenTheRolesCannotBeRead(Route route)
	{
		// Arrange.
		ArrangeRequest();
		IDiscordUser deputy = CreateUser(DeputyId, DeputyNlbeRoleId);
		_guildMock.GetMemberFromDiscordAsync(DeputyId).ThrowsAsync(new InvalidOperationException("Discord is down"));

		// Act.
		await AnswerAsync(route, (Yes, deputy));

		// Assert.
		await VerifyStillOpen();
		await VerifyNoReactionRemoved();
		await _requestMessageMock.Received(1).RespondAsync(EmbedArg.Contains(MessageSeverity.Warning, "reageer later opnieuw"));
	}

	[TestMethod]
	public async Task CatchUp_GivesNothing_WhenAnotherAnswerCannotBeChecked()
	{
		// Arrange.
		ArrangeRequest();
		IDiscordUser deputy = CreateUser(DeputyId, DeputyNlbeRoleId);
		IDiscordUser unknown = CreateUser(SecondDeputyId, DeputyNlbeRoleId);
		_guildMock.GetMemberFromDiscordAsync(SecondDeputyId).ThrowsAsync(new InvalidOperationException("Discord is down"));

		// Act.
		await AnswerAsync(Route.CatchUp, (Yes, deputy), (No, unknown));

		// Assert.
		await VerifyStillOpen();
	}

	[TestMethod]
	public async Task Answer_DoesNotCount_WhenTheDeputyRoleIsNoLongerConfigured()
	{
		// Arrange.
		ArrangeRequest();
		_options.RoleIds.DeputyNlbe = 0;

		// Act.
		await AnswerAsync(Route.Live, (Yes, CreateUser(DeputyId, 0UL, DeputyNlbeRoleId)));

		// Assert.
		await VerifyStillOpen();
	}

	[TestMethod]
	[DataRow(true, false, DisplayName = "A message the bot has no request for")]
	[DataRow(false, true, DisplayName = "A message somebody else wrote")]
	public async Task Answer_IsIgnored_WhenTheMessageIsNotAnOpenRequestOfTheBot(bool isUnknown, bool isFromSomebodyElse)
	{
		// Arrange.
		ArrangeRequest();
		_requestMessageMock.Author.Id.Returns(isFromSomebodyElse ? 77UL : BotId);

		if (isUnknown)
		{
			_botState.RemoveClanRoleRequest(MessageId);
		}

		// Act.
		await AnswerAsync(Route.Live, (Yes, CreateUser(DeputyId, DeputyNlbeRoleId)));

		// Assert.
		await _memberMock.DidNotReceiveWithAnyArgs().GrantRoleAsync(default!);
		await _requestMessageMock.DidNotReceiveWithAnyArgs().ModifyAsync(default!);
		await VerifyNoReactionRemoved();
	}

	[TestMethod]
	[DataRow(Yes, "niet meer op de server")]
	[DataRow(No, "niet meer op de server")]
	public async Task Answer_ClosesTheRequest_WhenTheMemberLeft(string emoji, string expectedReason)
	{
		// Arrange.
		ArrangeRequest();
		_guildMock.GetMemberFromDiscordAsync(MemberId).Returns((IDiscordMember?) null);

		// Act.
		await AnswerAsync(Route.Live, (emoji, CreateUser(DeputyId, DeputyNlbeRoleId)));

		// Assert.
		await VerifyClosedWithoutARole(expectedReason);
		Assert.IsNull(_botState.GetRefusedClanRole(MemberId));
	}

	[TestMethod]
	[DataRow(Yes, NlbeRoleId)]
	[DataRow(Yes, Nlbe2RoleId)]
	[DataRow(No, NlbeRoleId)]
	public async Task Answer_ClosesTheRequest_WhenTheMemberAlreadyHasAClanRole(string emoji, ulong roleId)
	{
		// Arrange.
		ArrangeRequest();
		IDiscordRole clanRole = CreateRole(roleId);
		_memberMock.Roles.Returns([clanRole]);

		// Act.
		await AnswerAsync(Route.Live, (emoji, CreateUser(DeputyId, DeputyNlbeRoleId)));

		// Assert.
		await VerifyClosedWithoutARole("heeft al een clanrol");
		Assert.IsNull(_botState.GetRefusedClanRole(MemberId));
	}

	[TestMethod]
	[DataRow(OtherClanId, "OTHER", DisplayName = "Another clan")]
	[DataRow(Nlbe2ClanId, "NLBE2", DisplayName = "The other NLBE clan, whose deputies did not confirm")]
	[DataRow(null, null, DisplayName = "No clan")]
	public async Task Yes_ClosesTheRequest_WhenThePlayerLeftTheClan(long? clanId, string? clanTag)
	{
		// Arrange.
		ArrangeRequest();
		ArrangeClan(clanId, clanTag);

		// Act.
		await AnswerAsync(Route.Live, (Yes, CreateUser(DeputyId, DeputyNlbeRoleId)));

		// Assert.
		await VerifyClosedWithoutARole("niet meer bij **NLBE**");
	}

	[TestMethod]
	public async Task Yes_ClosesTheRequest_WhenTheClanIsNoLongerConfigured()
	{
		// Arrange.
		ArrangeRequest();
		_options.ClanIds = [Nlbe2ClanId];

		// Act.
		await AnswerAsync(Route.Live, (Yes, CreateUser(DeputyId, DeputyNlbeRoleId)));

		// Assert.
		await VerifyClosedWithoutARole("niet meer bij **NLBE**");
	}

	[TestMethod]
	[DataRow(true, DisplayName = "Wargaming fails")]
	[DataRow(false, DisplayName = "Discord fails")]
	public async Task Yes_LeavesTheRequestOpen_WhenTheMemberCannotBeChecked(bool clanLookupFails)
	{
		// Arrange.
		ArrangeRequest();
		InvalidOperationException exception = new("down");

		if (clanLookupFails)
		{
			_clansRepositoryMock.GetAccountClanInfoAsync(AccountId).ThrowsAsync(exception);
		}
		else
		{
			_guildMock.GetMemberFromDiscordAsync(MemberId).ThrowsAsync(exception);
		}

		// Act.
		await AnswerAsync(Route.Live, (Yes, CreateUser(DeputyId, DeputyNlbeRoleId)));

		// Assert.
		await VerifyStillOpen();
		await _requestMessageMock.Received(1).RespondAsync("<@501>", EmbedArg.Contains(MessageSeverity.Warning, "Haal je reactie weg en reageer later opnieuw"));
	}

	[TestMethod]
	[DataRow(Route.Live)]
	[DataRow(Route.CatchUp)]
	public async Task No_RefusesTheRole_WhenADeputyOfTheClanRefuses(Route route)
	{
		// Arrange.
		ArrangeRequest();

		// Act.
		await AnswerAsync(route, (No, CreateUser(DeputyId, DeputyNlbeRoleId)));

		// Assert.
		await _requestMessageMock.Received(1).ModifyAsync(EmbedArg.Contains(MessageSeverity.Information, "\u274C Geweigerd door Deputy 501 op 31-12-2026 om 13:05. Het lid krijgt de rol **NLBE** niet."));
		await _memberMock.DidNotReceiveWithAnyArgs().GrantRoleAsync(default!);
		await _memberMock.DidNotReceiveWithAnyArgs().SendMessageAsync(default!);
		Assert.IsEmpty(_botState.GetClanRoleRequests());
		Assert.AreEqual("NLBE", _botState.GetRefusedClanRole(MemberId));
	}

	[TestMethod]
	public async Task No_RefusesTheRole_WhenTheMemberCannotBeChecked()
	{
		// Arrange.
		ArrangeRequest();
		_guildMock.GetMemberFromDiscordAsync(MemberId).ThrowsAsync(new InvalidOperationException("down"));

		// Act.
		await AnswerAsync(Route.Live, (No, CreateUser(DeputyId, DeputyNlbeRoleId)));

		// Assert.
		Assert.AreEqual("NLBE", _botState.GetRefusedClanRole(MemberId));
		Assert.IsEmpty(_botState.GetClanRoleRequests());
	}

	[TestMethod]
	public async Task No_IsFinal_WhenAnotherDeputyConfirmsLater()
	{
		// Arrange.
		ArrangeRequest();
		await AnswerAsync(Route.Live, (No, CreateUser(DeputyId, DeputyNlbeRoleId)));

		// Act.
		await AnswerAsync(Route.Live, (Yes, CreateUser(SecondDeputyId, DeputyNlbeRoleId)));
		await _service.CatchUpAnswersAsync(_guildMock);

		// Assert.
		await _memberMock.DidNotReceiveWithAnyArgs().GrantRoleAsync(default!);
	}

	[TestMethod]
	public async Task Answers_AreHandledOnce_WhenTwoDeputiesConfirmAtTheSameTime()
	{
		// Arrange.
		ArrangeRequest();
		TaskCompletionSource granting = new();
		_memberMock.GrantRoleAsync(Arg.Any<IDiscordRole>()).Returns(granting.Task);

		// Act.
		Task first = AnswerAsync(Route.Live, (Yes, CreateUser(DeputyId, DeputyNlbeRoleId)));
		Task second = AnswerAsync(Route.Live, (No, CreateUser(SecondDeputyId, DeputyNlbeRoleId)));
		granting.SetResult();
		await Task.WhenAll(first, second);

		// Assert.
		await _memberMock.Received(1).GrantRoleAsync(Arg.Any<IDiscordRole>());
		await _requestMessageMock.ReceivedWithAnyArgs(1).ModifyAsync(default!);
		Assert.IsNull(_botState.GetRefusedClanRole(MemberId));
	}

	[TestMethod]
	public async Task CatchUp_AsksTheDeputiesOnce_WhenTheyGaveBothAnswers()
	{
		// Arrange.
		ArrangeRequest();
		(string, IDiscordUser)[] answers = [(Yes, CreateUser(DeputyId, DeputyNlbeRoleId)), (No, CreateUser(SecondDeputyId, DeputyNlbeRoleId))];

		// Act.
		await AnswerAsync(Route.CatchUp, answers);
		await AnswerAsync(Route.CatchUp, answers);

		// Assert.
		await VerifyStillOpen();
		Assert.IsTrue(_botState.GetClanRoleRequest(MessageId)!.HasConflict);
		await _requestMessageMock.Received(1).RespondAsync("<@&21>", EmbedArg.Contains(MessageSeverity.Warning, "Overleg samen en laat één antwoord staan"));
	}

	[TestMethod]
	public async Task Conflict_IsNotSettled_ByAThirdAnswer()
	{
		// Arrange.
		await ArrangeConflictAsync();

		// Act.
		await _service.HandleReactionAddedAsync(_guildMock, MessageId, CreateUser(503, DeputyNlbeRoleId), CreateEmoji(Yes));

		// Assert.
		await VerifyStillOpen();
	}

	[TestMethod]
	[DataRow(Yes, 1)]
	[DataRow(No, 0)]
	public async Task ReactionRemoved_FollowsTheAnswerThatIsLeft_WhenThereWereBoth(string left, int expectedGrants)
	{
		// Arrange.
		await ArrangeConflictAsync();
		ArrangeReactions((left, CreateUser(DeputyId, DeputyNlbeRoleId)));

		// Act.
		await _service.HandleReactionRemovedAsync(_guildMock, MessageId);

		// Assert.
		await _memberMock.Received(expectedGrants).GrantRoleAsync(Arg.Any<IDiscordRole>());
		Assert.IsEmpty(_botState.GetClanRoleRequests());
		Assert.AreEqual(expectedGrants == 0 ? "NLBE" : null, _botState.GetRefusedClanRole(MemberId));
	}

	[TestMethod]
	public async Task ReactionRemoved_DoesNothing_WhenThereWereNoTwoAnswers()
	{
		// Arrange.
		ArrangeRequest();
		ArrangeReactions((Yes, CreateUser(DeputyId, DeputyNlbeRoleId)));

		// Act.
		await _service.HandleReactionRemovedAsync(_guildMock, MessageId);

		// Assert.
		await VerifyStillOpen();
	}

	[TestMethod]
	[DataRow(true, true, "<@&23>")]
	[DataRow(false, true, "<@&23>")]
	[DataRow(true, false, null)]
	public async Task Yes_AsksAnAdmin_WhenTheRoleCannotBeGiven(bool roleExists, bool adminRoleExists, string? expectedMention)
	{
		// Arrange.
		ArrangeRequest();
		_memberMock.GrantRoleAsync(Arg.Any<IDiscordRole>()).ThrowsAsync(new InvalidOperationException("no Manage Roles"));

		if (!roleExists)
		{
			_guildMock.GetRole(NlbeRoleId).Returns((IDiscordRole?) null);
		}

		if (!adminRoleExists)
		{
			_guildMock.GetRole(DiscordAdminRoleId).Returns((IDiscordRole?) null);
		}

		// Act.
		await AnswerAsync(Route.Live, (Yes, CreateUser(DeputyId, DeputyNlbeRoleId)));

		// Assert.
		string[] parts = ["Bevestigd door Deputy 501", "De bot kon de rol **NLBE** niet geven", "geef de rol met de hand"];
		await _requestMessageMock.Received(1).ModifyAsync(EmbedArg.Contains(MessageSeverity.Error, parts));
		await (expectedMention == null
			? _requestMessageMock.Received(1).RespondAsync(EmbedArg.Contains(MessageSeverity.Error, parts))
			: _requestMessageMock.Received(1).RespondAsync(expectedMention, EmbedArg.Contains(MessageSeverity.Error, parts)));
		Assert.IsEmpty(_botState.GetClanRoleRequests());
		_loggerMock.Received(1).Log(LogLevel.Error, Arg.Any<EventId>(), Arg.Is<object>(o => o!.ToString()!.Contains("Could not give the clan role NLBE")), Arg.Any<Exception>(), Arg.Any<Func<object, Exception?, string>>());
	}

	[TestMethod]
	public async Task Yes_GivesTheRoleOnce_WhenTheRequestCannotBeClosed()
	{
		// Arrange.
		ArrangeRequest();
		InvalidOperationException exception = new("edit failed");
		_requestMessageMock.ModifyAsync(Arg.Any<IDiscordEmbed>()).ThrowsAsync(exception);

		// Act.
		await AnswerAsync(Route.Live, (Yes, CreateUser(DeputyId, DeputyNlbeRoleId)));
		await AnswerAsync(Route.Live, (No, CreateUser(SecondDeputyId, DeputyNlbeRoleId)));

		// Assert.
		await _memberMock.Received(1).GrantRoleAsync(Arg.Any<IDiscordRole>());
		Assert.IsNull(_botState.GetRefusedClanRole(MemberId));
		VerifyLogged(LogLevel.Error, "Could not update the clan role request", exception);
	}

	[TestMethod]
	public async Task Answer_LeavesTheRequestOpen_WhenTheChannelMessageCannotBeWritten()
	{
		// Arrange.
		ArrangeRequest();
		_clansRepositoryMock.GetAccountClanInfoAsync(AccountId).ThrowsAsync(new InvalidOperationException("down"));
		InvalidOperationException exception = new("no access");
		_requestMessageMock.RespondAsync(Arg.Any<string>(), Arg.Any<IDiscordEmbed>()).ThrowsAsync(exception);

		// Act.
		await AnswerAsync(Route.Live, (Yes, CreateUser(DeputyId, DeputyNlbeRoleId)));

		// Assert.
		await VerifyStillOpen();
		VerifyLogged(LogLevel.Error, "Could not post a message about the clan role request", exception);
	}

	[TestMethod]
	public async Task CatchUp_ForgetsTheRequest_WhenItsMessageIsDeleted()
	{
		// Arrange.
		ArrangeRequest();
		_deputiesChannelMock.GetMessageFromDiscordAsync(MessageId).Returns((IDiscordMessage?) null);

		// Act.
		await _service.CatchUpAnswersAsync(_guildMock);

		// Assert.
		Assert.IsEmpty(_botState.GetClanRoleRequests());
	}

	[TestMethod]
	public async Task CatchUp_GoesOnWithTheNextRequest_WhenOneCannotBeRead()
	{
		// Arrange.
		InvalidOperationException exception = new("Discord is down");
		_botState.SetClanRoleRequest(new ClanRoleRequest { MessageId = 4000, MemberId = 124, ClanTag = "NLBE" });
		_deputiesChannelMock.GetMessageFromDiscordAsync(4000).ThrowsAsync(exception);
		ArrangeRequest();

		// Act.
		await AnswerAsync(Route.CatchUp, (Yes, CreateUser(DeputyId, DeputyNlbeRoleId)));

		// Assert.
		await _memberMock.Received(1).GrantRoleAsync(Arg.Any<IDiscordRole>());
		Assert.IsNotNull(_botState.GetClanRoleRequest(4000)); // Tried again on the next start or reconnect.
		VerifyLogged(LogLevel.Error, "Could not check the answers on the clan role request 4000", exception);
	}

	[TestMethod]
	public async Task CatchUp_LeavesTheRequestsAlone_WhenTheDeputiesChannelIsMissing()
	{
		// Arrange.
		ArrangeRequest();
		_guildMock.GetChannel(DeputiesChannelId).Returns((IDiscordChannel?) null);

		// Act.
		await _service.CatchUpAnswersAsync(_guildMock);

		// Assert.
		await VerifyStillOpen();
	}

	private void ArrangeRequest(long clanId = NlbeClanId, string clanTag = "NLBE")
	{
		ArrangeClan(clanId, clanTag);
		_botState.SetClanRoleRequest(new ClanRoleRequest
		{
			MessageId = MessageId,
			MemberId = MemberId,
			PlayerName = "Test_Player",
			AccountId = AccountId,
			ClanId = clanId,
			ClanTag = clanTag
		});
	}

	private async Task ArrangeConflictAsync()
	{
		ArrangeRequest();
		await AnswerAsync(Route.CatchUp, (Yes, CreateUser(DeputyId, DeputyNlbeRoleId)), (No, CreateUser(SecondDeputyId, DeputyNlbeRoleId)));
	}

	private async Task AnswerAsync(Route route, params (string Emoji, IDiscordUser User)[] answers)
	{
		if (route == Route.CatchUp)
		{
			ArrangeReactions(answers);
			await _service.CatchUpAnswersAsync(_guildMock);
			return;
		}

		foreach ((string emoji, IDiscordUser user) in answers)
		{
			await _service.HandleReactionAddedAsync(_guildMock, MessageId, user, CreateEmoji(emoji));
		}
	}

	private void ArrangeReactions(params (string Emoji, IDiscordUser User)[] answers)
	{
		List<IDiscordReaction> reactions = [];

		foreach (IGrouping<string, (string Emoji, IDiscordUser User)> group in answers.GroupBy(answer => answer.Emoji))
		{
			IDiscordEmoji emoji = CreateEmoji(group.Key);
			IDiscordReaction reaction = Substitute.For<IDiscordReaction>();
			reaction.Emoji.Returns(emoji);
			IDiscordUser[] users = [.. group.Select(answer => answer.User)];
			_requestMessageMock.GetReactionsAsync(emoji).Returns(users);
			reactions.Add(reaction);
		}

		_requestMessageMock.Reactions.Returns(reactions);
	}

	private static IDiscordEmoji CreateEmoji(string name)
	{
		IDiscordEmoji emoji = Substitute.For<IDiscordEmoji>();
		emoji.Name.Returns(name);
		return emoji;
	}

	/// <summary>A user who, according to Discord, has these roles at this moment.</summary>
	private IDiscordUser CreateUser(ulong id, params ulong[] roleIds)
	{
		IDiscordMember member = CreateMember(id, roleIds);
		_guildMock.GetMemberFromDiscordAsync(id).Returns(member);
		IDiscordUser user = Substitute.For<IDiscordUser>();
		user.Id.Returns(id);
		return user;
	}

	private static IDiscordMember CreateMember(ulong id, params ulong[] roleIds)
	{
		IDiscordRole[] roles = [.. roleIds.Select(CreateRole)];
		IDiscordMember member = Substitute.For<IDiscordMember>();
		member.Id.Returns(id);
		member.Mention.Returns($"<@{id}>");
		member.DisplayName.Returns($"[] Deputy {id}");
		member.Roles.Returns(roles);
		return member;
	}

	private async Task VerifyStillOpen()
	{
		await _memberMock.DidNotReceiveWithAnyArgs().GrantRoleAsync(default!);
		await _requestMessageMock.DidNotReceiveWithAnyArgs().ModifyAsync(default!);
		Assert.IsNotNull(_botState.GetClanRoleRequest(MessageId));
		Assert.IsNull(_botState.GetRefusedClanRole(MemberId));
	}

	private async Task VerifyClosedWithoutARole(string reason)
	{
		await _memberMock.DidNotReceiveWithAnyArgs().GrantRoleAsync(default!);
		await _requestMessageMock.Received(1).ModifyAsync(EmbedArg.Contains(MessageSeverity.Information, "Beantwoord door Deputy 501 op 31-12-2026 om 13:05", reason));
		Assert.IsEmpty(_botState.GetClanRoleRequests());
	}

	private async Task VerifyNoReactionRemoved()
	{
		await _requestMessageMock.DidNotReceiveWithAnyArgs().DeleteReactionAsync(default!, default!);
	}
}
