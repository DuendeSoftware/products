// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using Duende.Storage.Internal.Querying.Expressions;
using Duende.Storage.Internal.Querying.Fields;

namespace Duende.Storage.Internal.Querying.SearchFields;

public sealed class SearchFieldsBuilderTests
{
    private static Guid HashOf(Field field, string value)
    {
        var expression = field switch
        {
            StringField s => s.Equals(value),
            ExactMatchField e => e.Equals(value),
            _ => throw new InvalidOperationException("Unsupported field type for hashing.")
        };
        return (Guid)((EqualExpression)expression).Value;
    }

    [Fact]
    public void sensitive_and_insensitive_fields_for_the_same_path_do_not_collide()
    {
        var insensitive = new StringField("name");
        var sensitive = new StringField("name", casing: StringCasing.Sensitive);

        var builder = new SearchFieldsBuilder()
            .Add(insensitive, "Bob")
            .Add(sensitive, "Bob");

        var values = builder.Build().ToList();

        values.Count.ShouldBe(2);
        values[0].FieldPathId.ShouldNotBe(values[1].FieldPathId);
        values[0].FieldPathId.ShouldBe(insensitive.PathId);
        values[1].FieldPathId.ShouldBe(sensitive.PathId);
    }

    [Fact]
    public void writing_the_same_field_and_item_index_twice_throws()
    {
        var field = new StringField("tags", isMultiValued: true);

        var builder = new SearchFieldsBuilder().Add(field, 0, "work");

        _ = Should.Throw<ArgumentException>(() => builder.Add(field, 0, "home"));
    }

    [Fact]
    public void writing_the_same_field_with_different_item_indexes_does_not_throw()
    {
        var field = new StringField("tags", isMultiValued: true);

        var builder = new SearchFieldsBuilder()
            .Add(field, 0, "work")
            .Add(field, 1, "home");

        builder.Build().Count.ShouldBe(2);
    }

    [Fact]
    public void sensitive_string_field_stores_the_raw_value_and_its_hash()
    {
        var field = new StringField("name", casing: StringCasing.Sensitive);

        var value = new SearchFieldsBuilder().Add(field, "Bob").Build().Single();

        value.StringValue.ShouldBe("Bob");
        value.GuidValue.ShouldBe(HashOf(field, "Bob"));
    }

    [Fact]
    public void insensitive_string_field_uppercases_the_value()
    {
        var field = new StringField("name");

        var value = new SearchFieldsBuilder().Add(field, "Bob").Build().Single();

        value.StringValue.ShouldBe("BOB");
        value.GuidValue.ShouldBe(HashOf(field, "Bob"));
    }

    [Fact]
    public void sensitive_and_insensitive_exact_match_fields_hash_differently_and_store_no_string_value()
    {
        var insensitive = new ExactMatchField("apiKey");
        var sensitive = new ExactMatchField("apiKey", casing: StringCasing.Sensitive);

        var values = new SearchFieldsBuilder()
            .Add(insensitive, "Bob")
            .Add(sensitive, "Bob")
            .Build()
            .ToList();

        values[0].StringValue.ShouldBeNull();
        values[1].StringValue.ShouldBeNull();
        values[0].GuidValue.ShouldBe(HashOf(insensitive, "Bob"));
        values[1].GuidValue.ShouldBe(HashOf(sensitive, "Bob"));
        values[0].GuidValue.ShouldNotBe(values[1].GuidValue);
    }

    [Fact]
    public void number_field_scalar_and_array_item_are_written_with_the_fields_path_id()
    {
        var field = new NumberField("score");

        var scalar = new SearchFieldsBuilder().Add(field, 1.5m).Build().Single();
        scalar.FieldPathId.ShouldBe(field.PathId);
        scalar.NumberValue.ShouldBe(1.5m);

        var arrayField = new NumberField("scores", isMultiValued: true);
        var item = new SearchFieldsBuilder().Add(arrayField, 0, 2.5m).Build().Single();
        item.FieldPathId.ShouldBe(arrayField.PathId);
        item.ItemIndex.ShouldBe(0);
        item.NumberValue.ShouldBe(2.5m);
    }

    [Fact]
    public void datetime_field_scalar_and_array_item_are_written_with_the_fields_path_id()
    {
        var value = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var field = new DateTimeField("recordedAt");

        var scalar = new SearchFieldsBuilder().Add(field, value).Build().Single();
        scalar.FieldPathId.ShouldBe(field.PathId);
        scalar.DateTimeValue.ShouldBe(value);

        var arrayField = new DateTimeField("events", isMultiValued: true);
        var item = new SearchFieldsBuilder().Add(arrayField, 0, value).Build().Single();
        item.FieldPathId.ShouldBe(arrayField.PathId);
        item.ItemIndex.ShouldBe(0);
        item.DateTimeValue.ShouldBe(value);
    }

    [Fact]
    public void datetime_field_accepts_a_plain_datetime_scalar_and_array_item()
    {
        var value = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var field = new DateTimeField("recordedAt");

        var scalar = new SearchFieldsBuilder().Add(field, value).Build().Single();
        scalar.FieldPathId.ShouldBe(field.PathId);
        scalar.DateTimeValue.ShouldBe(value);

        var arrayField = new DateTimeField("events", isMultiValued: true);
        var item = new SearchFieldsBuilder().Add(arrayField, 0, value).Build().Single();
        item.FieldPathId.ShouldBe(arrayField.PathId);
        item.ItemIndex.ShouldBe(0);
        item.DateTimeValue.ShouldBe(value);
    }

    [Fact]
    public void boolean_field_scalar_and_array_item_are_written_with_the_fields_path_id()
    {
        var field = new BooleanField("isActive");

        var scalar = new SearchFieldsBuilder().Add(field, true).Build().Single();
        scalar.FieldPathId.ShouldBe(field.PathId);
        scalar.BooleanValue.ShouldBe(true);

        var arrayField = new BooleanField("flags", isMultiValued: true);
        var item = new SearchFieldsBuilder().Add(arrayField, 0, false).Build().Single();
        item.FieldPathId.ShouldBe(arrayField.PathId);
        item.ItemIndex.ShouldBe(0);
        item.BooleanValue.ShouldBe(false);
    }

    [Fact]
    public void guid_field_scalar_and_array_item_are_written_with_the_fields_path_id()
    {
        var value = Guid.NewGuid();
        var field = new GuidField("resourceId");

        var scalar = new SearchFieldsBuilder().Add(field, value).Build().Single();
        scalar.FieldPathId.ShouldBe(field.PathId);
        scalar.GuidValue.ShouldBe(value);

        var arrayField = new GuidField("correlationIds", isMultiValued: true);
        var item = new SearchFieldsBuilder().Add(arrayField, 0, value).Build().Single();
        item.FieldPathId.ShouldBe(arrayField.PathId);
        item.ItemIndex.ShouldBe(0);
        item.GuidValue.ShouldBe(value);
    }
}
