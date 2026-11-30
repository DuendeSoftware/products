// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using Duende.Storage.Internal.Querying.Fields;

namespace Duende.Storage.Internal.Querying.SearchFields;

public sealed class SearchFieldValueTests
{
    private static readonly StringField PathField = new("path");

    [Fact]
    public void string_scalar_accepts_value_at_the_maximum_length()
    {
        var value = new string('a', SearchFieldValueLimits.MaxStringValueLength);

        var field = SearchFieldValue.String(PathField, value);

        field.StringValue.ShouldBe(value.ToUpperInvariant());
    }

    [Fact]
    public void string_scalar_refuses_value_longer_than_the_maximum()
    {
        var value = new string('a', SearchFieldValueLimits.MaxStringValueLength + 1);

        var ex = Should.Throw<ArgumentException>(() => SearchFieldValue.String(PathField, value));
        ex.ParamName.ShouldBe("value");
    }

    [Fact]
    public void string_array_item_accepts_value_at_the_maximum_length()
    {
        var value = new string('a', SearchFieldValueLimits.MaxStringValueLength);

        var field = SearchFieldValue.String(PathField, value, itemIndex: 0);

        field.StringValue.ShouldBe(value.ToUpperInvariant());
    }

    [Fact]
    public void string_array_item_refuses_value_longer_than_the_maximum()
    {
        var value = new string('a', SearchFieldValueLimits.MaxStringValueLength + 1);

        var ex = Should.Throw<ArgumentException>(() => SearchFieldValue.String(PathField, value, itemIndex: 0));
        ex.ParamName.ShouldBe("value");
    }

    [Fact]
    public void string_scalar_refuses_a_value_containing_a_null_character()
    {
        var value = "hel\0lo";

        var ex = Should.Throw<ArgumentException>(() => SearchFieldValue.String(PathField, value));
        ex.ParamName.ShouldBe("value");
    }

    [Fact]
    public void string_array_item_refuses_a_value_containing_a_null_character()
    {
        var value = "hel\0lo";

        var ex = Should.Throw<ArgumentException>(() => SearchFieldValue.String(PathField, value, itemIndex: 0));
        ex.ParamName.ShouldBe("value");
    }

    [Fact]
    public void exact_match_scalar_accepts_a_value_longer_than_the_string_field_maximum()
    {
        // ExactMatch stores only a deterministic hash in guid_value, never the raw string, so the
        // write length limit that protects string_value (StringField/StringArrayField) doesn't apply here.
        var field = new ExactMatchField("path");
        var value = new string('a', SearchFieldValueLimits.MaxStringValueLength + 1);

        var result = SearchFieldValue.ExactMatch(field, value);

        _ = result.GuidValue.ShouldNotBeNull();
        result.StringValue.ShouldBeNull();
    }

    [Fact]
    public void exact_match_array_item_accepts_a_value_longer_than_the_string_field_maximum()
    {
        var field = new ExactMatchField("path");
        var value = new string('a', SearchFieldValueLimits.MaxStringValueLength + 1);

        var result = SearchFieldValue.ExactMatch(field, value, itemIndex: 0);

        _ = result.GuidValue.ShouldNotBeNull();
        result.StringValue.ShouldBeNull();
    }
}
