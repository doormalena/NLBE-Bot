namespace WorldOfTanksBlitzApi.Tools;

using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>
/// Reads a JSON value that is either a single object or an array of objects into a list; <c>null</c> becomes an empty list.
/// </summary>
public class SingleOrArrayConverter<T> : JsonConverter<List<T>>
	where T : class
{
	/// <summary>
	/// Without this, System.Text.Json sets the list to <c>null</c> for a JSON <c>null</c> instead of calling <see cref="Read"/>.
	/// </summary>
	public override bool HandleNull => true;

	public override List<T> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
	{
		switch (reader.TokenType)
		{
			case JsonTokenType.Null:
				return [];
			case JsonTokenType.StartArray:
				return JsonSerializer.Deserialize<List<T>>(ref reader, options) ?? [];
			default:
				T? item = JsonSerializer.Deserialize<T>(ref reader, options);
				return item == null ? [] : [item];
		}
	}

	public override void Write(Utf8JsonWriter writer, List<T> value, JsonSerializerOptions options)
	{
		JsonSerializer.Serialize(writer, value, options);
	}
}
