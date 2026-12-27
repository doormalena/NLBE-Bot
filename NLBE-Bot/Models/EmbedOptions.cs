namespace NLBE_Bot.Models;

using DSharpPlus.Entities;
using NLBE_Bot.Interfaces;
using System.Collections.Generic;

internal class EmbedOptions
{
	public string? Thumbnail
	{
		get; set;
	} = string.Empty;

	public string Content
	{
		get; set;
	} = string.Empty;

	public string Title
	{
		get; set;
	} = string.Empty;

	public string Description
	{
		get; set;
	} = string.Empty;

	public string Footer
	{
		get; set;
	} = string.Empty;

	public List<EmbedField> Fields
	{
		get; set;
	} = [];

	public List<IDiscordEmoji> Emojis
	{
		get; set;
	} = [];

	public string? ImageUrl
	{
		get; set;
	} = string.Empty;

	/// <summary>The tank whose picture is shown (see <c>MessageService.AddTankPicture</c>), or 0 for none.</summary>
	public long TankId
	{
		get; set;
	}

	public DiscordEmbedBuilder.EmbedAuthor Author
	{
		get; set;
	} = new();

	/// <summary>Decides the colour of the embed and the symbol in its title.</summary>
	public MessageSeverity Severity { get; set; } = MessageSeverity.Information;

	public bool IsForReplay
	{
		get; set;
	}
}
