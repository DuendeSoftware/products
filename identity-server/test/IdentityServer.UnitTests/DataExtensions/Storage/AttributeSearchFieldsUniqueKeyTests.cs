// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.
#nullable enable

using System.Globalization;
using Duende.IdentityServer.DataExtensions;
using Duende.IdentityServer.DataExtensions.Internal;
using Duende.IdentityServer.DataExtensions.Internal.Storage;

namespace IdentityServer.UnitTests.DataExtensions.Storage;

public static class AttributeSearchFieldsUniqueKeyTests
{
    // Schema admin and in-memory registration reject a unique complex/list attribute, but a schema stored
    // before that rule existed can still have one (AttributeSchema.Load doesn't go through AddAttributeDefinition).
    private static AttributeSchema SchemaWithBypassedUniqueList(string code) =>
        AttributeSchema.Load(
        [
            new AttributeDefinition
            {
                Code = AttributeCode.Create(code),
                AttributeType = new ListAttributeType(new ScalarAttributeType(ScalarDataType.String)),
                Description = AttributeDescription.Create("test"),
                IsUnique = true
            }
        ]);

    private static AttributeSchema SchemaWithUniqueScalar(string code) =>
        AttributeSchema.Load(
        [
            new AttributeDefinition
            {
                Code = AttributeCode.Create(code),
                AttributeType = new ScalarAttributeType(ScalarDataType.String),
                Description = AttributeDescription.Create("test"),
                IsUnique = true
            }
        ]);

    private static AttributeSchema SchemaWithUniqueScalar(string code, ScalarDataType dataType) =>
        AttributeSchema.Load(
        [
            new AttributeDefinition
            {
                Code = AttributeCode.Create(code),
                AttributeType = new ScalarAttributeType(dataType),
                Description = AttributeDescription.Create("test"),
                IsUnique = true
            }
        ]);

    [Fact]
    public static void unique_keys_skips_bypassed_unique_list_attribute()
    {
        var schema = SchemaWithBypassedUniqueList("tags");
        var attribute = AttributeValue.Load(AttributeCode.Create("tags"), (IReadOnlyList<object>)new List<object> { "a", "b" });

        var keys = AttributeSearchFields.UniqueKeys(schema, [attribute]).ToList();

        keys.ShouldBeEmpty();
    }

    [Fact]
    public static void two_different_lists_dont_collide_because_unique_key_is_skipped()
    {
        var schema = SchemaWithBypassedUniqueList("tags");
        var first = AttributeValue.Load(AttributeCode.Create("tags"), (IReadOnlyList<object>)new List<object> { "a", "b" });
        var second = AttributeValue.Load(AttributeCode.Create("tags"), (IReadOnlyList<object>)new List<object> { "c", "d" });

        var firstKeys = AttributeSearchFields.UniqueKeys(schema, [first]).ToList();
        var secondKeys = AttributeSearchFields.UniqueKeys(schema, [second]).ToList();

        firstKeys.ShouldBeEmpty();
        secondKeys.ShouldBeEmpty();
    }

    [Fact]
    public static void unique_keys_still_produced_for_scalar_unique_attribute()
    {
        var schema = SchemaWithUniqueScalar("email");
        var attribute = AttributeValue.Load(AttributeCode.Create("email"), "alice@example.com");

        var keys = AttributeSearchFields.UniqueKeys(schema, [attribute]).ToList();

        keys.ShouldHaveSingleItem();
    }

    [Fact]
    public static void unique_key_returns_null_for_bypassed_unique_list_attribute()
    {
        var schema = SchemaWithBypassedUniqueList("tags");

        var key = AttributeSearchFields.UniqueKey(schema, AttributeCode.Create("tags"), new List<object> { "a", "b" });

        key.ShouldBeNull();
    }

    [Fact]
    public static void unique_key_returns_value_for_scalar_unique_attribute()
    {
        var schema = SchemaWithUniqueScalar("email");

        var key = AttributeSearchFields.UniqueKey(schema, AttributeCode.Create("email"), "alice@example.com");

        key.ShouldNotBeNull();
    }

    [Theory]
    [InlineData("1")]
    [InlineData("1.0")]
    [InlineData("1.00")]
    [InlineData("1.000000000000")]
    public static void unique_key_formats_decimal_values_of_different_scale_identically(string literal)
    {
        var schema = SchemaWithUniqueScalar("balance", ScalarDataType.Decimal);
        var value = decimal.Parse(literal, CultureInfo.InvariantCulture);
        var baseline = AttributeSearchFields.UniqueKey(SchemaWithUniqueScalar("balance", ScalarDataType.Decimal), AttributeCode.Create("balance"), 1m);

        var key = AttributeSearchFields.UniqueKey(schema, AttributeCode.Create("balance"), value);

        key.ShouldBe(baseline);
    }

    [Fact]
    public static void unique_key_distinguishes_different_decimal_values()
    {
        var schema = SchemaWithUniqueScalar("balance", ScalarDataType.Decimal);

        var one = AttributeSearchFields.UniqueKey(schema, AttributeCode.Create("balance"), 1.00m);
        var two = AttributeSearchFields.UniqueKey(schema, AttributeCode.Create("balance"), 2.00m);

        one.ShouldNotBe(two);
    }

    [Fact]
    public static void unique_key_converts_lookup_value_to_the_attribute_schema_type()
    {
        var schema = SchemaWithUniqueScalar("balance", ScalarDataType.Decimal);

        var fromDecimal = AttributeSearchFields.UniqueKey(schema, AttributeCode.Create("balance"), 1.00m);
        var fromInt = AttributeSearchFields.UniqueKey(schema, AttributeCode.Create("balance"), 1);

        fromInt.ShouldBe(fromDecimal);
    }

    [Fact]
    public static void unique_key_formats_the_same_instant_in_different_offsets_identically()
    {
        var schema = SchemaWithUniqueScalar("stamp", ScalarDataType.DateTime);
        var utc = new DateTimeOffset(2026, 11, 27, 10, 0, 0, TimeSpan.Zero);
        var plusOne = utc.ToOffset(TimeSpan.FromHours(1));

        var utcKey = AttributeSearchFields.UniqueKey(schema, AttributeCode.Create("stamp"), utc);
        var offsetKey = AttributeSearchFields.UniqueKey(schema, AttributeCode.Create("stamp"), plusOne);

        utcKey.ShouldBe(offsetKey);
    }

    [Fact]
    public static void unique_key_distinguishes_instants_less_than_a_second_apart()
    {
        var schema = SchemaWithUniqueScalar("stamp", ScalarDataType.DateTime);
        var first = new DateTimeOffset(2026, 11, 27, 10, 0, 0, TimeSpan.Zero).AddMilliseconds(100);
        var second = first.AddMilliseconds(800);

        var firstKey = AttributeSearchFields.UniqueKey(schema, AttributeCode.Create("stamp"), first);
        var secondKey = AttributeSearchFields.UniqueKey(schema, AttributeCode.Create("stamp"), second);

        firstKey.ShouldNotBe(secondKey);
    }
}
