// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using Duende.Storage.Internal.Querying.Expressions;
using Duende.Storage.Internal.Querying.Fields;
using Duende.Storage.Internal.Querying.SearchFields;

namespace Duende.Storage.Internal;

/// <summary>
/// Tests the single "searchable string" validation rule in <see cref="StringNormalization"/>
/// (well-formed UTF-16, no U+0000, and — for written values — the indexed-value length limit), and
/// <see cref="StringNormalization.PrefixUpperBound"/>, the shared prefix-upper-bound computation used by
/// <c>PostgreSqlDialect</c>.
/// </summary>
public sealed class StringNormalizationTests
{
    // --- PrefixUpperBound ---

    [Fact]
    public void prefix_upper_bound_increments_the_last_ascii_character() =>
        StringNormalization.PrefixUpperBound("abc").ShouldBe("abd");

    [Fact]
    public void prefix_upper_bound_skips_the_surrogate_gap_after_u_d7ff()
    {
        // U+D7FF is the last scalar value before the surrogate gap (U+D800..U+DFFF). Incrementing it must
        // not produce a lone surrogate (U+D800) — it must land on the first valid scalar after the gap.
        var prefix = "a\uD7FF";

        var bound = StringNormalization.PrefixUpperBound(prefix);

        bound.ShouldBe("a\uE000");
    }

    [Fact]
    public void prefix_upper_bound_increments_u_e000()
    {
        var prefix = "a\uE000";

        var bound = StringNormalization.PrefixUpperBound(prefix);

        bound.ShouldBe("a\uE001");
    }

    [Fact]
    public void prefix_upper_bound_increments_u_ffff_into_a_supplementary_scalar_value()
    {
        var prefix = "a\uFFFF";

        var bound = StringNormalization.PrefixUpperBound(prefix);

        bound.ShouldBe("a\U00010000");
    }

    [Fact]
    public void prefix_upper_bound_increments_a_surrogate_pair_u_10000()
    {
        // U+10000 is encoded as the surrogate pair \uD800\uDC00.
        var prefix = "a\U00010000";

        var bound = StringNormalization.PrefixUpperBound(prefix);

        bound.ShouldBe("a\U00010001");
    }

    [Fact]
    public void prefix_upper_bound_increments_an_emoji_surrogate_pair()
    {
        var prefix = "a\U0001F600"; // 😀

        var bound = StringNormalization.PrefixUpperBound(prefix);

        bound.ShouldBe("a\U0001F601"); // 😁
    }

    [Fact]
    public void prefix_upper_bound_returns_null_for_the_maximum_scalar_value()
    {
        var prefix = "a\U0010FFFF";

        StringNormalization.PrefixUpperBound(prefix).ShouldBeNull();
    }

    [Fact]
    public void prefix_upper_bound_returns_null_for_an_empty_prefix() =>
        StringNormalization.PrefixUpperBound(string.Empty).ShouldBeNull();

    // --- Searchable-string validation: writes (SearchFieldValue), via StringNormalization.Value/ValueHash ---

    private static readonly StringField TestField = new("path");

    [Fact]
    public void write_rejects_a_lone_high_surrogate()
    {
        var value = "ab\uD800cd";

        var ex = Should.Throw<ArgumentException>(() => SearchFieldValue.String(TestField, value));
        ex.ParamName.ShouldBe("value");
    }

    [Fact]
    public void write_rejects_a_lone_low_surrogate()
    {
        var value = "ab\uDC00cd";

        var ex = Should.Throw<ArgumentException>(() => SearchFieldValue.String(TestField, value));
        ex.ParamName.ShouldBe("value");
    }

    [Fact]
    public void write_rejects_a_null_character()
    {
        var value = "ab\0cd";

        var ex = Should.Throw<ArgumentException>(() => SearchFieldValue.String(TestField, value));
        ex.ParamName.ShouldBe("value");
    }

    [Fact]
    public void write_accepts_a_valid_surrogate_pair()
    {
        var value = "ab\U0001F600cd"; // 😀

        var field = SearchFieldValue.String(TestField, value);

        field.StringValue.ShouldBe(value.ToUpperInvariant());
    }

    [Fact]
    public void write_rejects_a_value_longer_than_the_indexed_length_limit()
    {
        var value = new string('a', SearchFieldValueLimits.MaxStringValueLength + 1);

        var ex = Should.Throw<ArgumentException>(() => SearchFieldValue.String(TestField, value));
        ex.ParamName.ShouldBe("value");
    }

    [Fact]
    public void write_exact_match_rejects_a_lone_surrogate()
    {
        var value = "ab\uD800cd";

        var ex = Should.Throw<ArgumentException>(() => SearchFieldValue.ExactMatch(TestField, value));
        ex.ParamName.ShouldBe("value");
    }

    // --- Searchable-string validation: queries (StringField/ExactMatchField/StringArrayField, FilterTranslator) ---

    [Fact]
    public void query_equals_rejects_a_lone_surrogate()
    {
        var ex = Should.Throw<ArgumentException>(() => TestField.Equals("ab\uD800cd"));
        ex.ParamName.ShouldBe("value");
    }

    [Fact]
    public void query_contains_rejects_a_lone_surrogate()
    {
        var ex = Should.Throw<ArgumentException>(() => TestField.Contains("ab\uDC00cd"));
        ex.ParamName.ShouldBe("value");
    }

    [Fact]
    public void query_starts_with_rejects_a_null_character()
    {
        var ex = Should.Throw<ArgumentException>(() => TestField.StartsWith("ab\0cd"));
        ex.ParamName.ShouldBe("value");
    }

    [Fact]
    public void query_starts_with_accepts_a_valid_surrogate_pair()
    {
        var expression = (StartsWithExpression)TestField.StartsWith("ab\U0001F600");

        expression.Value.ShouldBe("AB\U0001F600");
    }

    [Fact]
    public void query_value_longer_than_the_indexed_length_limit_is_allowed()
    {
        // Query values (Contains/StartsWith/etc. literals) are not length-limited: a pattern longer than
        // the indexed-value limit can simply never match, which is a correct empty result, not an error.
        var value = new string('a', SearchFieldValueLimits.MaxStringValueLength + 1);

        var expression = (StartsWithExpression)TestField.StartsWith(value);

        expression.Value.Length.ShouldBe(value.Length);
    }

    [Fact]
    public void filter_translator_scim_filter_rejects_a_lone_surrogate()
    {
        var resolver = new SingleFieldResolver(TestField);
        var translator = new Duende.Storage.Internal.Filtering.FilterTranslator(resolver);

        // A lone surrogate can't appear in a well-formed filter *string* literal written in source, but it
        // can arrive as a parsed value (e.g. from a client-supplied filter) carrying an unpaired surrogate;
        // simulate that by translating a ComparisonExpression built directly with such a value.
        var expression = new Duende.Storage.Internal.Filtering.Expressions.ComparisonExpression(
            new Duende.Storage.Internal.Filtering.Expressions.AttributePathExpression("path"),
            Duende.Storage.Internal.Filtering.ComparisonOperator.StartsWith,
            "ab\uD800cd");

        // FilterTranslator wraps StringNormalization's ArgumentException into FilterParseException — the
        // type SCIM endpoints map to 400 invalidFilter — instead of letting it escape uncaught.
        var ex = Should.Throw<Duende.Storage.Internal.Querying.FilterParseException>(() => translator.Translate(expression));
        ex.Message.ShouldContain("not a valid search string");
    }

    private sealed class SingleFieldResolver(Field field) : IQueryAttributeTypeResolver
    {
        public Field ResolveField(string attributePath) => field;
    }
}
