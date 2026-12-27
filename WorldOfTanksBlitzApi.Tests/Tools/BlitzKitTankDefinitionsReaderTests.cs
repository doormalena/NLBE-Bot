namespace WorldOfTanksBlitzApi.Tests.Tools;

using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using WorldOfTanksBlitzApi.Models;
using WorldOfTanksBlitzApi.Tools;

[TestClass]
public class BlitzKitTankDefinitionsReaderTests
{
	[TestMethod]
	public void Read_ReturnsTheIdNameTierNationAndClassOfEveryTank()
	{
		// Arrange.
		byte[] data = Definitions(
			Tank(18049, "lion", "european", Locales(("de", "Löwe"), ("en", "Lion")), tier: 10, tankClass: 1),
			Tank(10033, "wz-132a", "china", Locales(("en", "WZ-132A")), tier: 9, tankClass: 0));

		// Act.
		Dictionary<long, WotbVehicle> result = BlitzKitTankDefinitionsReader.Read(data);

		// Assert.
		Assert.HasCount(2, result);
		WotbVehicle lion = result[18049];
		Assert.AreEqual(18049, lion.TankId);
		Assert.AreEqual("Lion", lion.Name);
		Assert.AreEqual(10, lion.Tier);
		Assert.AreEqual("european", lion.Nation);
		Assert.AreEqual("mediumTank", lion.Type);
		Assert.AreEqual("lightTank", result[10033].Type);
	}

	[TestMethod]
	[DataRow(0, false, false, DisplayName = "Tech tree")]
	[DataRow(1, true, false, DisplayName = "Premium")]
	[DataRow(2, false, true, DisplayName = "Collector")]
	public void Read_ReturnsTheSlugAndTheTypeOfTheTank(int tankType, bool premium, bool collector)
	{
		// Arrange.
		byte[] data = Definitions(Tank(10033, "wz-132a", "china", Locales(("en", "WZ-132A")), tier: 9, tankClass: 0, tankType: tankType));

		// Act.
		Dictionary<long, WotbVehicle> result = BlitzKitTankDefinitionsReader.Read(data);

		// Assert.
		Assert.AreEqual("wz-132a", result[10033].Slug);
		Assert.AreEqual(premium, result[10033].IsPremium);
		Assert.AreEqual(collector, result[10033].IsCollector);
	}
	[TestMethod]

	[DataRow(2, "heavyTank")]
	[DataRow(3, "AT-SPG")]
	[DataRow(9, "")]
	public void Read_MapsTheTankClassToTheWargamingType(int tankClass, string expected)
	{
		// Arrange.
		byte[] data = Definitions(Tank(1, "tank", "usa", Locales(("en", "Tank")), tier: 5, tankClass: tankClass));

		// Act.
		Dictionary<long, WotbVehicle> result = BlitzKitTankDefinitionsReader.Read(data);

		// Assert.
		Assert.AreEqual(expected, result[1].Type);
	}

	[TestMethod]
	public void Read_ReturnsALightTank_WhenTheClassIsLeftOut()
	{
		// Arrange.
		// Protocol Buffers doesn't write fields with the default value; class 0 is a light tank.
		byte[] tank = [.. Varint(1, 10033), .. LengthDelimited(12, Locales(("en", "WZ-132A"))), .. Varint(16, 9)];
		byte[] data = LengthDelimited(1, [.. Varint(1, 10033), .. LengthDelimited(2, tank)]);

		// Act.
		Dictionary<long, WotbVehicle> result = BlitzKitTankDefinitionsReader.Read(data);

		// Assert.
		Assert.AreEqual("lightTank", result[10033].Type);
	}

	[TestMethod]
	public void Read_UsesTheFirstTranslation_WhenThereIsNoEnglishName()
	{
		// Arrange.
		byte[] data = Definitions(Tank(1, "tank", "france", Locales(("fr", "Char"), ("de", "Panzer")), tier: 3, tankClass: 0));

		// Act.
		Dictionary<long, WotbVehicle> result = BlitzKitTankDefinitionsReader.Read(data);

		// Assert.
		Assert.AreEqual("Char", result[1].Name);
	}

	[TestMethod]
	public void Read_SkipsFieldsItDoesNotUse()
	{
		// Arrange.
		// Unknown fields of every wire type: varint (3), 64-bit (4), length-delimited (5) and 32-bit (6).
		byte[] unknown = [.. Varint(3, 7), .. Tag(4, 1), .. new byte[8], .. LengthDelimited(5, [1, 2]), .. Tag(6, 5), .. new byte[4]];
		byte[] locale = [.. Varint(3, 1), .. LengthDelimited(1, Encoding.UTF8.GetBytes("en")), .. LengthDelimited(2, Encoding.UTF8.GetBytes("Tank"))];
		byte[] name = [.. Varint(2, 9), .. LengthDelimited(1, locale)];
		byte[] tank = [.. unknown, .. Tank(1, "tank", "usa", name, tier: 5, tankClass: 2)];
		byte[] entry = [.. unknown, .. Varint(1, 1), .. LengthDelimited(2, tank)];
		byte[] data = [.. unknown, .. LengthDelimited(1, entry), .. Varint(2, 1)];

		// Act.
		Dictionary<long, WotbVehicle> result = BlitzKitTankDefinitionsReader.Read(data);

		// Assert.
		Assert.HasCount(1, result);
		Assert.AreEqual("Tank", result[1].Name);
		Assert.AreEqual(5, result[1].Tier);
	}

	[TestMethod]
	[DataRow(false, false, DisplayName = "Playable tank")]
	[DataRow(true, false, DisplayName = "Test tank")]
	[DataRow(false, true, DisplayName = "Tank removed from the game")]
	public void Read_MarksTestTanksAndRemovedTanks(bool testing, bool deprecated)
	{
		// Arrange.
		// Protocol Buffers leaves out false.
		byte[] marks = [.. testing ? Varint(18, 1) : [], .. deprecated ? Varint(19, 1) : []];
		byte[] tank = [.. Tank(1, "tank", "usa", Locales(("en", "Tank")), tier: 5, tankClass: 2), .. marks];

		// Act.
		Dictionary<long, WotbVehicle> result = BlitzKitTankDefinitionsReader.Read(Definitions(tank));

		// Assert.
		Assert.AreEqual(testing, result[1].IsTesting);
		Assert.AreEqual(deprecated, result[1].IsDeprecated);
	}

	[TestMethod]
	public void Read_ReturnsTheFullName_WhenThereIsOne()
	{
		// Arrange.
		byte[] tank = [.. Tank(1, "obj-140", "ussr", Locales(("en", "Obj. 140")), tier: 10, tankClass: 1), .. LengthDelimited(34, Locales(("en", "Object 140")))];

		// Act.
		Dictionary<long, WotbVehicle> result = BlitzKitTankDefinitionsReader.Read(Definitions(tank));

		// Assert.
		Assert.AreEqual("Obj. 140", result[1].Name);
		Assert.AreEqual("Object 140", result[1].FullName);
	}

	[TestMethod]
	public void Read_IgnoresAnEntryWithoutATankId()
	{
		// Arrange.
		byte[] tankWithoutId = LengthDelimited(11, Encoding.UTF8.GetBytes("usa"));
		byte[] data = [.. LengthDelimited(1, [.. Varint(1, 0), .. LengthDelimited(2, tankWithoutId)]), .. LengthDelimited(1, Varint(1, 5))];

		// Act.
		Dictionary<long, WotbVehicle> result = BlitzKitTankDefinitionsReader.Read(data);

		// Assert.
		Assert.IsEmpty(result);
	}

	[TestMethod]
	public void Read_ReturnsNoTanks_WhenTheDataIsEmpty()
	{
		// Act & Assert.
		Assert.IsEmpty(BlitzKitTankDefinitionsReader.Read([]));
	}

	[TestMethod]
	[DataRow(new byte[] { 0x0A, 0x05, 0x08 }, DisplayName = "Length beyond the data")]
	[DataRow(new byte[] { 0x08, 0x80 }, DisplayName = "Data ends inside a varint")]
	[DataRow(new byte[] { 0x0B }, DisplayName = "Unsupported wire type")]
	[DataRow(new byte[] { 0x21, 0x01 }, DisplayName = "64-bit field beyond the data")]
	[DataRow(new byte[] { 0x08, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x01 }, DisplayName = "Varint longer than 64 bits")]
	public void Read_ThrowsInvalidDataException_WhenTheDataIsInvalid(byte[] data)
	{
		// Act & Assert.
		Assert.ThrowsExactly<InvalidDataException>(() => BlitzKitTankDefinitionsReader.Read(data));
	}

	[TestMethod]
	public void Read_ThrowsArgumentNullException_WhenDataIsNull()
	{
		// Act & Assert.
		Assert.ThrowsExactly<ArgumentNullException>(() => BlitzKitTankDefinitionsReader.Read(null!));
	}

	/// <summary>
	/// <c>TankDefinitions { map&lt;uint32, TankDefinition&gt; tanks = 1; }</c>
	/// </summary>
	private static byte[] Definitions(params byte[][] tanks)
	{
		return [.. tanks.SelectMany(tank => LengthDelimited(1, [.. Varint(1, (ulong) IdOf(tank)), .. LengthDelimited(2, tank)]))];
	}

	private static byte[] Tank(int id, string slug, string nation, byte[] name, int tier, int tankClass, int tankType = 0)
	{
		return [.. Varint(1, (ulong) id), .. LengthDelimited(2, Encoding.UTF8.GetBytes(slug)), .. LengthDelimited(11, Encoding.UTF8.GetBytes(nation)),
			.. LengthDelimited(12, name), .. Varint(13, (ulong) tankType), .. Varint(16, (ulong) tier), .. Varint(17, (ulong) tankClass)];
	}

	/// <summary>
	/// <c>I18nString { map&lt;string, string&gt; locales = 1; }</c>
	/// </summary>
	private static byte[] Locales(params (string Locale, string Text)[] locales)
	{
		return [.. locales.SelectMany(locale => LengthDelimited(1,
			[.. LengthDelimited(1, Encoding.UTF8.GetBytes(locale.Locale)), .. LengthDelimited(2, Encoding.UTF8.GetBytes(locale.Text))]))];
	}

	private static int IdOf(byte[] tank)
	{
		// The tanks above start with field 1 (the ID) as a varint.
		int id = 0;
		for (int i = 1, shift = 0; ; i++, shift += 7)
		{
			id |= (tank[i] & 0x7F) << shift;
			if ((tank[i] & 0x80) == 0)
			{
				return id;
			}
		}
	}

	private static byte[] Tag(int field, int wireType)
	{
		return Encode((ulong) ((field << 3) | wireType));
	}

	private static byte[] Varint(int field, ulong value)
	{
		return [.. Tag(field, 0), .. Encode(value)];
	}

	private static byte[] LengthDelimited(int field, byte[] value)
	{
		return [.. Tag(field, 2), .. Encode((ulong) value.Length), .. value];
	}

	private static byte[] Encode(ulong value)
	{
		List<byte> bytes = [];
		do
		{
			byte current = (byte) (value & 0x7F);
			value >>= 7;
			bytes.Add(value == 0 ? current : (byte) (current | 0x80));
		}
		while (value != 0);
		return [.. bytes];
	}
}
