namespace NLBE_Bot.Helpers;

using System;
using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>
/// Reads a value that is not a text (a number, an object) as an empty text, so a wrong value of a less important property does
/// not make the whole file unreadable.
/// </summary>
internal sealed class TolerantStringConverter : JsonConverter<string>
{
	public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
	{
		if (reader.TokenType == JsonTokenType.String)
		{
			return reader.GetString();
		}

		reader.Skip();
		return string.Empty;
	}

	public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options)
	{
		writer.WriteStringValue(value);
	}
}
