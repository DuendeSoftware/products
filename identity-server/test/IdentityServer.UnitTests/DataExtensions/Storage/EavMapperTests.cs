// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.
#nullable enable

using System.Text.Json;
using Duende.IdentityServer.DataExtensions;
using Duende.IdentityServer.DataExtensions.Internal;
using Duende.IdentityServer.DataExtensions.Internal.Storage;

namespace IdentityServer.UnitTests.DataExtensions.Storage;

public static class EavMapperTests
{
    private static AttributeSchema SchemaWith(params AttributeDefinition[] definitions) =>
        AttributeSchema.Load(definitions);

    private static AttributeDefinition ScalarDef(string code, ScalarDataType dataType) => new()
    {
        Code = AttributeCode.Create(code),
        AttributeType = new ScalarAttributeType(dataType),
        Description = AttributeDescription.Create("test")
    };

    private static AttributeCode Code(string code) => AttributeCode.Create(code);

    [Fact]
    public static void to_dso_list_returns_empty_for_empty_collection()
    {
        var result = EavMapper.ToDsoList(null, new AttributeValueCollection());
        result.ShouldBeEmpty();
    }

    [Fact]
    public static void to_dso_list_maps_string_value()
    {
        var schema = SchemaWith(ScalarDef("name", ScalarDataType.String));
        var collection = new AttributeValueCollection(schema);
        collection.Set(Code("name"), "Alice");

        var result = EavMapper.ToDsoList(schema, collection);

        result.Count.ShouldBe(1);
        result[0].Name.ShouldBe("name");
        result[0].Value.ShouldBe("Alice");
    }

    [Fact]
    public static void to_dso_list_maps_boolean_value()
    {
        var schema = SchemaWith(ScalarDef("active", ScalarDataType.Boolean));
        var collection = new AttributeValueCollection(schema);
        collection.Set(Code("active"), true);

        var result = EavMapper.ToDsoList(schema, collection);

        result[0].Name.ShouldBe("active");
        result[0].Value.ShouldBe(true);
    }

    [Fact]
    public static void to_dso_list_maps_integer_value()
    {
        var schema = SchemaWith(ScalarDef("count", ScalarDataType.Integer));
        var collection = new AttributeValueCollection(schema);
        collection.Set(Code("count"), 42);

        var result = EavMapper.ToDsoList(schema, collection);

        result[0].Value.ShouldBe(42);
    }

    [Fact]
    public static void to_dso_list_maps_decimal_value()
    {
        var schema = SchemaWith(ScalarDef("price", ScalarDataType.Decimal));
        var collection = new AttributeValueCollection(schema);
        collection.Set(Code("price"), 9.99m);

        var result = EavMapper.ToDsoList(schema, collection);

        result[0].Value.ShouldBe(9.99m);
    }

    [Fact]
    public static void to_dso_list_maps_date_as_iso_string()
    {
        var schema = SchemaWith(ScalarDef("dob", ScalarDataType.Date));
        var collection = new AttributeValueCollection(schema);
        collection.Set(Code("dob"), new DateOnly(2000, 6, 15));

        var result = EavMapper.ToDsoList(schema, collection);

        result[0].Value.ShouldBe("2000-06-15");
    }

    [Fact]
    public static void to_dso_list_maps_datetimeoffset_as_iso_string()
    {
        var schema = SchemaWith(ScalarDef("created", ScalarDataType.DateTime));
        var collection = new AttributeValueCollection(schema);
        var dto = new DateTimeOffset(2024, 1, 1, 12, 0, 0, TimeSpan.Zero);
        collection.Set(Code("created"), dto);

        var result = EavMapper.ToDsoList(schema, collection);

        result[0].Value.ShouldBe("2024-01-01T12:00:00+00:00");
    }

    [Fact]
    public static void to_dso_list_maps_complex_value_as_dictionary()
    {
        var schema = SchemaWith(new AttributeDefinition
        {
            Code = Code("address"),
            AttributeType = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
            {
                [Code("city")] = ComplexAttributeProperty.Of(ScalarDataType.String)
            }),
            Description = AttributeDescription.Create("test")
        });
        var collection = new AttributeValueCollection(schema);
        var dict = new Dictionary<string, object> { ["city"] = "Berlin" }.AsReadOnly();
        collection.Set(Code("address"), (IReadOnlyDictionary<string, object>)dict);

        var result = EavMapper.ToDsoList(schema, collection);

        _ = result[0].Value.ShouldBeAssignableTo<IReadOnlyDictionary<string, object>>();
    }

    [Fact]
    public static void to_dso_list_maps_list_value_as_list()
    {
        var schema = SchemaWith(new AttributeDefinition
        {
            Code = Code("tags"),
            AttributeType = new ListAttributeType(new ScalarAttributeType(ScalarDataType.String)),
            Description = AttributeDescription.Create("test")
        });
        var collection = new AttributeValueCollection(schema);
        var list = new List<object> { "a", "b" }.AsReadOnly();
        collection.Set(Code("tags"), (IReadOnlyList<object>)list);

        var result = EavMapper.ToDsoList(schema, collection);

        _ = result[0].Value.ShouldBeAssignableTo<IReadOnlyList<object>>();
    }

    [Fact]
    public static void to_dso_list_from_sequence_returns_empty_for_empty_input()
    {
        var result = EavMapper.ToDsoList(null, []);
        result.ShouldBeEmpty();
    }

    [Fact]
    public static void to_dso_list_from_sequence_maps_attribute_values()
    {
        var schema = SchemaWith(ScalarDef("x", ScalarDataType.String));
        var values = new[] { AttributeValue.Load(Code("x"), "hello") };
        var result = EavMapper.ToDsoList(schema, values);

        result.Count.ShouldBe(1);
        result[0].Name.ShouldBe("x");
        result[0].Value.ShouldBe("hello");
    }

    [Fact]
    public static void to_attribute_values_returns_empty_when_schema_is_null()
    {
        var dsos = new List<AttributeValueDso.V1> { new("name", "Alice") };
        var result = EavMapper.ConvertStored(dsos, null).Values.ToList();
        result.ShouldBeEmpty();
    }

    [Fact]
    public static void to_attribute_values_returns_empty_for_empty_dso_list()
    {
        var schema = SchemaWith(ScalarDef("name", ScalarDataType.String));
        var result = EavMapper.ConvertStored([], schema).Values.ToList();
        result.ShouldBeEmpty();
    }

    [Fact]
    public static void to_attribute_values_silently_skips_attributes_not_in_schema()
    {
        var schema = SchemaWith(ScalarDef("name", ScalarDataType.String));
        var dsos = new List<AttributeValueDso.V1> { new("unknown_attr", "value") };

        var result = EavMapper.ConvertStored(dsos, schema).Values.ToList();

        result.ShouldBeEmpty();
    }

    [Fact]
    public static void to_attribute_values_deserializes_string()
    {
        var schema = SchemaWith(ScalarDef("name", ScalarDataType.String));
        var dsos = new List<AttributeValueDso.V1> { new("name", "Alice") };

        var result = EavMapper.ConvertStored(dsos, schema).Values.ToList();

        result.Count.ShouldBe(1);
        result[0].Code.Value.ShouldBe("name");
        result[0].UntypedValue.ShouldBe("Alice");
    }

    [Fact]
    public static void to_attribute_values_deserializes_boolean_from_string()
    {
        var schema = SchemaWith(ScalarDef("active", ScalarDataType.Boolean));
        var dsos = new List<AttributeValueDso.V1> { new("active", "True") };

        var result = EavMapper.ConvertStored(dsos, schema).Values.ToList();

        result[0].UntypedValue.ShouldBe(true);
    }

    [Fact]
    public static void to_attribute_values_deserializes_integer_from_string()
    {
        var schema = SchemaWith(ScalarDef("count", ScalarDataType.Integer));
        var dsos = new List<AttributeValueDso.V1> { new("count", "42") };

        var result = EavMapper.ConvertStored(dsos, schema).Values.ToList();

        result[0].UntypedValue.ShouldBe(42);
    }

    [Fact]
    public static void to_attribute_values_deserializes_decimal_from_string()
    {
        var schema = SchemaWith(ScalarDef("price", ScalarDataType.Decimal));
        var dsos = new List<AttributeValueDso.V1> { new("price", "9.99") };

        var result = EavMapper.ConvertStored(dsos, schema).Values.ToList();

        result[0].UntypedValue.ShouldBe(9.99m);
    }

    [Fact]
    public static void to_attribute_values_deserializes_date_from_string()
    {
        var schema = SchemaWith(ScalarDef("dob", ScalarDataType.Date));
        var dsos = new List<AttributeValueDso.V1> { new("dob", "2000-06-15") };

        var result = EavMapper.ConvertStored(dsos, schema).Values.ToList();

        result[0].UntypedValue.ShouldBe(new DateOnly(2000, 6, 15));
    }

    [Fact]
    public static void to_attribute_values_deserializes_datetime_from_string()
    {
        var schema = SchemaWith(ScalarDef("created", ScalarDataType.DateTime));
        var dsos = new List<AttributeValueDso.V1> { new("created", "2024-01-01T12:00:00.0000000+00:00") };

        var result = EavMapper.ConvertStored(dsos, schema).Values.ToList();

        result[0].UntypedValue.ShouldBe(new DateTimeOffset(2024, 1, 1, 12, 0, 0, TimeSpan.Zero));
    }

    [Fact]
    public static void to_attribute_values_deserializes_native_boolean()
    {
        var schema = SchemaWith(ScalarDef("flag", ScalarDataType.Boolean));
        var dsos = new List<AttributeValueDso.V1> { new("flag", true) };

        var result = EavMapper.ConvertStored(dsos, schema).Values.ToList();

        result[0].UntypedValue.ShouldBe(true);
    }

    [Fact]
    public static void to_attribute_values_deserializes_native_integer()
    {
        var schema = SchemaWith(ScalarDef("count", ScalarDataType.Integer));
        var dsos = new List<AttributeValueDso.V1> { new("count", 42) };

        var result = EavMapper.ConvertStored(dsos, schema).Values.ToList();

        result[0].UntypedValue.ShouldBe(42);
    }

    [Fact]
    public static void to_attribute_values_deserializes_native_decimal()
    {
        var schema = SchemaWith(ScalarDef("price", ScalarDataType.Decimal));
        var dsos = new List<AttributeValueDso.V1> { new("price", 9.99m) };

        var result = EavMapper.ConvertStored(dsos, schema).Values.ToList();

        result[0].UntypedValue.ShouldBe(9.99m);
    }

    [Fact]
    public static void to_attribute_values_deserializes_complex_from_dictionary()
    {
        var complexType = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
        {
            [AttributeCode.Create("city")] = ComplexAttributeProperty.Of(ScalarDataType.String)
        });
        var schema = SchemaWith(new AttributeDefinition
        {
            Code = AttributeCode.Create("address"),
            AttributeType = complexType,
            Description = AttributeDescription.Create("test")
        });

        var dict = new Dictionary<string, object> { ["city"] = "Berlin" }.AsReadOnly();
        var dsos = new List<AttributeValueDso.V1> { new("address", dict) };

        var result = EavMapper.ConvertStored(dsos, schema).Values.ToList();

        result.Count.ShouldBe(1);
        var value = result[0].UntypedValue.ShouldBeAssignableTo<IReadOnlyDictionary<string, object?>>();
        value!["city"].ShouldBe("Berlin");
    }

    [Fact]
    public static void to_attribute_values_deserializes_complex_from_json_element()
    {
        var complexType = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
        {
            [AttributeCode.Create("city")] = ComplexAttributeProperty.Of(ScalarDataType.String)
        });
        var schema = SchemaWith(new AttributeDefinition
        {
            Code = AttributeCode.Create("address"),
            AttributeType = complexType,
            Description = AttributeDescription.Create("test")
        });

        var json = JsonDocument.Parse("""{"city":"Paris"}""").RootElement;
        var dsos = new List<AttributeValueDso.V1> { new("address", json) };

        var result = EavMapper.ConvertStored(dsos, schema).Values.ToList();

        result.Count.ShouldBe(1);
        var value = result[0].UntypedValue.ShouldBeAssignableTo<IReadOnlyDictionary<string, object?>>();
        value!["city"].ShouldBe("Paris");
    }

    [Fact]
    public static void to_attribute_values_deserializes_list_from_list()
    {
        var listType = new ListAttributeType(new ScalarAttributeType(ScalarDataType.String));
        var schema = SchemaWith(new AttributeDefinition
        {
            Code = AttributeCode.Create("tags"),
            AttributeType = listType,
            Description = AttributeDescription.Create("test")
        });

        var list = new List<object> { "a", "b" }.AsReadOnly();
        var dsos = new List<AttributeValueDso.V1> { new("tags", list) };

        var result = EavMapper.ConvertStored(dsos, schema).Values.ToList();

        result.Count.ShouldBe(1);
        var value = result[0].UntypedValue.ShouldBeAssignableTo<IReadOnlyList<object>>();
        value!.Count.ShouldBe(2);
    }

    [Fact]
    public static void to_attribute_values_skips_null_value_for_string()
    {
        var schema = SchemaWith(ScalarDef("name", ScalarDataType.String));
        var dsos = new List<AttributeValueDso.V1> { new("name", null) };

        var result = EavMapper.ConvertStored(dsos, schema).Values.ToList();

        result.ShouldBeEmpty();
    }

    [Fact]
    public static void to_attribute_values_skips_unparseable_boolean()
    {
        var schema = SchemaWith(ScalarDef("flag", ScalarDataType.Boolean));
        var dsos = new List<AttributeValueDso.V1> { new("flag", "not_a_bool") };

        var result = EavMapper.ConvertStored(dsos, schema).Values.ToList();

        result.ShouldBeEmpty();
    }

    [Fact]
    public static void to_attribute_values_skips_unparseable_integer()
    {
        var schema = SchemaWith(ScalarDef("count", ScalarDataType.Integer));
        var dsos = new List<AttributeValueDso.V1> { new("count", "not_a_number") };

        var result = EavMapper.ConvertStored(dsos, schema).Values.ToList();

        result.ShouldBeEmpty();
    }

    [Fact]
    public static void to_attribute_values_skips_unparseable_decimal()
    {
        var schema = SchemaWith(ScalarDef("price", ScalarDataType.Decimal));
        var dsos = new List<AttributeValueDso.V1> { new("price", "bad") };

        var result = EavMapper.ConvertStored(dsos, schema).Values.ToList();

        result.ShouldBeEmpty();
    }

    [Fact]
    public static void to_attribute_values_skips_unparseable_date()
    {
        var schema = SchemaWith(ScalarDef("dob", ScalarDataType.Date));
        var dsos = new List<AttributeValueDso.V1> { new("dob", "not_a_date") };

        var result = EavMapper.ConvertStored(dsos, schema).Values.ToList();

        result.ShouldBeEmpty();
    }

    [Fact]
    public static void to_attribute_values_skips_unparseable_datetime()
    {
        var schema = SchemaWith(ScalarDef("ts", ScalarDataType.DateTime));
        var dsos = new List<AttributeValueDso.V1> { new("ts", "not_a_datetime") };

        var result = EavMapper.ConvertStored(dsos, schema).Values.ToList();

        result.ShouldBeEmpty();
    }

    [Fact]
    public static void to_attribute_values_skips_complex_attribute_with_scalar_value()
    {
        var complexType = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
        {
            [AttributeCode.Create("city")] = ComplexAttributeProperty.Of(ScalarDataType.String)
        });
        var schema = SchemaWith(new AttributeDefinition
        {
            Code = AttributeCode.Create("address"),
            AttributeType = complexType,
            Description = AttributeDescription.Create("test")
        });

        var dsos = new List<AttributeValueDso.V1> { new("address", "not_a_dict") };

        var result = EavMapper.ConvertStored(dsos, schema).Values.ToList();

        result.ShouldBeEmpty();
    }

    [Fact]
    public static void to_attribute_values_round_trips_all_scalar_types()
    {
        var schema = SchemaWith(
            ScalarDef("str", ScalarDataType.String),
            ScalarDef("num", ScalarDataType.Integer),
            ScalarDef("flag", ScalarDataType.Boolean),
            ScalarDef("amt", ScalarDataType.Decimal),
            ScalarDef("day", ScalarDataType.Date),
            ScalarDef("ts", ScalarDataType.DateTime));

        var collection = new AttributeValueCollection(schema);
        collection.Set(Code("str"), "hello");
        collection.Set(Code("num"), 7);
        collection.Set(Code("flag"), false);
        collection.Set(Code("amt"), 3.14m);
        collection.Set(Code("day"), new DateOnly(1990, 3, 21));
        collection.Set(Code("ts"), new DateTimeOffset(2025, 6, 1, 0, 0, 0, TimeSpan.Zero));

        var dsos = EavMapper.ToDsoList(schema, collection);
        var result = EavMapper.ConvertStored(dsos, schema).Values.ToList();

        result.Count.ShouldBe(6);
        result.First(a => a.Code.Value == "str").UntypedValue.ShouldBe("hello");
        result.First(a => a.Code.Value == "num").UntypedValue.ShouldBe(7);
        result.First(a => a.Code.Value == "flag").UntypedValue.ShouldBe(false);
        result.First(a => a.Code.Value == "amt").UntypedValue.ShouldBe(3.14m);
        result.First(a => a.Code.Value == "day").UntypedValue.ShouldBe(new DateOnly(1990, 3, 21));
        result.First(a => a.Code.Value == "ts").UntypedValue.ShouldBe(new DateTimeOffset(2025, 6, 1, 0, 0, 0, TimeSpan.Zero));
    }

    [Fact]
    public static void to_mutable_collection_returns_empty_for_empty_input()
    {
        var result = EavMapper.ToMutableCollection([]);
        result.ShouldBeEmpty();
    }

    [Fact]
    public static void to_mutable_collection_converts_readonly_to_mutable()
    {
        var values = new List<AttributeValue>
        {
            AttributeValue.Load(Code("x"), "hello"),
            AttributeValue.Load(Code("y"), 42)
        };

        var result = EavMapper.ToMutableCollection(values);

        result.Count.ShouldBe(2);
        result[Code("x")].UntypedValue.ShouldBe("hello");
        result[Code("y")].UntypedValue.ShouldBe(42);
    }

    [Fact]
    public static void to_mutable_collection_allows_modification()
    {
        var values = new List<AttributeValue> { AttributeValue.Load(Code("x"), "old") };
        var result = EavMapper.ToMutableCollection(values);

        result.Set(Code("x"), "new");

        result[Code("x")].UntypedValue.ShouldBe("new");
    }

    [Fact]
    public static void normalize_json_element_handles_string()
    {
        var je = JsonDocument.Parse("\"hello\"").RootElement;
        EavMapper.NormalizeJsonElement(je).ShouldBe("hello");
    }

    [Fact]
    public static void normalize_json_element_handles_true()
    {
        var je = JsonDocument.Parse("true").RootElement;
        EavMapper.NormalizeJsonElement(je).ShouldBe(true);
    }

    [Fact]
    public static void normalize_json_element_handles_false()
    {
        var je = JsonDocument.Parse("false").RootElement;
        EavMapper.NormalizeJsonElement(je).ShouldBe(false);
    }

    [Fact]
    public static void normalize_json_element_handles_null()
    {
        var je = JsonDocument.Parse("null").RootElement;
        EavMapper.NormalizeJsonElement(je).ShouldBeNull();
    }

    [Fact]
    public static void normalize_json_element_handles_number_as_decimal()
    {
        var je = JsonDocument.Parse("123").RootElement;
        EavMapper.NormalizeJsonElement(je).ShouldBe(123m);
    }

    [Fact]
    public static void normalize_json_element_handles_object_as_readonly_dictionary()
    {
        var je = JsonDocument.Parse("""{"a":"1","b":"2"}""").RootElement;
        var result = EavMapper.NormalizeJsonElement(je).ShouldBeAssignableTo<IReadOnlyDictionary<string, object?>>();
        result!["a"].ShouldBe("1");
        result["b"].ShouldBe("2");
    }

    [Fact]
    public static void normalize_json_element_handles_array_as_readonly_list()
    {
        var je = JsonDocument.Parse("""["x","y"]""").RootElement;
        var result = EavMapper.NormalizeJsonElement(je).ShouldBeAssignableTo<IReadOnlyList<object?>>();
        result!.Count.ShouldBe(2);
        result[0].ShouldBe("x");
    }

    [Fact]
    public static void normalize_json_element_handles_nested_objects()
    {
        var je = JsonDocument.Parse("""{"outer":{"inner":"value"}}""").RootElement;
        var result = EavMapper.NormalizeJsonElement(je).ShouldBeAssignableTo<IReadOnlyDictionary<string, object?>>();
        var inner = result!["outer"].ShouldBeAssignableTo<IReadOnlyDictionary<string, object?>>();
        inner!["inner"].ShouldBe("value");
    }

    [Fact]
    public static void json_round_trip_all_scalar_types()
    {
        var schema = SchemaWith(
            ScalarDef("name", ScalarDataType.String),
            ScalarDef("count", ScalarDataType.Integer),
            ScalarDef("active", ScalarDataType.Boolean),
            ScalarDef("price", ScalarDataType.Decimal),
            ScalarDef("dob", ScalarDataType.Date),
            ScalarDef("created", ScalarDataType.DateTime));

        var collection = new AttributeValueCollection(schema);
        collection.Set(Code("name"), "Alice");
        collection.Set(Code("count"), 42);
        collection.Set(Code("active"), true);
        collection.Set(Code("price"), 9.99m);
        collection.Set(Code("dob"), new DateOnly(1990, 3, 21));
        collection.Set(Code("created"), new DateTimeOffset(2025, 6, 1, 0, 0, 0, TimeSpan.Zero));

        var dsos = EavMapper.ToDsoList(schema, collection);
        var json = JsonSerializer.Serialize(dsos);
        var deserialized = JsonSerializer.Deserialize<List<AttributeValueDso.V1>>(json)!;

        var result = EavMapper.ConvertStored(deserialized, schema).Values.ToList();

        result.Count.ShouldBe(6);
        result.First(a => a.Code.Value == "name").UntypedValue.ShouldBe("Alice");
        result.First(a => a.Code.Value == "count").UntypedValue.ShouldBe(42);
        result.First(a => a.Code.Value == "active").UntypedValue.ShouldBe(true);
        result.First(a => a.Code.Value == "price").UntypedValue.ShouldBe(9.99m);
        result.First(a => a.Code.Value == "dob").UntypedValue.ShouldBe(new DateOnly(1990, 3, 21));
        result.First(a => a.Code.Value == "created").UntypedValue.ShouldBe(new DateTimeOffset(2025, 6, 1, 0, 0, 0, TimeSpan.Zero));
    }

    [Fact]
    public static void json_round_trip_complex_attribute()
    {
        var complexType = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
        {
            [AttributeCode.Create("city")] = ComplexAttributeProperty.Of(ScalarDataType.String)
        });
        var schema = SchemaWith(new AttributeDefinition
        {
            Code = AttributeCode.Create("address"),
            AttributeType = complexType,
            Description = AttributeDescription.Create("test")
        });

        var collection = new AttributeValueCollection(schema);
        var dict = new Dictionary<string, object> { ["city"] = "Berlin" }.AsReadOnly();
        collection.Set(Code("address"), (IReadOnlyDictionary<string, object>)dict);

        var dsos = EavMapper.ToDsoList(schema, collection);
        var json = JsonSerializer.Serialize(dsos);
        var deserialized = JsonSerializer.Deserialize<List<AttributeValueDso.V1>>(json)!;

        var result = EavMapper.ConvertStored(deserialized, schema).Values.ToList();

        result.Count.ShouldBe(1);
        var value = result[0].UntypedValue.ShouldBeAssignableTo<IReadOnlyDictionary<string, object?>>();
        value!["city"].ShouldBe("Berlin");
    }

    [Fact]
    public static void json_round_trip_list_attribute()
    {
        var listType = new ListAttributeType(new ScalarAttributeType(ScalarDataType.String));
        var schema = SchemaWith(new AttributeDefinition
        {
            Code = AttributeCode.Create("tags"),
            AttributeType = listType,
            Description = AttributeDescription.Create("test")
        });

        var collection = new AttributeValueCollection(schema);
        var list = new List<object> { "a", "b" }.AsReadOnly();
        collection.Set(Code("tags"), (IReadOnlyList<object>)list);

        var dsos = EavMapper.ToDsoList(schema, collection);
        var json = JsonSerializer.Serialize(dsos);
        var deserialized = JsonSerializer.Deserialize<List<AttributeValueDso.V1>>(json)!;

        var result = EavMapper.ConvertStored(deserialized, schema).Values.ToList();

        result.Count.ShouldBe(1);
        var value = result[0].UntypedValue.ShouldBeAssignableTo<IReadOnlyList<object>>();
        value!.Count.ShouldBe(2);
    }

    [Fact]
    public static void to_attribute_values_nested_dictionary_uses_case_insensitive_comparer()
    {
        var complexType = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
        {
            [AttributeCode.Create("givenName")] = ComplexAttributeProperty.Of(ScalarDataType.String)
        });
        var schema = SchemaWith(new AttributeDefinition
        {
            Code = AttributeCode.Create("name"),
            AttributeType = complexType,
            Description = AttributeDescription.Create("test")
        });
        var json = JsonDocument.Parse("""{"givenName":"Alice"}""").RootElement;
        var dsos = new List<AttributeValueDso.V1> { new("name", json) };

        var result = EavMapper.ConvertStored(dsos, schema).Values.ToList();

        var dict = result[0].UntypedValue.ShouldBeAssignableTo<IReadOnlyDictionary<string, object>>();
        dict!["GIVENNAME"].ShouldBe("Alice");
        dict["givenname"].ShouldBe("Alice");
    }

    [Fact]
    public static void to_attribute_values_duplicate_exact_json_property_names_keep_the_first_value()
    {
        var complexType = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
        {
            [AttributeCode.Create("givenName")] = ComplexAttributeProperty.Of(ScalarDataType.String)
        });
        var schema = SchemaWith(new AttributeDefinition
        {
            Code = AttributeCode.Create("name"),
            AttributeType = complexType,
            Description = AttributeDescription.Create("test")
        });
        var json = JsonDocument.Parse("""{"givenName":"First","givenName":"Second"}""").RootElement;
        var dsos = new List<AttributeValueDso.V1> { new("name", json) };

        var result = EavMapper.ConvertStored(dsos, schema).Values.ToList();

        var dict = result[0].UntypedValue.ShouldBeAssignableTo<IReadOnlyDictionary<string, object>>();
        dict!.Count.ShouldBe(1);
        dict["givenName"].ShouldBe("First");
    }

    [Fact]
    public static void to_attribute_values_duplicate_case_variant_json_property_names_keep_the_first_one()
    {
        var complexType = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
        {
            [AttributeCode.Create("givenName")] = ComplexAttributeProperty.Of(ScalarDataType.String)
        });
        var schema = SchemaWith(new AttributeDefinition
        {
            Code = AttributeCode.Create("name"),
            AttributeType = complexType,
            Description = AttributeDescription.Create("test")
        });
        var json = JsonDocument.Parse(
            """{"givenName":"First","GIVENNAME":"Second","GIVENNAME":"Third"}""").RootElement;
        var dsos = new List<AttributeValueDso.V1> { new("name", json) };

        var result = EavMapper.ConvertStored(dsos, schema).Values.ToList();

        var dict = result[0].UntypedValue.ShouldBeAssignableTo<IReadOnlyDictionary<string, object>>();
        dict!.Count.ShouldBe(1);
        dict["givenName"].ShouldBe("First");
    }

    [Fact]
    public static void to_attribute_values_duplicate_non_exact_json_property_names_keep_the_first_one_when_no_exact_match_exists()
    {
        var complexType = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
        {
            [AttributeCode.Create("givenName")] = ComplexAttributeProperty.Of(ScalarDataType.String)
        });
        var schema = SchemaWith(new AttributeDefinition
        {
            Code = AttributeCode.Create("name"),
            AttributeType = complexType,
            Description = AttributeDescription.Create("test")
        });
        var json = JsonDocument.Parse("""{"GIVENNAME":"First","GIVENNAME":"Second"}""").RootElement;
        var dsos = new List<AttributeValueDso.V1> { new("name", json) };

        var result = EavMapper.ConvertStored(dsos, schema).Values.ToList();

        var dict = result[0].UntypedValue.ShouldBeAssignableTo<IReadOnlyDictionary<string, object>>();
        dict!.Count.ShouldBe(1);
        dict.Values.Single().ShouldBe("First");
    }

    [Fact]
    public static void to_attribute_values_duplicate_json_property_names_nested_inside_a_list_element_do_not_throw()
    {
        var complexType = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
        {
            [AttributeCode.Create("givenName")] = ComplexAttributeProperty.Of(ScalarDataType.String)
        });
        var schema = SchemaWith(new AttributeDefinition
        {
            Code = AttributeCode.Create("names"),
            AttributeType = new ListAttributeType(complexType),
            Description = AttributeDescription.Create("test")
        });
        var json = JsonDocument.Parse("""[{"givenName":"First","givenName":"Second"}]""").RootElement;
        var dsos = new List<AttributeValueDso.V1> { new("names", json) };

        var result = EavMapper.ConvertStored(dsos, schema).Values.ToList();

        var list = result[0].UntypedValue.ShouldBeAssignableTo<IReadOnlyList<object>>();
        var entry = list!.Single().ShouldBeAssignableTo<IReadOnlyDictionary<string, object>>();
        entry!["givenName"].ShouldBe("First");
    }

    [Fact]
    public static void normalize_json_element_does_not_throw_for_duplicate_object_property_names()
    {
        var json = JsonDocument.Parse("""{"a":"first","a":"second"}""").RootElement;

        var result = EavMapper.NormalizeJsonElement(json);

        var dict = result.ShouldBeAssignableTo<IReadOnlyDictionary<string, object?>>();
        dict!["a"].ShouldBe("second");
    }

    [Fact]
    public static void to_attribute_values_drops_overflowing_double_for_top_level_decimal()
    {
        var schema = SchemaWith(ScalarDef("amount", ScalarDataType.Decimal));
        var json = JsonDocument.Parse("1e100").RootElement;
        var dsos = new List<AttributeValueDso.V1> { new("amount", json) };

        var result = EavMapper.ConvertStored(dsos, schema).Values.ToList();

        result.ShouldBeEmpty();
    }

    [Fact]
    public static void to_attribute_values_drops_overflowing_double_for_nested_decimal_property_and_still_reads_entity()
    {
        var complexType = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
        {
            [AttributeCode.Create("amount")] = ComplexAttributeProperty.Of(ScalarDataType.Decimal)
        });
        var schema = SchemaWith(new AttributeDefinition
        {
            Code = AttributeCode.Create("price"),
            AttributeType = complexType,
            Description = AttributeDescription.Create("test")
        });
        var json = JsonDocument.Parse("""{"amount":1e100}""").RootElement;
        var dsos = new List<AttributeValueDso.V1> { new("price", json) };

        var result = EavMapper.ConvertStored(dsos, schema).Values.ToList();

        result.Count.ShouldBe(1);
        var dict = result[0].UntypedValue.ShouldBeAssignableTo<IReadOnlyDictionary<string, object>>();
        dict!.ShouldNotContainKey("amount");
    }

    [Fact]
    public static void to_attribute_values_unknown_nested_properties_are_left_out()
    {
        var complexType = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
        {
            [AttributeCode.Create("givenName")] = ComplexAttributeProperty.Of(ScalarDataType.String)
        });
        var schema = SchemaWith(new AttributeDefinition
        {
            Code = AttributeCode.Create("name"),
            AttributeType = complexType,
            Description = AttributeDescription.Create("test")
        });
        var json = JsonDocument.Parse("""{"foo":"first","FOO":"second","givenName":"Alice"}""").RootElement;
        var dsos = new List<AttributeValueDso.V1> { new("name", json) };

        var result = EavMapper.ConvertStored(dsos, schema).Values.ToList();

        var dict = result[0].UntypedValue.ShouldBeAssignableTo<IReadOnlyDictionary<string, object>>();
        dict.ShouldNotBeNull().ShouldHaveSingleItem().ShouldBe(new KeyValuePair<string, object>("givenName", "Alice"));
    }

    [Fact]
    public static void to_attribute_values_duplicate_keys_in_a_nested_complex_property_keep_the_first_value()
    {
        var detailsType = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
        {
            [AttributeCode.Create("givenName")] = ComplexAttributeProperty.Of(ScalarDataType.String)
        });
        var outerType = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
        {
            [AttributeCode.Create("details")] = ComplexAttributeProperty.Of(detailsType)
        });
        var schema = SchemaWith(new AttributeDefinition
        {
            Code = AttributeCode.Create("person"),
            AttributeType = outerType,
            Description = AttributeDescription.Create("test")
        });
        var json = JsonDocument.Parse("""{"details":{"givenName":"First","givenName":"Second"}}""").RootElement;
        var dsos = new List<AttributeValueDso.V1> { new("person", json) };

        var result = EavMapper.ConvertStored(dsos, schema).Values.ToList();

        var outer = result[0].UntypedValue.ShouldBeAssignableTo<IReadOnlyDictionary<string, object>>();
        var details = outer!["details"].ShouldBeAssignableTo<IReadOnlyDictionary<string, object>>();
        details!["givenName"].ShouldBe("First");
    }

    [Fact]
    public static void to_attribute_values_duplicate_keys_in_a_complex_list_entry_under_a_complex_property_keep_the_first_value()
    {
        var itemType = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
        {
            [AttributeCode.Create("givenName")] = ComplexAttributeProperty.Of(ScalarDataType.String)
        });
        var outerType = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
        {
            [AttributeCode.Create("items")] = ComplexAttributeProperty.Of(new ListAttributeType(itemType))
        });
        var schema = SchemaWith(new AttributeDefinition
        {
            Code = AttributeCode.Create("container"),
            AttributeType = outerType,
            Description = AttributeDescription.Create("test")
        });
        var json = JsonDocument.Parse("""{"items":[{"givenName":"First","givenName":"Second"}]}""").RootElement;
        var dsos = new List<AttributeValueDso.V1> { new("container", json) };

        var result = EavMapper.ConvertStored(dsos, schema).Values.ToList();

        var outer = result[0].UntypedValue.ShouldBeAssignableTo<IReadOnlyDictionary<string, object>>();
        var items = outer!["items"].ShouldBeAssignableTo<IReadOnlyList<object>>();
        var entry = items!.Single().ShouldBeAssignableTo<IReadOnlyDictionary<string, object>>();
        entry!["givenName"].ShouldBe("First");
    }

    [Fact]
    public static void to_attribute_values_drops_double_at_the_positive_decimal_overflow_boundary()
    {
        var schema = SchemaWith(ScalarDef("amount", ScalarDataType.Decimal));
        var dsos = new List<AttributeValueDso.V1> { new("amount", (double)decimal.MaxValue) };

        var result = EavMapper.ConvertStored(dsos, schema).Values.ToList();

        result.ShouldBeEmpty();
    }

    [Fact]
    public static void to_attribute_values_drops_double_at_the_negative_decimal_overflow_boundary()
    {
        var schema = SchemaWith(ScalarDef("amount", ScalarDataType.Decimal));
        var dsos = new List<AttributeValueDso.V1> { new("amount", (double)decimal.MinValue) };

        var result = EavMapper.ConvertStored(dsos, schema).Values.ToList();

        result.ShouldBeEmpty();
    }

    [Fact]
    public static void to_attribute_values_skips_a_raw_double_even_inside_the_decimal_range()
    {
        // A raw CLR double never complies with the stored-form rules (only a JSON number, a canonical
        // string, or the schema's own CLR type do): nothing the writer stores is ever a bare double, so a
        // double here means the schema changed around an older representation, or a caller fed one in by
        // hand. Either way, it is skipped like any other non-compliant value, never rounded into a decimal.
        var schema = SchemaWith(ScalarDef("amount", ScalarDataType.Decimal));
        var dsos = new List<AttributeValueDso.V1> { new("amount", 1.5d) };

        var result = EavMapper.ConvertStored(dsos, schema).Values.ToList();

        result.ShouldBeEmpty();
    }

    [Fact]
    public static void to_attribute_values_nested_complex_value_is_read_only()
    {
        var complexType = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
        {
            [AttributeCode.Create("city")] = ComplexAttributeProperty.Of(ScalarDataType.String)
        });
        var outerComplex = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
        {
            [AttributeCode.Create("address")] = ComplexAttributeProperty.Of(complexType)
        });
        var schema = SchemaWith(new AttributeDefinition
        {
            Code = AttributeCode.Create("person"),
            AttributeType = outerComplex,
            Description = AttributeDescription.Create("test")
        });
        var json = JsonDocument.Parse("""{"address":{"city":"Berlin"}}""").RootElement;
        var dsos = new List<AttributeValueDso.V1> { new("person", json) };

        var result = EavMapper.ConvertStored(dsos, schema).Values.ToList();

        var outer = result[0].UntypedValue.ShouldBeAssignableTo<IReadOnlyDictionary<string, object>>();
        var nested = (IDictionary<string, object>)outer!["address"];
        nested.IsReadOnly.ShouldBeTrue();
    }

    [Fact]
    public static void to_attribute_values_nested_list_value_is_read_only()
    {
        var outerComplex = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
        {
            [AttributeCode.Create("tags")] = ComplexAttributeProperty.Of(new ListAttributeType(new ScalarAttributeType(ScalarDataType.String)))
        });
        var schema = SchemaWith(new AttributeDefinition
        {
            Code = AttributeCode.Create("item"),
            AttributeType = outerComplex,
            Description = AttributeDescription.Create("test")
        });
        var json = JsonDocument.Parse("""{"tags":["a","b"]}""").RootElement;
        var dsos = new List<AttributeValueDso.V1> { new("item", json) };

        var result = EavMapper.ConvertStored(dsos, schema).Values.ToList();

        var outer = result[0].UntypedValue.ShouldBeAssignableTo<IReadOnlyDictionary<string, object>>();
        var nested = (IList<object>)outer!["tags"];
        nested.IsReadOnly.ShouldBeTrue();
    }

    [Fact]
    public static void to_attribute_values_json_array_skips_null_entries()
    {
        var listType = new ListAttributeType(new ScalarAttributeType(ScalarDataType.String));
        var schema = SchemaWith(new AttributeDefinition
        {
            Code = AttributeCode.Create("tags"),
            AttributeType = listType,
            Description = AttributeDescription.Create("test")
        });
        var json = JsonDocument.Parse("""["a",null,"b"]""").RootElement;
        var dsos = new List<AttributeValueDso.V1> { new("tags", json) };

        var result = EavMapper.ConvertStored(dsos, schema).Values.ToList();

        var list = result[0].UntypedValue.ShouldBeAssignableTo<IReadOnlyList<object>>();
        list!.Count.ShouldBe(2);
        list[0].ShouldBe("a");
        list[1].ShouldBe("b");
    }

    // ConvertStored: strict stored-form rules and path reporting.

    private static AttributeValueDso.V1 Dso(string name, object? value) => new(name, value);

    private static JsonElement Json(string text) => JsonDocument.Parse(text).RootElement;

    [Fact]
    public static void convert_stored_returns_no_values_and_no_paths_with_no_schema()
    {
        var result = EavMapper.ConvertStored([Dso("name", "Alice")], null);

        result.Values.ShouldBeEmpty();
        result.InvalidPaths.ShouldBeEmpty();
    }

    [Fact]
    public static void convert_stored_returns_no_values_and_no_paths_for_null_or_empty_dso_list()
    {
        var schema = SchemaWith(ScalarDef("name", ScalarDataType.String));

        EavMapper.ConvertStored(null, schema).Values.ShouldBeEmpty();
        EavMapper.ConvertStored([], schema).Values.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public static void boolean_json_true_false_complies_at_every_level(bool flag)
    {
        var schema = SchemaWith(ScalarDef("active", ScalarDataType.Boolean));
        var result = EavMapper.ConvertStored([Dso("active", Json(flag ? "true" : "false"))], schema);

        result.Values.Single().UntypedValue.ShouldBe(flag);
        result.InvalidPaths.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("true", true)]
    [InlineData("false", false)]
    public static void boolean_canonical_string_complies_at_every_level(string text, bool expected)
    {
        var schema = SchemaWith(ScalarDef("active", ScalarDataType.Boolean));
        var result = EavMapper.ConvertStored([Dso("active", text)], schema);

        result.Values.Single().UntypedValue.ShouldBe(expected);
    }

    [Theory]
    [InlineData("True", true)]
    [InlineData("False", false)]
    public static void boolean_legacy_string_complies_only_at_top_level(string text, bool expected)
    {
        var schema = SchemaWith(ScalarDef("active", ScalarDataType.Boolean));
        var result = EavMapper.ConvertStored([Dso("active", text)], schema);

        result.Values.Single().UntypedValue.ShouldBe(expected);
    }

    [Fact]
    public static void boolean_legacy_string_does_not_comply_when_nested()
    {
        var complex = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
        {
            [Code("active")] = ComplexAttributeProperty.Of(ScalarDataType.Boolean)
        });
        var schema = SchemaWith(new AttributeDefinition
        {
            Code = Code("flags"),
            AttributeType = complex,
            Description = AttributeDescription.Create("test")
        });
        var result = EavMapper.ConvertStored([Dso("flags", Json("""{"active":"True"}"""))], schema);

        result.Values.Single().UntypedValue.ShouldBeAssignableTo<IReadOnlyDictionary<string, object>>()!.ShouldNotContainKey("active");
        result.InvalidPaths.ShouldBe(["flags.active"]);
    }

    [Theory]
    [InlineData("01")]
    [InlineData(" +7 ")]
    [InlineData("1.0")]
    public static void integer_rejects_non_canonical_text(string text)
    {
        var schema = SchemaWith(ScalarDef("count", ScalarDataType.Integer));
        var result = EavMapper.ConvertStored([Dso("count", text)], schema);

        result.Values.ShouldBeEmpty();
        result.InvalidPaths.ShouldBe(["count"]);
    }

    [Fact]
    public static void integer_rejects_fraction_as_json_number()
    {
        var schema = SchemaWith(ScalarDef("count", ScalarDataType.Integer));
        var result = EavMapper.ConvertStored([Dso("count", Json("1.5"))], schema);

        result.Values.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("1,000")]
    [InlineData("1e-40")]
    [InlineData("1e30")]
    public static void decimal_rejects_non_canonical_text(string text)
    {
        var schema = SchemaWith(ScalarDef("amount", ScalarDataType.Decimal));
        var result = EavMapper.ConvertStored([Dso("amount", text)], schema);

        result.Values.ShouldBeEmpty();
        result.InvalidPaths.ShouldBe(["amount"]);
    }

    [Fact]
    public static void decimal_rejects_a_34_digit_fraction()
    {
        var schema = SchemaWith(ScalarDef("amount", ScalarDataType.Decimal));
        var result = EavMapper.ConvertStored([Dso("amount", "1." + new string('1', 34))], schema);

        result.Values.ShouldBeEmpty();
    }

    [Fact]
    public static void decimal_keeps_trailing_zero_scale()
    {
        var schema = SchemaWith(ScalarDef("amount", ScalarDataType.Decimal));
        var result = EavMapper.ConvertStored([Dso("amount", "1.50")], schema);

        result.Values.Single().UntypedValue.ShouldBe(1.50m);
    }

    [Fact]
    public static void string_accepts_a_json_number_that_passes_the_decimal_rule()
    {
        var schema = SchemaWith(ScalarDef("label", ScalarDataType.String));
        var result = EavMapper.ConvertStored([Dso("label", Json("42"))], schema);

        result.Values.Single().UntypedValue.ShouldBe("42");
    }

    [Theory]
    [InlineData(true, "true")]
    [InlineData(false, "false")]
    public static void string_accepts_json_boolean_as_lowercase_text(bool flag, string expected)
    {
        var schema = SchemaWith(ScalarDef("label", ScalarDataType.String));
        var result = EavMapper.ConvertStored([Dso("label", Json(flag ? "true" : "false"))], schema);

        result.Values.Single().UntypedValue.ShouldBe(expected);
    }

    [Fact]
    public static void date_legacy_top_level_text_complies_only_at_top_level()
    {
        var schema = SchemaWith(ScalarDef("dob", ScalarDataType.Date));
        var result = EavMapper.ConvertStored([Dso("dob", "05/06/2024")], schema);

        result.Values.Single().UntypedValue.ShouldBe(new DateOnly(2024, 5, 6));
    }

    [Fact]
    public static void date_legacy_top_level_text_does_not_comply_when_nested()
    {
        var complex = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
        {
            [Code("dob")] = ComplexAttributeProperty.Of(ScalarDataType.Date)
        });
        var schema = SchemaWith(new AttributeDefinition
        {
            Code = Code("person"),
            AttributeType = complex,
            Description = AttributeDescription.Create("test")
        });
        var result = EavMapper.ConvertStored([Dso("person", Json("""{"dob":"05/06/2024"}"""))], schema);

        result.InvalidPaths.ShouldBe(["person.dob"]);
    }

    [Fact]
    public static void datetime_without_offset_does_not_comply_at_top_level()
    {
        var schema = SchemaWith(ScalarDef("ts", ScalarDataType.DateTime));
        var result = EavMapper.ConvertStored([Dso("ts", "2026-01-01T00:00:00")], schema);

        result.Values.ShouldBeEmpty();
        result.InvalidPaths.ShouldBe(["ts"]);
    }

    [Fact]
    public static void datetime_without_offset_does_not_comply_nested()
    {
        var complex = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
        {
            [Code("ts")] = ComplexAttributeProperty.Of(ScalarDataType.DateTime)
        });
        var schema = SchemaWith(new AttributeDefinition
        {
            Code = Code("event"),
            AttributeType = complex,
            Description = AttributeDescription.Create("test")
        });
        var result = EavMapper.ConvertStored([Dso("event", Json("""{"ts":"2026-01-01T00:00:00"}"""))], schema);

        result.InvalidPaths.ShouldBe(["event.ts"]);
    }

    [Fact]
    public static void dictionary_under_a_scalar_does_not_comply()
    {
        var schema = SchemaWith(ScalarDef("name", ScalarDataType.String));
        var result = EavMapper.ConvertStored([Dso("name", Json("""{"a":"b"}"""))], schema);

        result.Values.ShouldBeEmpty();
        result.InvalidPaths.ShouldBe(["name"]);
    }

    [Fact]
    public static void list_under_a_scalar_does_not_comply()
    {
        var schema = SchemaWith(ScalarDef("name", ScalarDataType.String));
        var result = EavMapper.ConvertStored([Dso("name", Json("""["a","b"]"""))], schema);

        result.Values.ShouldBeEmpty();
    }

    [Fact]
    public static void complex_against_list_does_not_comply()
    {
        var complex = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
        {
            [Code("city")] = ComplexAttributeProperty.Of(ScalarDataType.String)
        });
        var schema = SchemaWith(new AttributeDefinition
        {
            Code = Code("address"),
            AttributeType = complex,
            Description = AttributeDescription.Create("test")
        });
        var result = EavMapper.ConvertStored([Dso("address", Json("""["a","b"]"""))], schema);

        result.Values.ShouldBeEmpty();
        result.InvalidPaths.ShouldBe(["address"]);
    }

    [Fact]
    public static void list_against_complex_does_not_comply()
    {
        var listType = new ListAttributeType(new ScalarAttributeType(ScalarDataType.String));
        var schema = SchemaWith(new AttributeDefinition
        {
            Code = Code("tags"),
            AttributeType = listType,
            Description = AttributeDescription.Create("test")
        });
        var result = EavMapper.ConvertStored([Dso("tags", Json("""{"a":"b"}"""))], schema);

        result.Values.ShouldBeEmpty();
    }

    [Fact]
    public static void stored_null_at_top_level_is_skipped_and_not_listed()
    {
        var schema = SchemaWith(ScalarDef("name", ScalarDataType.String));
        var result = EavMapper.ConvertStored([Dso("name", null)], schema);

        result.Values.ShouldBeEmpty();
        result.InvalidPaths.ShouldBeEmpty();
    }

    [Fact]
    public static void stored_null_nested_in_a_complex_value_is_skipped_and_not_listed()
    {
        var complex = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
        {
            [Code("city")] = ComplexAttributeProperty.Of(ScalarDataType.String)
        });
        var schema = SchemaWith(new AttributeDefinition
        {
            Code = Code("address"),
            AttributeType = complex,
            Description = AttributeDescription.Create("test")
        });
        var result = EavMapper.ConvertStored([Dso("address", Json("""{"city":null}"""))], schema);

        var dict = result.Values.Single().UntypedValue.ShouldBeAssignableTo<IReadOnlyDictionary<string, object>>();
        dict!.ShouldNotContainKey("city");
        result.InvalidPaths.ShouldBeEmpty();
    }

    [Fact]
    public static void stored_null_element_in_a_list_is_skipped_and_not_listed()
    {
        var listType = new ListAttributeType(new ScalarAttributeType(ScalarDataType.String));
        var schema = SchemaWith(new AttributeDefinition
        {
            Code = Code("tags"),
            AttributeType = listType,
            Description = AttributeDescription.Create("test")
        });
        var result = EavMapper.ConvertStored([Dso("tags", Json("""["a",null]"""))], schema);

        result.Values.Single().UntypedValue.ShouldBeAssignableTo<IReadOnlyList<object>>()!.ShouldBe(["a"]);
        result.InvalidPaths.ShouldBeEmpty();
    }

    [Fact]
    public static void a_later_key_that_folds_to_an_already_chosen_property_is_listed()
    {
        var complex = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
        {
            [Code("givenName")] = ComplexAttributeProperty.Of(ScalarDataType.String)
        });
        var schema = SchemaWith(new AttributeDefinition
        {
            Code = Code("name"),
            AttributeType = complex,
            Description = AttributeDescription.Create("test")
        });
        var result = EavMapper.ConvertStored([Dso("name", Json("""{"givenName":"First","GIVENNAME":"Second"}"""))], schema);

        result.InvalidPaths.ShouldBe(["name.givenName"]);
    }

    [Fact]
    public static void an_invalid_stored_name_is_listed_as_invalid_name_placeholder()
    {
        var schema = SchemaWith(ScalarDef("name", ScalarDataType.String));
        var result = EavMapper.ConvertStored([Dso("has space", "x")], schema);

        result.Values.ShouldBeEmpty();
        result.InvalidPaths.ShouldBe(["<invalid-name>"]);
    }

    [Fact]
    public static void an_undefined_attribute_is_listed_by_its_stored_name()
    {
        var schema = SchemaWith(ScalarDef("name", ScalarDataType.String));
        var result = EavMapper.ConvertStored([Dso("legacy_attr", "x")], schema);

        result.Values.ShouldBeEmpty();
        result.InvalidPaths.ShouldBe(["legacy_attr"]);
    }

    [Fact]
    public static void an_unknown_nested_property_is_listed_as_invalid_name_placeholder_when_not_a_valid_code()
    {
        var complex = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
        {
            [Code("city")] = ComplexAttributeProperty.Of(ScalarDataType.String)
        });
        var schema = SchemaWith(new AttributeDefinition
        {
            Code = Code("address"),
            AttributeType = complex,
            Description = AttributeDescription.Create("test")
        });
        var result = EavMapper.ConvertStored([Dso("address", Json("""{"not valid!":"x","city":"Berlin"}"""))], schema);

        result.InvalidPaths.ShouldBe(["address.<invalid-name>"]);
    }

    [Fact]
    public static void list_index_paths_are_reported_for_non_compliant_elements()
    {
        var listType = new ListAttributeType(new ScalarAttributeType(ScalarDataType.Integer));
        var schema = SchemaWith(new AttributeDefinition
        {
            Code = Code("counts"),
            AttributeType = listType,
            Description = AttributeDescription.Create("test")
        });
        var result = EavMapper.ConvertStored([Dso("counts", Json("""[1,"bad",3]"""))], schema);

        var list = result.Values.Single().UntypedValue.ShouldBeAssignableTo<IReadOnlyList<object>>();
        list!.ShouldBe([1, 3]);
        result.InvalidPaths.ShouldBe(["counts[1]"]);
    }

    [Fact]
    public static void nested_property_under_a_list_element_reports_an_indexed_path()
    {
        var complex = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
        {
            [Code("street")] = ComplexAttributeProperty.Of(ScalarDataType.String)
        });
        var listType = new ListAttributeType(complex);
        var schema = SchemaWith(new AttributeDefinition
        {
            Code = Code("addresses"),
            AttributeType = listType,
            Description = AttributeDescription.Create("test")
        });
        var result = EavMapper.ConvertStored(
            [Dso("addresses", Json("""[{"street":"A"},{"street":{"nested":"x"}}]"""))], schema);

        result.InvalidPaths.ShouldBe(["addresses[1].street"]);
    }

    [Fact]
    public static void only_the_whole_value_path_is_listed_when_the_whole_value_fails()
    {
        var complex = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
        {
            [Code("city")] = ComplexAttributeProperty.Of(ScalarDataType.String)
        });
        var schema = SchemaWith(new AttributeDefinition
        {
            Code = Code("address"),
            AttributeType = complex,
            Description = AttributeDescription.Create("test")
        });
        var result = EavMapper.ConvertStored([Dso("address", "not_an_object")], schema);

        result.InvalidPaths.ShouldBe(["address"]);
    }

    [Fact]
    public static void a_later_duplicate_top_level_entry_with_the_same_exact_name_keeps_the_first_value()
    {
        var schema = SchemaWith(ScalarDef("name", ScalarDataType.String));
        var result = EavMapper.ConvertStored([Dso("name", "First"), Dso("name", "Second")], schema);

        result.Values.Single().UntypedValue.ShouldBe("First");
        result.InvalidPaths.ShouldBe(["name"]);
    }

    [Fact]
    public static void a_later_duplicate_top_level_entry_that_differs_only_in_case_keeps_the_first_value()
    {
        var schema = SchemaWith(ScalarDef("name", ScalarDataType.String));
        var result = EavMapper.ConvertStored([Dso("name", "First"), Dso("Name", "Second")], schema);

        result.Values.Single().UntypedValue.ShouldBe("First");
        result.InvalidPaths.ShouldBe(["name"]);
    }

    [Fact]
    public static void when_the_first_top_level_entry_does_not_comply_the_slot_is_still_claimed_and_the_later_one_is_dropped()
    {
        var schema = SchemaWith(ScalarDef("count", ScalarDataType.Integer));
        var result = EavMapper.ConvertStored([Dso("count", "not_a_number"), Dso("count", 42)], schema);

        result.Values.ShouldBeEmpty();
        result.InvalidPaths.ShouldBe(["count", "count"]);
    }
}
