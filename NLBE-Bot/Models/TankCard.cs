namespace NLBE_Bot.Models;

using DSharpPlus.Entities;
using NLBE_Bot.Interfaces;

/// <summary>
/// What members see of a tank in the weekly event messages and on the replay cards: its name (linking to its BlitzKit page), a picture and a line
/// with the nation, class, tier and type.
/// </summary>
/// <param name="Name">The name of the tank.</param>
/// <param name="Url">The BlitzKit page of the tank, or empty when it is not known.</param>
/// <param name="ImageUrl">The picture of the tank, or empty when it is not known.</param>
/// <param name="Details">E.g. <c>nation icon China · Medium Tank · Tier IX · Tech tree</c>, or empty when the tank is not known.</param>
internal sealed record TankCard(string Name, string Url, string ImageUrl, string Details)
{
	/// <summary>Between the parts of <see cref="Details"/>.</summary>
	internal const string DetailsSeparator = " · ";

	/// <summary>
	/// The name for in a text, linking to the page of the tank when that is known.
	/// </summary>
	public string NameWithLink => Url.Length > 0 ? "[" + Name + "](" + Url + ")" : Name;

	/// <summary>
	/// A card for a tank that is not known: it only has a name.
	/// </summary>
	public static TankCard Unknown(string name)
	{
		return new TankCard(name, string.Empty, string.Empty, string.Empty);
	}

	/// <summary>
	/// The announcement of a new event with this tank in the General channel, as one embed: the headline, linking to the page of
	/// the tank, then the details line and <paramref name="text"/>, with the picture.
	/// </summary>
	public IDiscordEmbed ToAnnouncement(string emoji, string text)
	{
		DiscordEmbedBuilder builder = new()
		{
			Color = Constants.WEEKLY_EVENT_COLOR
		};

		ApplyTo(builder);
		builder.Title = emoji + " Nieuw wekelijks event: de " + builder.Title + "!";
		builder.Description = Details.Length > 0 ? Details + "\n" + text : text;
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
