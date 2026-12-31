namespace NLBE_Bot.Helpers;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using WorldOfTanksBlitzApi.Models;

/// <summary>
/// Finds a tank by what a member typed: its name, one of its other names, or a different spelling of those.
/// </summary>
internal static class TankNames
{
	/// <summary>
	/// Whether <paramref name="name"/>, read from a message of the bot, is the name of this tank or one of its other names. Older
	/// messages have the names of Wargaming ("Object 140"), newer ones the names in the game ("Obj. 140").
	/// </summary>
	public static bool IsNameOf(WotbVehicle vehicle, string name)
	{
		return NamesOf(vehicle).Contains(name, StringComparer.OrdinalIgnoreCase);
	}

	/// <summary>
	/// The tank that has <paramref name="name"/>, read from a message of the bot, as its name or as one of its other names, or null
	/// when there is none or more than one. Unlike <see cref="Match"/> it does not accept another spelling: without the other names
	/// (no BlitzKit), "Obj. 140" would find the Object 140, and its messages would go back to the old name.
	/// </summary>
	public static WotbVehicle? FindByName(IReadOnlyCollection<WotbVehicle> vehicles, string name)
	{
		return vehicles.FirstOrDefault(vehicle => string.Equals(vehicle.Name, name, StringComparison.OrdinalIgnoreCase))
			?? FindOnlyMatch(vehicles, name);
	}

	/// <summary>
	/// The tank that has <paramref name="name"/> as its name or as one of its other names, or null when there is none or more than one. Unlike
	/// <see cref="FindByName"/> it does not prefer the tank with that name to another one that had it: for what must never happen to the
	/// wrong tank, such as moving its scores to another tier.
	/// </summary>
	public static WotbVehicle? FindOnlyMatch(IReadOnlyCollection<WotbVehicle> vehicles, string name)
	{
		return vehicles.Where(vehicle => IsNameOf(vehicle, name)).Take(2).ToList() is [WotbVehicle match] ? match : null;
	}

	/// <summary>
	/// The tanks with exactly this name. Capitals, accents, spaces and punctuation only count when they are needed to tell
	/// tanks apart (the T-34 and the T34). More than one tank means that the name is ambiguous.
	/// </summary>
	public static IReadOnlyList<WotbVehicle> Match(IEnumerable<WotbVehicle> vehicles, string name)
	{
		List<WotbVehicle> all = [.. vehicles];
		string text = name.Trim();
		WotbVehicle? exact = all.Find(vehicle => string.Equals(vehicle.Name, text, StringComparison.OrdinalIgnoreCase));

		if (exact != null)
		{
			return [exact];
		}

		List<WotbVehicle> matches = all.FindAll(vehicle => vehicle.Aliases.Contains(text, StringComparer.OrdinalIgnoreCase));

		if (matches.Count > 0)
		{
			return matches;
		}

		string normalized = Normalize(text);
		return normalized.Length == 0 ? [] : all.FindAll(vehicle => NamesOf(vehicle).Any(candidate => Normalize(candidate) == normalized));
	}

	/// <summary>
	/// The names of the tanks that have <paramref name="text"/> in one of their names.
	/// </summary>
	public static IReadOnlyList<string> Search(IEnumerable<WotbVehicle> vehicles, string text)
	{
		List<WotbVehicle> all = [.. vehicles];
		string part = text.Trim();
		List<WotbVehicle> matches = all.FindAll(vehicle => NamesOf(vehicle).Any(name => name.Contains(part, StringComparison.OrdinalIgnoreCase)));
		string normalized = Normalize(part);

		// Only as a fallback: without punctuation, "IS-" would also find every tank with "is" in its name.
		if (matches.Count == 0 && normalized.Length > 0)
		{
			matches = all.FindAll(vehicle => NamesOf(vehicle).Any(name => Normalize(name).Contains(normalized, StringComparison.Ordinal)));
		}

		return [.. matches.Select(vehicle => vehicle.Name)];
	}

	private static IEnumerable<string> NamesOf(WotbVehicle vehicle)
	{
		return vehicle.Aliases.Prepend(vehicle.Name);
	}

	/// <summary>
	/// The letters and digits of a name in lower case, without accents, and with "Object" shortened as in the game ("obj140").
	/// </summary>
	private static string Normalize(string name)
	{
		StringBuilder normalized = new();

		// An accent becomes a character of its own, which is not a letter or a digit.
		foreach (char character in name.ToLowerInvariant().Normalize(NormalizationForm.FormD).Where(char.IsLetterOrDigit))
		{
			// These letters are not a letter with an accent.
			normalized.Append(character switch
			{
				'ł' => "l",
				'ß' => "ss",
				_ => character.ToString()
			});
		}

		return normalized.Replace("object", "obj").ToString();
	}
}
