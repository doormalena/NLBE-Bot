namespace WorldOfTanksBlitzApi.Tools;

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using WorldOfTanksBlitzApi.Models;

/// <summary>
/// Reads the BlitzKit tank definitions (<c>definitions/tanks.pb</c>), a Protocol Buffers message described by
/// <c>tank_definitions.proto</c> in https://github.com/blitzkit/blitzkit. Only the fields the bot uses are read:
/// <code>
/// message TankDefinitions { map&lt;uint32, TankDefinition&gt; tanks = 1; }
/// message TankDefinition { uint32 id = 1; string slug = 2; string nation = 11; I18nString name = 12; TankType type = 13; uint32 tier = 16; TankClass class = 17; bool testing = 18; bool deprecated = 19; optional I18nString name_full = 34; ... }
/// message I18nString { map&lt;string, string&gt; locales = 1; }
/// </code>
/// </summary>
internal static class BlitzKitTankDefinitionsReader
{
	private const int VarintWireType = 0;
	private const int Fixed64WireType = 1;
	private const int LengthDelimitedWireType = 2;
	private const int Fixed32WireType = 5;

	/// <summary>
	/// The Wargaming vehicle types of BlitzKit's <c>TankClass</c>: light, medium, heavy and tank destroyer.
	/// </summary>
	private static readonly string[] VehicleTypes = ["lightTank", "mediumTank", "heavyTank", "AT-SPG"];

	// The values of BlitzKit's TankType other than researchable (0).
	private const ulong PremiumTankType = 1;
	private const ulong CollectorTankType = 2;

	/// <exception cref="InvalidDataException">The data is not a valid tank definitions message.</exception>
	public static Dictionary<long, WotbVehicle> Read(byte[] data)
	{
		ArgumentNullException.ThrowIfNull(data);

		Dictionary<long, WotbVehicle> vehicles = [];
		Reader reader = new(data);

		while (!reader.AtEnd)
		{
			(int field, int wireType) = reader.ReadTag();

			if (field == 1 && wireType == LengthDelimitedWireType)
			{
				// A map entry: key = 1 (the tank ID), value = 2 (the tank definition).
				WotbVehicle? vehicle = ReadMapEntry(reader.ReadBytes());

				if (vehicle != null)
				{
					vehicles[vehicle.TankId] = vehicle;
				}
			}
			else
			{
				reader.Skip(wireType);
			}
		}

		return vehicles;
	}

	private static WotbVehicle? ReadMapEntry(byte[] entry)
	{
		Reader reader = new(entry);
		WotbVehicle? vehicle = null;

		while (!reader.AtEnd)
		{
			(int field, int wireType) = reader.ReadTag();

			if (field == 2 && wireType == LengthDelimitedWireType)
			{
				vehicle = ReadTank(reader.ReadBytes());
			}
			else
			{
				reader.Skip(wireType);
			}
		}

		return vehicle?.TankId > 0 ? vehicle : null;
	}

	private static WotbVehicle ReadTank(byte[] tank)
	{
		Reader reader = new(tank);

		// Protocol Buffers leaves out fields with the default value, so a light tank (class 0) has no class field.
		WotbVehicle vehicle = new()
		{
			Type = VehicleTypes[0]
		};

		while (!reader.AtEnd)
		{
			(int field, int wireType) = reader.ReadTag();

			switch (field, wireType)
			{
				case (1, VarintWireType):
					vehicle.TankId = (long) reader.ReadVarint();
					break;
				case (2, LengthDelimitedWireType):
					vehicle.Slug = Encoding.UTF8.GetString(reader.ReadBytes());
					break;
				case (11, LengthDelimitedWireType):
					vehicle.Nation = Encoding.UTF8.GetString(reader.ReadBytes());
					break;
				case (12, LengthDelimitedWireType):
					vehicle.Name = ReadEnglish(reader.ReadBytes());
					break;
				case (13, VarintWireType):
					ulong tankType = reader.ReadVarint();
					vehicle.IsPremium = tankType == PremiumTankType;
					vehicle.IsCollector = tankType == CollectorTankType;
					break;
				case (16, VarintWireType):
					vehicle.Tier = (int) reader.ReadVarint();
					break;
				case (18, VarintWireType):
					vehicle.IsTesting = reader.ReadVarint() != 0;
					break;
				case (19, VarintWireType):
					vehicle.IsDeprecated = reader.ReadVarint() != 0;
					break;
				case (34, LengthDelimitedWireType):
					vehicle.FullName = ReadEnglish(reader.ReadBytes());
					break;
				case (17, VarintWireType):
					ulong tankClass = reader.ReadVarint();
					vehicle.Type = tankClass < (ulong) VehicleTypes.Length ? VehicleTypes[tankClass] : string.Empty;
					break;
				default:
					reader.Skip(wireType);
					break;
			}
		}

		return vehicle;
	}

	/// <summary>
	/// The English text of an <c>I18nString</c>, or the first translation when there is no English one.
	/// </summary>
	private static string ReadEnglish(byte[] i18nString)
	{
		Reader reader = new(i18nString);
		string first = string.Empty;

		while (!reader.AtEnd)
		{
			(int field, int wireType) = reader.ReadTag();

			if (field != 1 || wireType != LengthDelimitedWireType)
			{
				reader.Skip(wireType);
				continue;
			}

			(string locale, string text) = ReadLocale(reader.ReadBytes());

			if (locale == "en")
			{
				return text;
			}

			if (first.Length == 0)
			{
				first = text;
			}
		}

		return first;
	}

	private static (string Locale, string Text) ReadLocale(byte[] entry)
	{
		Reader reader = new(entry);
		string locale = string.Empty;
		string text = string.Empty;

		while (!reader.AtEnd)
		{
			(int field, int wireType) = reader.ReadTag();

			switch (field, wireType)
			{
				case (1, LengthDelimitedWireType):
					locale = Encoding.UTF8.GetString(reader.ReadBytes());
					break;
				case (2, LengthDelimitedWireType):
					text = Encoding.UTF8.GetString(reader.ReadBytes());
					break;
				default:
					reader.Skip(wireType);
					break;
			}
		}

		return (locale, text);
	}

	/// <summary>
	/// Reads the Protocol Buffers wire format: https://protobuf.dev/programming-guides/encoding/.
	/// </summary>
	private sealed class Reader(byte[] data)
	{
		private int _position;

		public bool AtEnd => _position >= data.Length;

		public (int Field, int WireType) ReadTag()
		{
			ulong tag = ReadVarint();
			return ((int) (tag >> 3), (int) (tag & 7));
		}

		public ulong ReadVarint()
		{
			ulong result = 0;

			for (int shift = 0; shift < 64; shift += 7)
			{
				byte current = ByteAt(_position++);
				result |= (ulong) (current & 0x7F) << shift;

				if ((current & 0x80) == 0)
				{
					return result;
				}
			}

			throw new InvalidDataException("A varint in the BlitzKit tank definitions is longer than 64 bits.");
		}

		public byte[] ReadBytes()
		{
			ulong length = ReadVarint();

			if (length > (ulong) (data.Length - _position))
			{
				throw new InvalidDataException("A field in the BlitzKit tank definitions is longer than the data.");
			}

			byte[] bytes = data.AsSpan(_position, (int) length).ToArray();
			_position += (int) length;
			return bytes;
		}

		public void Skip(int wireType)
		{
			switch (wireType)
			{
				case VarintWireType:
					ReadVarint();
					break;
				case Fixed64WireType:
					Advance(8);
					break;
				case LengthDelimitedWireType:
					ReadBytes();
					break;
				case Fixed32WireType:
					Advance(4);
					break;
				default:
					throw new InvalidDataException($"The BlitzKit tank definitions contain the unsupported wire type {wireType}.");
			}
		}

		private void Advance(int count)
		{
			if (count > data.Length - _position)
			{
				throw new InvalidDataException("A field in the BlitzKit tank definitions is longer than the data.");
			}

			_position += count;
		}

		private byte ByteAt(int position)
		{
			return position < data.Length
				? data[position]
				: throw new InvalidDataException("The BlitzKit tank definitions end in the middle of a field.");
		}
	}
}
