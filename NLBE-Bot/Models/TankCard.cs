namespace NLBE_Bot.Models;

using DSharpPlus.Entities;
using NLBE_Bot.Interfaces;

/// <summary>
/// What members see of a tank in the weekly event messages: its name (linking to its BlitzKit page), a picture and a line
/// with the nation, class, tier and type.
/// </summary>
/// <param name="Name">The name of the tank.</param>
/// <param name="Url">The BlitzKit page of the tank, or empty when it is not known.</param>
/// <param name="ImageUrl">The picture of the tank, or empty when it is not known.</param>
/// <param name="Details">E.g. <c>nation icon China · Medium Tank · Tier IX · Tech tree</c>, or empty when the tank is not known.</param>
internal sealed record TankCard(string Name, string Url, string ImageUrl, string Details)
{
	/// <summary>
	/// A card for a tank that is not known: it only has a name.
	/// </summary>
	public static TankCard Unknown(string name)
	{
		return new TankCard(name, string.Empty, string.Empty, string.Empty);
	}

	/// <summary>
	/// The card as an embed, to post with the announcement in the General channel.
	/// </summary>
	public IDiscordEmbed ToEmbed()
	{
		DiscordEmbedBuilder builder = new()
		{
			Color = Constants.WEEKLY_EVENT_COLOR
		};

		ApplyTo(builder);
		return new DiscordEmbedWrapper(builder.Build());
	}

	/// <summary>
	/// Sets the title, link, details line (when <paramref name="withDetails"/>) and picture of the card on <paramref name="builder"/>.
	/// </summary>
	public void ApplyTo(DiscordEmbedBuilder builder, bool withDetails = true)
	{
		builder.Title = Name.Replace("\\", string.Empty);

		if (Url.Length > 0)
		{
			builder.Url = Url;
		}

		if (ImageUrl.Length > 0)
		{
			builder.WithThumbnail(ImageUrl);
		}

		if (withDetails && Details.Length > 0)
		{
			builder.Description = Details;
		}
	}
}
