// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using Duende.IdentityServer.DataExtensions;
using Duende.IdentityServer.Stores.Storage;

namespace UnitTests.Stores.Storage;

public class EavPropertyMapperTests
{
    [Fact]
    public void To_properties_returns_empty_dictionary_for_no_attributes()
    {
        var result = EavPropertyMapper.ToProperties([]);

        result.ShouldBeEmpty();
    }

    [Fact]
    public void To_properties_formats_boolean_as_true_or_false()
    {
        var attributes = new List<AttributeValue>
        {
            AttributeValue.Load(AttributeCode.Create("active"), true),
            AttributeValue.Load(AttributeCode.Create("archived"), false)
        };

        var result = EavPropertyMapper.ToProperties(attributes);

        result["active"].ShouldBe("true");
        result["archived"].ShouldBe("false");
    }

    [Fact]
    public void To_properties_formats_integer_as_invariant_digits()
    {
        var attributes = new List<AttributeValue> { AttributeValue.Load(AttributeCode.Create("count"), 42) };

        var result = EavPropertyMapper.ToProperties(attributes);

        result["count"].ShouldBe("42");
    }

    [Fact]
    public void To_properties_formats_decimal_keeping_stored_scale()
    {
        var attributes = new List<AttributeValue> { AttributeValue.Load(AttributeCode.Create("price"), 9.90m) };

        var result = EavPropertyMapper.ToProperties(attributes);

        result["price"].ShouldBe("9.90");
    }

    [Fact]
    public void To_properties_keeps_string_as_is()
    {
        var attributes = new List<AttributeValue> { AttributeValue.Load(AttributeCode.Create("name"), "my-api") };

        var result = EavPropertyMapper.ToProperties(attributes);

        result["name"].ShouldBe("my-api");
    }

    [Fact]
    public void To_properties_formats_date_as_yyyy_mm_dd()
    {
        var attributes = new List<AttributeValue>
        {
            AttributeValue.Load(AttributeCode.Create("start"), new DateOnly(2026, 1, 2))
        };

        var result = EavPropertyMapper.ToProperties(attributes);

        result["start"].ShouldBe("2026-01-02");
    }

    [Fact]
    public void To_properties_formats_date_time_with_fraction_trimmed()
    {
        var attributes = new List<AttributeValue>
        {
            AttributeValue.Load(AttributeCode.Create("stamp"), new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero))
        };

        var result = EavPropertyMapper.ToProperties(attributes);

        result["stamp"].ShouldBe("2026-01-01T00:00:00+00:00");
    }

    [Fact]
    public void To_properties_flattens_complex_value_by_path()
    {
        IReadOnlyDictionary<string, object> address = new Dictionary<string, object>
        {
            ["street"] = "Main St",
            ["number"] = 12
        };
        var attributes = new List<AttributeValue> { AttributeValue.Load(AttributeCode.Create("address"), address) };

        var result = EavPropertyMapper.ToProperties(attributes);

        result.Count.ShouldBe(2);
        result["address.street"].ShouldBe("Main St");
        result["address.number"].ShouldBe("12");
    }

    [Fact]
    public void To_properties_flattens_list_value_by_index()
    {
        IReadOnlyList<object> tags = new List<object> { "a", "b" };
        var attributes = new List<AttributeValue> { AttributeValue.Load(AttributeCode.Create("tags"), tags) };

        var result = EavPropertyMapper.ToProperties(attributes);

        result.Count.ShouldBe(2);
        result["tags[0]"].ShouldBe("a");
        result["tags[1]"].ShouldBe("b");
    }

    [Fact]
    public void To_properties_flattens_list_of_complex_values()
    {
        IReadOnlyList<object> addresses = new List<object>
        {
            new Dictionary<string, object> { ["street"] = "Main St" }
        };
        var attributes = new List<AttributeValue> { AttributeValue.Load(AttributeCode.Create("addresses"), addresses) };

        var result = EavPropertyMapper.ToProperties(attributes);

        result.Count.ShouldBe(1);
        result["addresses[0].street"].ShouldBe("Main St");
    }

    [Fact]
    public void To_properties_produces_no_keys_for_empty_list()
    {
        IReadOnlyList<object> tags = new List<object>();
        var attributes = new List<AttributeValue> { AttributeValue.Load(AttributeCode.Create("tags"), tags) };

        var result = EavPropertyMapper.ToProperties(attributes);

        result.ShouldBeEmpty();
    }

    [Fact]
    public void To_properties_produces_no_keys_for_empty_complex_value()
    {
        IReadOnlyDictionary<string, object> address = new Dictionary<string, object>();
        var attributes = new List<AttributeValue>
        {
            AttributeValue.Load(AttributeCode.Create("address"), address)
        };

        var result = EavPropertyMapper.ToProperties(attributes);

        result.ShouldBeEmpty();
    }

    // Pins Decision 21's collision re-check (Task 5 step 2): AttributeCode can never contain the path
    // separators '.', '[' or ']', so a flattened key can never collide with another attribute's own
    // code or with another leaf's path.
    [Theory]
    [InlineData("a.b")]
    [InlineData("a[0]")]
    [InlineData("a]")]
    public void Attribute_code_rejects_path_separator_characters(string input)
    {
        var created = AttributeCode.TryCreate(input, out _);

        created.ShouldBeFalse();
    }
}
