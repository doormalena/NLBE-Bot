namespace NLBE_Bot.Tests.Helpers;

using NLBE_Bot.Helpers;
using System.Collections.Generic;
using System.Linq;
using WorldOfTanksBlitzApi.Models;

[TestClass]
public class TankNamesTests
{
	private static readonly WotbVehicle[] Vehicles =
	[
		Vehicle("Object 140", "Obj. 140"),
		Vehicle("Object 244"),
		Vehicle("Obj. 777 II", "Object 777 Version II"),
		Vehicle("T-34"),
		Vehicle("T34"),
		Vehicle("Type 97 Chi-Ha", "Chi-Ha"),
		Vehicle("Type 2597 Chi-Ha", "Chi-Ha"),
		Vehicle("NC 70 Błyskawica"),
		Vehicle("Großtraktor - Krupp", "Großtraktor"),
		Vehicle("Škoda P-JS"),
		Vehicle("IS-7")
	];

	[TestMethod]
	[DataRow("Obj. 140", "Object 140")]
	[DataRow("object 140", "Object 140")]
	[DataRow("Type 97 Chi-Ha", "Type 97 Chi-Ha")]
	[DataRow("Chi-Ha", null, DisplayName = "The other name of two tanks")]
	[DataRow("Unknown", null)]
	public void FindOnlyMatch_ReturnsTheTank_OnlyWhenNoOtherTankHasTheName(string name, string? expected)
	{
		// Act & Assert.
		Assert.AreEqual(expected, TankNames.FindOnlyMatch(Vehicles, name)?.Name);
	}

	[TestMethod]
	public void FindOnlyMatch_ReturnsNull_WhenTheNameIsAnotherTanksOtherName()
	{
		// Arrange.
		WotbVehicle[] vehicles = [Vehicle("Lion"), Vehicle("Lion (P)", "Lion")];

		// Act & Assert.
		Assert.AreEqual("Lion", TankNames.FindByName(vehicles, "Lion")?.Name);
		Assert.IsNull(TankNames.FindOnlyMatch(vehicles, "Lion"));
	}

	[TestMethod]
	[DataRow("Object 140", "Object 140", DisplayName = "Its name")]
	[DataRow("object 140", "Object 140", DisplayName = "Its name in lower case")]
	[DataRow(" Object 140 ", "Object 140", DisplayName = "Its name with spaces around it")]
	[DataRow("Obj. 140", "Object 140", DisplayName = "Its alias")]
	[DataRow("obj 140", "Object 140", DisplayName = "Its alias without punctuation")]
	[DataRow("Object 777 Version II", "Obj. 777 II", DisplayName = "Its full name")]
	[DataRow("Obj. 244", "Object 244", DisplayName = "The short form of a tank without aliases")]
	[DataRow("is7", "IS-7", DisplayName = "Without the hyphen")]
	[DataRow("nc 70 blyskawica", "NC 70 Błyskawica", DisplayName = "Without the Polish letter")]
	[DataRow("grosstraktor", "Großtraktor - Krupp", DisplayName = "Without the German letter")]
	[DataRow("Skoda P-JS", "Škoda P-JS", DisplayName = "Without the accent")]
	[DataRow("T-34", "T-34", DisplayName = "The Russian T-34")]
	[DataRow("t34", "T34", DisplayName = "The American T34")]
	public void Match_ReturnsTheTank_WhenTheNameIsWrittenDifferently(string text, string expected)
	{
		// Act.
		IReadOnlyList<WotbVehicle> matches = TankNames.Match(Vehicles, text);

		// Assert.
		Assert.HasCount(1, matches);
		Assert.AreEqual(expected, matches[0].Name);
	}

	[TestMethod]
	[DataRow("object 140", "Object 140", DisplayName = "Its name")]
	[DataRow("Obj. 140", "Object 140", DisplayName = "Its other name")]
	[DataRow("Obj. 244", null, DisplayName = "Another spelling")]
	[DataRow("Chi-Ha", null, DisplayName = "The other name of two tanks")]
	[DataRow("Unknown", null, DisplayName = "No tank")]
	public void FindByName_ReturnsTheTank_WhenItHasExactlyThisName(string name, string? expected)
	{
		// Act.
		WotbVehicle? vehicle = TankNames.FindByName(Vehicles, name);

		// Assert.
		Assert.AreEqual(expected, vehicle?.Name);
	}

	[TestMethod]
	[DataRow("Chi-Ha", "Type 97 Chi-Ha", "Type 2597 Chi-Ha", DisplayName = "A shared alias")]
	[DataRow("T 34", "T-34", "T34", DisplayName = "A spelling of two tanks")]
	public void Match_ReturnsEveryTank_WhenTheNameIsAmbiguous(string text, string first, string second)
	{
		// Act.
		string[] matches = [.. TankNames.Match(Vehicles, text).Select(vehicle => vehicle.Name)];

		// Assert.
		CollectionAssert.AreEqual(new[] { first, second }, matches);
	}

	[TestMethod]
	[DataRow("", DisplayName = "Nothing")]
	[DataRow("...", DisplayName = "Only punctuation")]
	[DataRow("Object", DisplayName = "A part of a name")]
	[DataRow("Maus", DisplayName = "An unknown tank")]
	public void Match_ReturnsNothing_WhenNoTankHasTheName(string text)
	{
		// Act & Assert.
		Assert.IsEmpty(TankNames.Match(Vehicles, text));
	}

	[TestMethod]
	[DataRow("obj. 1", "Object 140", DisplayName = "A part of an alias")]
	[DataRow("is7", "IS-7", DisplayName = "Another spelling")]
	[DataRow("chi-ha", "Type 97 Chi-Ha,Type 2597 Chi-Ha", DisplayName = "Two tanks")]
	[DataRow("object 7", "Obj. 777 II", DisplayName = "A part of the full name")]
	[DataRow("Maus", "", DisplayName = "An unknown tank")]
	[DataRow("...", "", DisplayName = "Only punctuation")]
	public void Search_ReturnsTheNamesOfTheTanks_WhenOneOfTheirNamesHasTheText(string text, string expected)
	{
		// Act & Assert.
		Assert.AreEqual(expected, string.Join(',', TankNames.Search(Vehicles, text)));
	}

	private static WotbVehicle Vehicle(string name, params string[] aliases)
	{
		return new WotbVehicle { Name = name, Aliases = aliases };
	}
}
