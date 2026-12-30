namespace WorldOfTanksBlitzApi.Tools;

using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>
/// Reads the values of a JSON object that has a key for each item (<c>{ "123": { ... }, "456": { ... } }</c>), or the items of an
/// array, into a list; <c>null</c> becomes an empty list.
/// </summary>
public class KeyedObjectOrArrayConverter<T> : JsonConverter<List<T>>
	where T : class
{
	/// <summary>
	/// Without this, System.Text.Json sets the list to <c>null</c> for a JSON <c>null</c> instead of calling <see cref="Read"/>.
	/// </summary>
	public override bool HandleNull => true;

	public override List<T> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
	{
		return reader.TokenType switch
		{
			JsonTokenType.Null => [],
			JsonTokenType.StartObject => [.. JsonSerializer.Deserialize<Dictionary<string, T>>(ref reader, options)!.Values],
			_ => JsonSerializer.Deserialize<List<T>>(ref reader, options)!
		};
	}

	public override void Write(Utf8JsonWriter writer, List<T> value, JsonSerializerOptions options)
	{
		JsonSerializer.Serialize(writer, value, options);
	}
}
