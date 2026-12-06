namespace NLBE_Bot.Tests.Configuration;

using Microsoft.Extensions.Options;
using NLBE_Bot.Configuration;

[TestClass]
public class BotOptionsValidationTests
{
	[TestMethod]
	public void Validate_Succeeds_WhenAllIdsAreConfigured()
	{
		// Act.
		ValidateOptionsResult result = Validate(CreateValidOptions());

		// Assert.
		Assert.IsTrue(result.Succeeded, result.FailureMessage);
	}

	[TestMethod]
	public void Validate_Fails_WhenServerIdIsMissing()
	{
		// Arrange.
		BotOptions options = CreateValidOptions();
		options.ServerId = 0;

		// Act.
		ValidateOptionsResult result = Validate(options);

		// Assert.
		Assert.IsTrue(result.Failed);
		StringAssert.Contains(result.FailureMessage, nameof(BotOptions.ServerId));
	}

	[TestMethod]
	public void Validate_Fails_WhenNestedChannelIdIsMissing()
	{
		// Arrange.
		BotOptions options = CreateValidOptions();
		options.ChannelIds.TournamentSignUp = 0;

		// Act.
		ValidateOptionsResult result = Validate(options);

		// Assert.
		Assert.IsTrue(result.Failed);
		StringAssert.Contains(result.FailureMessage, nameof(ChannelIdsOptions.TournamentSignUp));
	}

	[TestMethod]
	public void Validate_Fails_WhenNestedRoleIdIsMissing()
	{
		// Arrange.
		BotOptions options = CreateValidOptions();
		options.RoleIds.MustReadRules = 0;

		// Act.
		ValidateOptionsResult result = Validate(options);

		// Assert.
		Assert.IsTrue(result.Failed);
		StringAssert.Contains(result.FailureMessage, nameof(RoleIdsOptions.MustReadRules));
	}

	[TestMethod]
	public void Features_AreDisabledByDefault()
	{
		// Act.
		BotOptions options = new();

		// Assert.
		Assert.IsFalse(options.Features.Tournaments);
		Assert.IsFalse(options.Features.WeeklyEvent);
	}

	private static ValidateOptionsResult Validate(BotOptions options)
	{
		return new DataAnnotationValidateOptions<BotOptions>(Options.DefaultName).Validate(Options.DefaultName, options);
	}

	private static BotOptions CreateValidOptions()
	{
		return new()
		{
			DiscordToken = "token",
			ServerId = 1,
			ChannelIds = new()
			{
				BotTest = 1,
				Deputies = 2,
				DeputiesPolls = 3,
				General = 4,
				HallOfFame = 5,
				Log = 6,
				Maps = 7,
				MasteryReplays = 8,
				OldMembers = 9,
				Polls = 10,
				ReplayResults = 11,
				Rules = 12,
				TournamentSignUp = 13,
				WeeklyEvent = 14,
				Welcome = 15
			},
			RoleIds = new()
			{
				Members = 1,
				MustReadRules = 2,
				Noob = 3
			},
			WotbApi = new()
			{
				BaseUri = "https://api.wotblitz.eu/wotb",
				ApplicationId = "app"
			},
			WotInspectorApi = new()
			{
				BaseUri = "https://api.wotinspector.com"
			}
		};
	}
}
