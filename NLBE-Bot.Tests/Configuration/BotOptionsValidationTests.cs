namespace NLBE_Bot.Tests.Configuration;

using Microsoft.Extensions.Options;
using NLBE_Bot.Configuration;

[TestClass]
public class BotOptionsValidationTests
{
	[TestMethod]
	public void Validate_Succeeds_WhenAllRequiredIdsAreConfigured()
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
		Assert.Contains(nameof(BotOptions.ServerId), result.FailureMessage);
	}

	[TestMethod]
	public void Validate_Fails_WhenThereAreNoClanIds()
	{
		// Arrange.
		BotOptions options = CreateValidOptions();
		options.ClanIds = [];

		// Act.
		ValidateOptionsResult result = Validate(options);

		// Assert.
		Assert.IsTrue(result.Failed);
		Assert.Contains(nameof(BotOptions.ClanIds), result.FailureMessage);
	}

	[TestMethod]
	public void Validate_Fails_WhenBotUserIdIsMissing()
	{
		// Arrange.
		BotOptions options = CreateValidOptions();
		options.BotUserId = 0;

		// Act.
		ValidateOptionsResult result = Validate(options);

		// Assert.
		Assert.IsTrue(result.Failed);
		Assert.Contains(nameof(BotOptions.BotUserId), result.FailureMessage);
	}

	[TestMethod]
	[DataRow(nameof(BotOptions.BlitzstarsApi))]
	[DataRow(nameof(BotOptions.BlitzKitApi))]
	[DataRow(nameof(BotOptions.MapImages))]
	public void Validate_Fails_WhenTheBaseUriOfAThirdPartySiteIsMissing(string site)
	{
		// Arrange.
		BotOptions options = CreateValidOptions();
		switch (site)
		{
			case nameof(BotOptions.BlitzstarsApi):
				options.BlitzstarsApi.BaseUri = string.Empty;
				break;
			case nameof(BotOptions.BlitzKitApi):
				options.BlitzKitApi.BaseUri = string.Empty;
				break;
			default:
				options.MapImages.BaseUri = string.Empty;
				break;
		}

		// Act.
		ValidateOptionsResult result = Validate(options);

		// Assert.
		Assert.IsTrue(result.Failed);
		Assert.Contains(site, result.FailureMessage);
		Assert.Contains("BaseUri", result.FailureMessage);
	}

	[TestMethod]
	public void Validate_Fails_WhenNestedChannelIdIsMissing()
	{
		// Arrange.
		BotOptions options = CreateValidOptions();
		options.ChannelIds.Rules = 0;

		// Act.
		ValidateOptionsResult result = Validate(options);

		// Assert.
		Assert.IsTrue(result.Failed);
		Assert.Contains(nameof(ChannelIdsOptions.Rules), result.FailureMessage);
	}

	[TestMethod]
	[DataRow(0, true)]
	[DataRow(1, false)]
	[DataRow(365, false)]
	[DataRow(366, true)]
	public void Validate_ChecksTheDaysBeforeARemovalProposal(int days, bool fails)
	{
		// Arrange.
		BotOptions options = CreateValidOptions();
		options.NicknameCheck.DaysBeforeRemovalProposal = days;

		// Act.
		ValidateOptionsResult result = Validate(options);

		// Assert.
		Assert.AreEqual(fails, result.Failed);
	}

	[TestMethod]
	[DataRow(nameof(RoleIdsOptions.MustReadRules))]
	[DataRow(nameof(RoleIdsOptions.Nlbe))]
	[DataRow(nameof(RoleIdsOptions.Administrator))]
	public void Validate_Fails_WhenNestedRoleIdIsMissing(string role)
	{
		// Arrange.
		BotOptions options = CreateValidOptions();
		typeof(RoleIdsOptions).GetProperty(role)!.SetValue(options.RoleIds, 0UL);

		// Act.
		ValidateOptionsResult result = Validate(options);

		// Assert.
		Assert.IsTrue(result.Failed);
		Assert.Contains(role, result.FailureMessage);
	}

	[TestMethod]
	public void Validate_Succeeds_WhenIdsOfDisabledFeaturesAreMissing()
	{
		// Arrange.
		BotOptions options = CreateValidOptions(); // All features are disabled by default.

		// Act.
		ValidateOptionsResult result = Validate(options);

		// Assert.
		Assert.AreEqual(0UL, options.ChannelIds.Deputies);
		Assert.AreEqual(0UL, options.ChannelIds.TournamentSignUp);
		Assert.AreEqual(0UL, options.ChannelIds.WeeklyEvent);
		Assert.AreEqual(0UL, options.ChannelIds.TournamentLog);
		Assert.IsTrue(result.Succeeded, result.FailureMessage);
	}

	[TestMethod]
	[DataRow(nameof(FeaturesOptions.Polls), "ChannelIds:Deputies")]
	[DataRow(nameof(FeaturesOptions.Polls), "ChannelIds:DeputiesPolls")]
	[DataRow(nameof(FeaturesOptions.Polls), "RoleIds:DeputyNlbe")]
	[DataRow(nameof(FeaturesOptions.Polls), "RoleIds:DeputyNlbe2")]
	[DataRow(nameof(FeaturesOptions.ReactionTools), "ChannelIds:TournamentLog")]
	[DataRow(nameof(FeaturesOptions.Tournaments), "ChannelIds:TournamentLog")]
	[DataRow(nameof(FeaturesOptions.Tournaments), "ChannelIds:TournamentSignUp")]
	[DataRow(nameof(FeaturesOptions.Tournaments), "RoleIds:TournamentDirectors")]
	[DataRow(nameof(FeaturesOptions.WeeklyEvent), "ChannelIds:WeeklyEvent")]
	public void Validate_Fails_WhenIdOfEnabledFeatureIsMissing(string feature, string id)
	{
		// Arrange.
		BotOptions options = CreateValidOptions();
		typeof(FeaturesOptions).GetProperty(feature)!.SetValue(options.Features, true);

		// Act.
		ValidateOptionsResult result = Validate(options);

		// Assert.
		Assert.IsTrue(result.Failed);
		Assert.Contains(id, result.FailureMessage);
		Assert.Contains(feature, result.FailureMessage);
	}

	[TestMethod]
	public void Validate_Succeeds_WhenEnabledFeaturesHaveTheirIds()
	{
		// Arrange.
		BotOptions options = CreateValidOptions();
		options.Features = new()
		{
			Polls = true,
			ReactionTools = true,
			Tournaments = true,
			WeeklyEvent = true
		};
		options.ChannelIds.DeputiesPolls = 21;
		options.ChannelIds.Deputies = 22;
		options.ChannelIds.TournamentLog = 23;
		options.ChannelIds.TournamentSignUp = 24;
		options.ChannelIds.WeeklyEvent = 25;
		options.RoleIds.DeputyNlbe = 20;
		options.RoleIds.DeputyNlbe2 = 21;
		options.RoleIds.TournamentDirectors = 22;

		// Act.
		ValidateOptionsResult result = Validate(options);

		// Assert.
		Assert.IsTrue(result.Succeeded, result.FailureMessage);
	}

	[TestMethod]
	public void Features_AreDisabledByDefault()
	{
		// Act.
		BotOptions options = new();

		// Assert.
		Assert.IsFalse(options.Features.Polls);
		Assert.IsFalse(options.Features.ReactionTools);
		Assert.IsFalse(options.Features.Tournaments);
		Assert.IsFalse(options.Features.WeeklyEvent);
	}

	private static ValidateOptionsResult Validate(BotOptions options)
	{
		return new DataAnnotationValidateOptions<BotOptions>(Options.DefaultName).Validate(Options.DefaultName, options);
	}

	/// <summary>
	/// Options with every always-required ID configured, and every feature disabled.
	/// </summary>
	private static BotOptions CreateValidOptions()
	{
		return new()
		{
			BotUserId = 1,
			ClanIds = [865],
			DiscordToken = "token",
			ServerId = 1,
			ChannelIds = new()
			{
				BotNotifications = 1,
				General = 2,
				HallOfFame = 3,
				MasteryReplays = 5,
				OldMembers = 6,
				ReplayResults = 7,
				Rules = 8,
				Welcome = 9
			},
			RoleIds = new()
			{
				Administrator = 1,
				Deputy = 2,
				DiscordAdmin = 3,
				Members = 4,
				MustReadRules = 5,
				Nlbe = 6,
				Nlbe2 = 7,
				Noob = 8
			},
			WotbApi = new()
			{
				BaseUri = "https://api.wotblitz.eu/wotb",
				ApplicationId = "app"
			},
			WotInspectorApi = new()
			{
				BaseUri = "https://api.wotinspector.com"
			},
			BlitzstarsApi = new()
			{
				BaseUri = "https://www.blitzstars.com/api"
			},
			BlitzKitApi = new()
			{
				BaseUri = "https://api.blitzkit.app"
			},
			MapImages = new()
			{
				BaseUri = "https://raw.githubusercontent.com/maps"
			}
		};
	}
}
