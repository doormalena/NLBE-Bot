namespace WorldOfTanksBlitzApi.Models;

using System.Collections.Generic;
using System.Text.Json.Serialization;
using WorldOfTanksBlitzApi.Tools;

public class WotbClanInfo : WotbClanListItem
{
	[JsonInclude, JsonPropertyName("members_ids")]
	public List<int> MemberIds
	{
		get; internal set;
	} = [];

	[JsonInclude, JsonPropertyName("motto")]
	public string Motto
	{
		get; internal set;
	} = string.Empty;

	[JsonInclude, JsonPropertyName("description")]
	public string Description
	{
		get; internal set;
	} = string.Empty;

	[JsonInclude, JsonPropertyName("members")]
	[JsonConverter(typeof(KeyedObjectOrArrayConverter<WotbClanMember>))]
	public List<WotbClanMember> Members
	{
		get; internal set;
	} = [];
}
