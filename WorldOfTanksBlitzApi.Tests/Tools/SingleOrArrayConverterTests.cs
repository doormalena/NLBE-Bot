namespace WorldOfTanksBlitzApi.Tests.Tools;

using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using WorldOfTanksBlitzApi.Tools;

[TestClass]
public class SingleOrArrayConverterTests
{
	[TestMethod]
	public void Read_ReturnsAllItems_WhenValueIsArray()
	{
		// Act.
		ItemsWrapper result = JsonSerializer.Deserialize<ItemsWrapper>("""{"Items":[{"Name":"a"},{"Name":"b"}]}""")!;

		// Assert.
		string[] expectedNames = ["a", "b"];
		CollectionAssert.AreEqual(expectedNames, result.Items.ConvertAll(item => item.Name));
	}

	[TestMethod]
	public void Read_ReturnsOneItem_WhenValueIsSingleObject()
	{
		// Act.
		ItemsWrapper result = JsonSerializer.Deserialize<ItemsWrapper>("""{"Items":{"Name":"a"}}""")!;

		// Assert.
		Assert.HasCount(1, result.Items);
		Assert.AreEqual("a", result.Items[0].Name);
	}

	[TestMethod]
	public void Read_ReturnsEmptyList_WhenValueIsNull()
	{
		// Act.
		ItemsWrapper result = JsonSerializer.Deserialize<ItemsWrapper>("""{"Items":null}""")!;

		// Assert.
		Assert.IsNotNull(result.Items);
		Assert.IsEmpty(result.Items);
	}

	[TestMethod]
	public void Write_WritesArray()
	{
		// Arrange.
		ItemsWrapper value = new()
		{
			Items = [new Item() { Name = "a" }]
		};

		// Act.
		string json = JsonSerializer.Serialize(value);

		// Assert.
		Assert.AreEqual("""{"Items":[{"Name":"a"}]}""", json);
	}

	private sealed class ItemsWrapper
	{
		[JsonConverter(typeof(SingleOrArrayConverter<Item>))]
		public List<Item> Items
		{
			get; set;
		} = [];
	}

	private sealed class Item
	{
		public string Name
		{
			get; set;
		} = string.Empty;
	}
}
