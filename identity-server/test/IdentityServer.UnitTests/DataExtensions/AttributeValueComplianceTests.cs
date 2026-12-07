// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.
#nullable enable

using Duende.IdentityServer.DataExtensions;
using Duende.IdentityServer.DataExtensions.Internal;
using Duende.IdentityServer.DataExtensions.Internal.Storage;

namespace IdentityServer.UnitTests.DataExtensions;

public static class AttributeValueComplianceTests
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

    private static AttributeSchema ComplexSchema(string attributeCode, string propertyCode, ScalarDataType propertyType) =>
        SchemaWith(new AttributeDefinition
        {
            Code = Code(attributeCode),
            AttributeType = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
            {
                [Code(propertyCode)] = ComplexAttributeProperty.Of(propertyType)
            }),
            Description = AttributeDescription.Create("test")
        });

    private static AttributeSchema ListSchema(string attributeCode, ScalarDataType elementType) =>
        SchemaWith(new AttributeDefinition
        {
            Code = Code(attributeCode),
            AttributeType = new ListAttributeType(new ScalarAttributeType(elementType)),
            Description = AttributeDescription.Create("test")
        });

    [Fact]
    public static void get_errors_rejects_undefined_code()
    {
        var schema = SchemaWith(ScalarDef("name", ScalarDataType.String));
        var values = new[] { AttributeValue.Load(Code("other"), "x") };

        var errors = AttributeValueCompliance.GetErrors(schema, values);

        errors.ShouldNotBeEmpty();
    }

    [Fact]
    public static void get_errors_rejects_duplicate_code()
    {
        var schema = SchemaWith(ScalarDef("name", ScalarDataType.String));
        var values = new List<AttributeValue>
        {
            AttributeValue.Load(Code("name"), "a"),
            AttributeValue.Load(Code("name"), "b")
        };

        var errors = AttributeValueCompliance.GetErrors(schema, values);

        errors.ShouldNotBeEmpty();
    }

    [Fact]
    public static void get_errors_rejects_wrong_attribute_value_type()
    {
        var schema = SchemaWith(ScalarDef("count", ScalarDataType.Integer));
        var values = new[] { AttributeValue.Load(Code("count"), 1L) };

        var errors = AttributeValueCompliance.GetErrors(schema, values);

        errors.ShouldNotBeEmpty();
    }

    [Fact]
    public static void get_errors_rejects_null_untyped_value()
    {
        var schema = SchemaWith(ScalarDef("name", ScalarDataType.String));
        var values = new[] { AttributeValue.Load(Code("name"), (string)null!) };

        var errors = AttributeValueCompliance.GetErrors(schema, values);

        errors.ShouldNotBeEmpty();
    }

    [Fact]
    public static void get_errors_rejects_nested_null_property_value()
    {
        var schema = ComplexSchema("address", "city", ScalarDataType.String);
        var dict = new Dictionary<string, object> { ["city"] = null! };
        var values = new[] { AttributeValue.Load(Code("address"), (IReadOnlyDictionary<string, object>)dict) };

        var errors = AttributeValueCompliance.GetErrors(schema, values);

        errors.ShouldNotBeEmpty();
    }

    [Fact]
    public static void get_errors_rejects_null_list_element()
    {
        var schema = ListSchema("tags", ScalarDataType.String);
        var list = new List<object> { "a", null! };
        var values = new[] { AttributeValue.Load(Code("tags"), (IReadOnlyList<object>)list) };

        var errors = AttributeValueCompliance.GetErrors(schema, values);

        errors.ShouldNotBeEmpty();
    }

    [Fact]
    public static void get_errors_rejects_nested_null_inside_list_elements_dictionary()
    {
        var schema = SchemaWith(new AttributeDefinition
        {
            Code = Code("addresses"),
            AttributeType = new ListAttributeType(new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
            {
                [Code("city")] = ComplexAttributeProperty.Of(ScalarDataType.String)
            })),
            Description = AttributeDescription.Create("test")
        });

        var elementDict = new Dictionary<string, object> { ["city"] = null! };
        var list = new List<object> { elementDict };
        var values = new[] { AttributeValue.Load(Code("addresses"), (IReadOnlyList<object>)list) };

        var errors = AttributeValueCompliance.GetErrors(schema, values);

        errors.ShouldNotBeEmpty();
    }

    [Fact]
    public static void get_errors_rejects_nested_long_as_the_wrong_clr_type()
    {
        var schema = ComplexSchema("address", "zip", ScalarDataType.Integer);
        var dict = new Dictionary<string, object> { ["zip"] = 1L };
        var values = new[] { AttributeValue.Load(Code("address"), (IReadOnlyDictionary<string, object>)dict) };

        var errors = AttributeValueCompliance.GetErrors(schema, values);

        errors.ShouldNotBeEmpty();
    }

    [Fact]
    public static void get_errors_rejects_nested_double_as_the_wrong_clr_type()
    {
        var schema = ComplexSchema("address", "ratio", ScalarDataType.Decimal);
        var dict = new Dictionary<string, object> { ["ratio"] = 1.5d };
        var values = new[] { AttributeValue.Load(Code("address"), (IReadOnlyDictionary<string, object>)dict) };

        var errors = AttributeValueCompliance.GetErrors(schema, values);

        errors.ShouldNotBeEmpty();
    }

    [Fact]
    public static void get_errors_rejects_nested_json_element_as_the_wrong_clr_type()
    {
        var schema = ComplexSchema("address", "city", ScalarDataType.String);
        var json = System.Text.Json.JsonDocument.Parse("\"Berlin\"").RootElement;
        var dict = new Dictionary<string, object> { ["city"] = json };
        var values = new[] { AttributeValue.Load(Code("address"), (IReadOnlyDictionary<string, object>)dict) };

        var errors = AttributeValueCompliance.GetErrors(schema, values);

        errors.ShouldNotBeEmpty();
    }

    [Fact]
    public static void get_errors_rejects_case_colliding_keys()
    {
        var schema = ComplexSchema("address", "city", ScalarDataType.String);
        var dict = new Dictionary<string, object> { ["city"] = "Berlin", ["City"] = "Paris" };
        var values = new[] { AttributeValue.Load(Code("address"), (IReadOnlyDictionary<string, object>)dict) };

        var errors = AttributeValueCompliance.GetErrors(schema, values);

        errors.ShouldNotBeEmpty();
    }

    [Fact]
    public static void get_errors_rejects_unknown_property()
    {
        var schema = ComplexSchema("address", "city", ScalarDataType.String);
        var dict = new Dictionary<string, object> { ["country"] = "Germany" };
        var values = new[] { AttributeValue.Load(Code("address"), (IReadOnlyDictionary<string, object>)dict) };

        var errors = AttributeValueCompliance.GetErrors(schema, values);

        errors.ShouldNotBeEmpty();
    }

    [Fact]
    public static void get_errors_rejects_wrong_nested_type()
    {
        var schema = ComplexSchema("address", "city", ScalarDataType.String);
        var dict = new Dictionary<string, object> { ["city"] = 42 };
        var values = new[] { AttributeValue.Load(Code("address"), (IReadOnlyDictionary<string, object>)dict) };

        var errors = AttributeValueCompliance.GetErrors(schema, values);

        errors.ShouldNotBeEmpty();
    }

    [Fact]
    public static void get_errors_accepts_a_complying_value()
    {
        var schema = SchemaWith(ScalarDef("name", ScalarDataType.String));
        var values = new[] { AttributeValue.Load(Code("name"), "Alice") };

        var errors = AttributeValueCompliance.GetErrors(schema, values);

        errors.ShouldBeEmpty();
    }

    [Theory]
    [MemberData(nameof(RejectedValues))]
    public static void to_dso_list_throws_for_each_rejected_input(IReadOnlyAttributeSchema schema, AttributeValue value) =>
        Should.Throw<InvalidOperationException>(() => EavMapper.ToDsoList(schema, [value]));

    public static IEnumerable<object[]> RejectedValues()
    {
        var intSchema = SchemaWith(ScalarDef("count", ScalarDataType.Integer));
        yield return [intSchema, AttributeValue.Load(Code("count"), 1L)];

        var stringSchema = SchemaWith(ScalarDef("name", ScalarDataType.String));
        yield return [stringSchema, AttributeValue.Load(Code("name"), (string)null!)];

        var complexSchema = ComplexSchema("address", "city", ScalarDataType.String);
        var nestedNullDict = new Dictionary<string, object> { ["city"] = null! };
        yield return [complexSchema, AttributeValue.Load(Code("address"), (IReadOnlyDictionary<string, object>)nestedNullDict)];

        var listSchema = ListSchema("tags", ScalarDataType.String);
        var listWithNull = new List<object> { "a", null! };
        yield return [listSchema, AttributeValue.Load(Code("tags"), (IReadOnlyList<object>)listWithNull)];

        var caseCollidingDict = new Dictionary<string, object> { ["city"] = "Berlin", ["City"] = "Paris" };
        yield return [complexSchema, AttributeValue.Load(Code("address"), (IReadOnlyDictionary<string, object>)caseCollidingDict)];

        var unknownPropertyDict = new Dictionary<string, object> { ["country"] = "Germany" };
        yield return [complexSchema, AttributeValue.Load(Code("address"), (IReadOnlyDictionary<string, object>)unknownPropertyDict)];

        var wrongNestedTypeDict = new Dictionary<string, object> { ["city"] = 42 };
        yield return [complexSchema, AttributeValue.Load(Code("address"), (IReadOnlyDictionary<string, object>)wrongNestedTypeDict)];
    }

    [Fact]
    public static void to_dso_list_throws_with_a_null_schema_and_values()
    {
        var values = new[] { AttributeValue.Load(Code("name"), "Alice") };

        Should.Throw<InvalidOperationException>(() => EavMapper.ToDsoList(null, values));
    }

    [Fact]
    public static void to_dso_list_returns_empty_for_empty_input_even_with_a_null_schema()
    {
        var result = EavMapper.ToDsoList(null, []);

        result.ShouldBeEmpty();
    }

    [Fact]
    public static void writer_formats_a_top_level_datetime_with_the_canonical_text()
    {
        var schema = SchemaWith(ScalarDef("created", ScalarDataType.DateTime));
        var value = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var values = new[] { AttributeValue.Load(Code("created"), value) };

        var result = EavMapper.ToDsoList(schema, values);

        result[0].Value.ShouldBe("2026-01-01T00:00:00+00:00");
    }

    [Fact]
    public static void writer_formats_a_nested_datetime_with_the_canonical_text()
    {
        var schema = ComplexSchema("period", "start", ScalarDataType.DateTime);
        var value = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var dict = new Dictionary<string, object> { ["start"] = value };
        var values = new[] { AttributeValue.Load(Code("period"), (IReadOnlyDictionary<string, object>)dict) };

        var result = EavMapper.ToDsoList(schema, values);

        var written = result[0].Value.ShouldBeAssignableTo<IReadOnlyDictionary<string, object>>();
        written!["start"].ShouldBe("2026-01-01T00:00:00+00:00");
    }

    [Fact]
    public static void writer_followed_by_reader_round_trips_a_complying_value()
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
        collection.Set(Code("created"), new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));

        var dsos = EavMapper.ToDsoList(schema, collection);
        var errors = AttributeValueCompliance.GetErrors(schema, collection);
        errors.ShouldBeEmpty();

        var converted = EavMapper.ConvertStored(dsos, schema);

        converted.InvalidPaths.ShouldBeEmpty();
        converted.Values.Count.ShouldBe(6);
        AttributeValueCompliance.GetErrors(schema, converted.Values).ShouldBeEmpty();
    }
}
