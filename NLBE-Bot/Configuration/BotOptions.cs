namespace NLBE_Bot.Configuration;

using Microsoft.Extensions.Options;
using System.ComponentModel.DataAnnotations;

internal class BotOptions
{
	[Required]
	[ValidateObjectMembers]
	public ChannelIdsOptions ChannelIds
	{
		get; set;
	} = new();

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

	public int HofWaitTimeInSeconds
	{
		get; set;
	} = 120;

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
}
