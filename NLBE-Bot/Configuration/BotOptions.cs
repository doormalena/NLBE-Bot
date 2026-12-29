namespace NLBE_Bot.Configuration;

using Microsoft.Extensions.Options;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

internal class BotOptions : IValidatableObject
{
	/// <summary>
	/// The Discord user ID of the bot itself, used to recognise its own messages.
	/// </summary>
	[RequiredId]
	public ulong BotUserId
	{
		get; set;
	}

	[Required]
	[ValidateObjectMembers]
	public ChannelIdsOptions ChannelIds
	{
		get; set;
	} = new();

	/// <summary>
	/// The Wargaming IDs of the NLBE clans. Only replays of their members get into the Hall of Fame, and new members who are in one of
	/// these clans are asked to request the clan role from a deputy.
	/// </summary>
	[MinLength(1)]
	public long[] ClanIds
	{
		get; set;
	} = [];

	[Range(1, 300)]
	public int DiscordTimeOutInSeconds
	{
		get; set;
	} = 30;

	[Required]
	public string DiscordToken
	{
		get; set;
	} = string.Empty;

	[Required]
	public FeaturesOptions Features
	{
		get; set;
	} = new();


	[Required]
	[ValidateObjectMembers]
	public RoleIdsOptions RoleIds
	{
		get; set;
	} = new();

	public int NewPlayerWaitTimeInDays
	{
		get; set;
	} = 1;

	[RequiredId]
	public ulong ServerId
	{
		get; set;
	}

	[Required]
	[ValidateObjectMembers]
	public WotbApiOptions WotbApi
	{
		get; set;
	} = new();

	[Required]
	[ValidateObjectMembers]
	public WotInspectorApiOptions WotInspectorApi
	{
		get; set;
	} = new();

	[Required]
	[ValidateObjectMembers]
	public MapImagesOptions MapImages
	{
		get; set;
	} = new();

	[Required]
	[ValidateObjectMembers]
	public ReplaysOptions Replays
	{
		get; set;
	} = new();

	[Required]
	[ValidateObjectMembers]
	public NicknameCheckOptions NicknameCheck
	{
		get; set;
	} = new();

	/// <summary>
	/// BlitzKit is the fallback for tanks the WotB API doesn't know.
	/// </summary>
	[Required]
	[ValidateObjectMembers]
	public BlitzKitApiOptions BlitzKitApi
	{
		get; set;
	} = new();

	[Required]
	[ValidateObjectMembers]
	public BlitzstarsApiOptions BlitzstarsApi
	{
		get; set;
	} = new();

	/// <summary>
	/// Settings of the weekly event messages; all optional.
	/// </summary>
	public WeeklyEventOptions WeeklyEvent
	{
		get; set;
	} = new();

	/// <summary>
	/// Requires the IDs of enabled optional features. Runs after the attribute validation succeeded.
	/// </summary>
	public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
	{
		List<(bool Enabled, string Feature, string Name, ulong Value)> featureIds =
		[
			(Features.Polls, nameof(FeaturesOptions.Polls), $"{nameof(ChannelIds)}:{nameof(ChannelIdsOptions.Deputies)}", ChannelIds.Deputies),
			(Features.Polls, nameof(FeaturesOptions.Polls), $"{nameof(ChannelIds)}:{nameof(ChannelIdsOptions.DeputiesPolls)}", ChannelIds.DeputiesPolls),
			(Features.Polls, nameof(FeaturesOptions.Polls), $"{nameof(RoleIds)}:{nameof(RoleIdsOptions.DeputyNlbe)}", RoleIds.DeputyNlbe),
			(Features.Polls, nameof(FeaturesOptions.Polls), $"{nameof(RoleIds)}:{nameof(RoleIdsOptions.DeputyNlbe2)}", RoleIds.DeputyNlbe2),
			(Features.ReactionTools, nameof(FeaturesOptions.ReactionTools), $"{nameof(ChannelIds)}:{nameof(ChannelIdsOptions.TournamentLog)}", ChannelIds.TournamentLog),
			(Features.Tournaments, nameof(FeaturesOptions.Tournaments), $"{nameof(ChannelIds)}:{nameof(ChannelIdsOptions.TournamentLog)}", ChannelIds.TournamentLog),
			(Features.Tournaments, nameof(FeaturesOptions.Tournaments), $"{nameof(ChannelIds)}:{nameof(ChannelIdsOptions.TournamentSignUp)}", ChannelIds.TournamentSignUp),
			(Features.Tournaments, nameof(FeaturesOptions.Tournaments), $"{nameof(RoleIds)}:{nameof(RoleIdsOptions.TournamentDirectors)}", RoleIds.TournamentDirectors),
			(Features.WeeklyEvent, nameof(FeaturesOptions.WeeklyEvent), $"{nameof(ChannelIds)}:{nameof(ChannelIdsOptions.WeeklyEvent)}", ChannelIds.WeeklyEvent),
		];

		foreach ((bool enabled, string feature, string name, ulong value) in featureIds)
		{
			if (enabled && value == 0)
			{
				yield return new ValidationResult($"The {name} field must be configured with a valid Discord ID, because the {feature} feature is enabled.", [name]);
			}
		}
	}
}
