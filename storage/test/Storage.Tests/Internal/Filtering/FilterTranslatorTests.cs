// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using Duende.Storage.Internal.Querying;
using Duende.Storage.Internal.Querying.Expressions;
using Duende.Storage.Internal.Querying.Fields;

namespace Duende.Storage.Internal.Filtering;

/// <summary>
/// Unit tests proving that <see cref="FilterTranslator"/> lets a field's declared <see cref="StringCasing"/>
/// decide how a SCIM filter's string values are normalized, instead of always folding to uppercase.
/// </summary>
public sealed class FilterTranslatorTests
{
    private sealed class TestResolver : IQueryAttributeTypeResolver
    {
        public Field ResolveField(string attributePath) => attributePath.ToLowerInvariant() switch
        {
            "username" => new StringField("userName", casing: StringCasing.Sensitive),
            "name" => new StringField("name"),
            "tags" => new StringArrayField("tags", casing: StringCasing.Sensitive),
            "aliases" => new StringArrayField("aliases"),
            "emails" => new StringArrayField("emails"),
            "apikey" => new ExactMatchField("apiKey", casing: StringCasing.Sensitive),
            "apikeyinsensitive" => new ExactMatchField("apiKeyInsensitive"),
            "age" => new NumberField("age"),
            "active" => new BooleanField("active"),
            "createdat" => new DateTimeField("createdAt"),
            _ => throw new NotSupportedException($"Unknown attribute: {attributePath}")
        };
    }

    private static readonly FilterTranslator Translator = new(new TestResolver());

    // eq/ne on a StringField must compare the deterministic hash (guid_value), not the raw/normalized
    // string (string_value): SQL Server's `=` ignores trailing spaces under ANSI padding, so a raw-value
    // comparison would let "Bob" match a stored "Bob " - see StringField.Equals.

    [Fact]
    public void equal_on_sensitive_string_field_compares_the_hash_with_raw_casing()
    {
        var expression = (EqualExpression)Translator.Translate("userName eq \"Bob\"")!;

        expression.Field.Casing.ShouldBe(StringCasing.Sensitive);
        expression.Value.ShouldBe(StringNormalization.ValueHash("Bob", StringCasing.Sensitive));
    }

    [Fact]
    public void equal_on_insensitive_string_field_compares_the_hash_with_upcased_casing()
    {
        var expression = (EqualExpression)Translator.Translate("name eq \"Bob\"")!;

        expression.Field.Casing.ShouldBe(StringCasing.Insensitive);
        expression.Value.ShouldBe(StringNormalization.ValueHash("Bob", StringCasing.Insensitive));
        expression.Value.ShouldNotBe(StringNormalization.ValueHash("Bob", StringCasing.Sensitive));
    }

    [Theory]
    [InlineData("userName", StringCasing.Sensitive)]
    [InlineData("name", StringCasing.Insensitive)]
    public void equal_on_string_field_does_not_hash_a_trailing_space_variant_the_same(string attribute, StringCasing casing)
    {
        var expression = (EqualExpression)Translator.Translate($"{attribute} eq \"Bob\"")!;

        expression.Value.ShouldNotBe(StringNormalization.ValueHash("Bob ", casing));
    }

    [Theory]
    [InlineData("co")]
    [InlineData("sw")]
    [InlineData("ew")]
    public void string_operators_keep_raw_casing_for_a_sensitive_field(string op)
    {
        var expression = Translator.Translate($"userName {op} \"Bo\"")!;

        var value = expression switch
        {
            ContainsExpression c => c.Value,
            StartsWithExpression s => s.Value,
            EndsWithExpression e => e.Value,
            _ => throw new InvalidOperationException($"Unexpected expression type {expression.GetType().Name}")
        };

        value.ShouldBe("Bo");
    }

    [Theory]
    [InlineData("co")]
    [InlineData("sw")]
    [InlineData("ew")]
    public void string_operators_upcase_the_value_for_an_insensitive_field(string op)
    {
        var expression = Translator.Translate($"name {op} \"Bo\"")!;

        var value = expression switch
        {
            ContainsExpression c => c.Value,
            StartsWithExpression s => s.Value,
            EndsWithExpression e => e.Value,
            _ => throw new InvalidOperationException($"Unexpected expression type {expression.GetType().Name}")
        };

        value.ShouldBe("BO");
    }

    [Fact]
    public void array_contains_on_a_sensitive_array_field_keeps_raw_casing()
    {
        var expression = (ArrayContainsExpression)Translator.Translate("tags eq \"Prod\"")!;

        expression.Field.Casing.ShouldBe(StringCasing.Sensitive);
        expression.Value.ShouldBe("Prod");
    }

    [Fact]
    public void array_contains_on_an_insensitive_array_field_upcases_the_value()
    {
        var expression = (ArrayContainsExpression)Translator.Translate("aliases eq \"Prod\"")!;

        expression.Field.Casing.ShouldBe(StringCasing.Insensitive);
        expression.Value.ShouldBe("PROD");
    }

    [Theory]
    [InlineData("tags co \"Pro\"", "Pro")]
    [InlineData("tags sw \"Pro\"", "Pro")]
    [InlineData("tags ew \"Pro\"", "Pro")]
    [InlineData("aliases co \"Pro\"", "PRO")]
    [InlineData("aliases sw \"Pro\"", "PRO")]
    [InlineData("aliases ew \"Pro\"", "PRO")]
    public void string_operator_on_an_array_field_matches_part_of_any_element_with_the_field_casing(string filter, string expectedValue)
    {
        var arrayField = new TestResolver().ResolveField(filter.Split(' ')[0]);
        var expression = Translator.Translate(filter)!;

        var (field, value) = expression switch
        {
            ContainsExpression c => (c.Field, c.Value),
            StartsWithExpression s => (s.Field, s.Value),
            EndsWithExpression e => (e.Field, e.Value),
            _ => throw new InvalidOperationException($"Unexpected expression type {expression.GetType().Name}")
        };

        field.IsMultiValued.ShouldBeTrue();
        field.Casing.ShouldBe(arrayField.Casing);
        field.PathId.ShouldBe(arrayField.PathId);
        value.ShouldBe(expectedValue);
    }

    [Fact]
    public void complex_array_filter_preserves_the_inner_field_casing()
    {
        // The resolver for "emails.type" would need to exist for a real schema; here we reuse the
        // array-contains resolver indirectly by resolving a complex attribute whose sub-resolver
        // (ArrayElementResolver) must preserve casing when it rebuilds the field.
        var resolver = new ComplexTestResolver();
        var translator = new FilterTranslator(resolver);

        var expression = (ArrayFilterExpression)translator.Translate("emails[type eq \"Work\"]")!;

        var inner = (EqualExpression)expression.Filter;
        inner.Field.Casing.ShouldBe(StringCasing.Sensitive);
        inner.Value.ShouldBe(StringNormalization.ValueHash("Work", StringCasing.Sensitive));
    }

    private sealed class ComplexTestResolver : IQueryAttributeTypeResolver
    {
        public Field ResolveField(string attributePath) => attributePath.ToLowerInvariant() switch
        {
            "emails.type" => new StringField("emails.type", casing: StringCasing.Sensitive),
            "emails.apikey" => new ExactMatchField("emails.apiKey", casing: StringCasing.Sensitive),
            _ => throw new NotSupportedException($"Unknown attribute: {attributePath}")
        };
    }

    // --- Exact-match fields: eq/ne compare hashes, pr is unchanged, everything else throws ---

    [Fact]
    public void exact_match_equal_compares_the_hash_with_declared_casing()
    {
        var expression = (EqualExpression)Translator.Translate("apiKey eq \"Abc\"")!;

        expression.Field.ShouldBe(new ExactMatchField("apiKey", casing: StringCasing.Sensitive));
        expression.Value.ShouldBe(StringNormalization.ValueHash("Abc", StringCasing.Sensitive));
    }

    [Fact]
    public void exact_match_equal_on_an_insensitive_field_hashes_with_insensitive_casing()
    {
        var expression = (EqualExpression)Translator.Translate("apiKeyInsensitive eq \"Abc\"")!;

        expression.Value.ShouldBe(StringNormalization.ValueHash("Abc", StringCasing.Insensitive));
        expression.Value.ShouldNotBe(StringNormalization.ValueHash("Abc", StringCasing.Sensitive));
    }

    [Fact]
    public void exact_match_not_equal_negates_the_hash_comparison()
    {
        var expression = (NotExpression)Translator.Translate("apiKey ne \"Abc\"")!;

        var inner = (EqualExpression)expression.Inner;
        inner.Value.ShouldBe(StringNormalization.ValueHash("Abc", StringCasing.Sensitive));
    }

    [Fact]
    public void exact_match_equal_null_means_not_present()
    {
        var expression = (NotExpression)Translator.Translate("apiKey eq null")!;

        _ = (PresentExpression)expression.Inner;
    }

    [Fact]
    public void exact_match_not_equal_null_means_present()
    {
        var expression = (PresentExpression)Translator.Translate("apiKey ne null")!;

        expression.Field.Path.ShouldBe("APIKEY");
    }

    [Fact]
    public void exact_match_present_is_unchanged()
    {
        var expression = (PresentExpression)Translator.Translate("apiKey pr")!;

        expression.Field.Path.ShouldBe("APIKEY");
    }

    [Theory]
    [InlineData("co")]
    [InlineData("sw")]
    [InlineData("ew")]
    public void exact_match_string_operators_throw(string op)
    {
        var ex = Should.Throw<FilterParseException>(() => Translator.Translate($"apiKey {op} \"Abc\""));

        ex.Message.ShouldContain("APIKEY");
        ex.Message.ShouldContain("eq, ne and pr");
    }

    [Theory]
    [InlineData("gt")]
    [InlineData("ge")]
    [InlineData("lt")]
    [InlineData("le")]
    public void exact_match_ordering_operators_throw(string op)
    {
        var ex = Should.Throw<FilterParseException>(() => Translator.Translate($"apiKey {op} \"Abc\""));

        ex.Message.ShouldContain("APIKEY");
        ex.Message.ShouldContain("eq, ne and pr");
    }

    [Fact]
    public void exact_match_array_subfield_string_operator_is_a_filter_parse_exception()
    {
        var resolver = new ComplexTestResolver();
        var translator = new FilterTranslator(resolver);

        var ex = Should.Throw<FilterParseException>(() => translator.Translate("emails[apiKey co \"Abc\"]"));

        ex.Message.ShouldContain("eq, ne and pr");
    }

    [Fact]
    public void exact_match_array_subfield_ordering_operator_is_a_filter_parse_exception()
    {
        var resolver = new ComplexTestResolver();
        var translator = new FilterTranslator(resolver);

        var ex = Should.Throw<FilterParseException>(() => translator.Translate("emails[apiKey gt \"Abc\"]"));

        ex.Message.ShouldContain("eq, ne and pr");
    }

    [Fact]
    public void string_operator_on_a_non_string_field_is_a_filter_parse_exception()
    {
        var ex = Should.Throw<FilterParseException>(() => Translator.Translate("age co \"3\""));

        ex.Message.ShouldContain("cannot be applied");
    }

    [Fact]
    public void string_operator_with_a_non_string_value_is_a_filter_parse_exception()
    {
        var ex = Should.Throw<FilterParseException>(() => Translator.Translate("userName co 3"));

        ex.Message.ShouldContain("String operator requires a string value");
    }

    [Fact]
    public void number_field_with_an_unparseable_literal_is_a_filter_parse_exception()
    {
        var ex = Should.Throw<FilterParseException>(() => Translator.Translate("age gt \"not-a-number\""));

        ex.Message.ShouldContain("AGE");
    }

    [Fact]
    public void boolean_field_with_an_unparseable_literal_is_a_filter_parse_exception()
    {
        var ex = Should.Throw<FilterParseException>(() => Translator.Translate("active eq \"not-a-bool\""));

        ex.Message.ShouldContain("ACTIVE");
    }

    [Fact]
    public void date_field_with_an_unparseable_literal_is_a_filter_parse_exception()
    {
        var ex = Should.Throw<FilterParseException>(() => Translator.Translate("createdAt gt \"not-a-date\""));

        ex.Message.ShouldContain("CREATEDAT");
    }

    [Fact]
    public void exact_match_array_subfield_compares_the_hash_with_declared_casing()
    {
        var resolver = new ComplexTestResolver();
        var translator = new FilterTranslator(resolver);

        var expression = (ArrayFilterExpression)translator.Translate("emails[apiKey eq \"Abc\"]")!;

        var inner = (EqualExpression)expression.Filter;
        inner.Value.ShouldBe(StringNormalization.ValueHash("Abc", StringCasing.Sensitive));
    }

    // --- An invalid string literal (a literal U+0000 or a lone surrogate, as can arrive once a SCIM
    // request body's JSON string is decoded) must surface as FilterParseException, the type the SCIM
    // endpoints already map to 400 invalidFilter, not as an uncaught ArgumentException from
    // StringNormalization. ---

    public static IEnumerable<object[]> InvalidStringLiterals()
    {
        yield return ["userName eq \"a\u0000b\""];
        yield return ["userName eq \"a\uD800b\""];
        yield return ["userName co \"a\u0000b\""];
        yield return ["userName sw \"a\u0000b\""];
        yield return ["userName ew \"a\u0000b\""];
        yield return ["tags eq \"a\u0000b\""];
        yield return ["apiKey eq \"a\u0000b\""];
    }

    [Theory]
    [MemberData(nameof(InvalidStringLiterals))]
    public void invalid_string_literal_is_a_filter_parse_exception(string filter)
    {
        var ex = Should.Throw<FilterParseException>(() => Translator.Translate(filter));

        ex.Message.ShouldContain("not a valid search string");
    }

    [Fact]
    public void invalid_string_literal_in_array_subfield_is_a_filter_parse_exception()
    {
        var resolver = new ComplexTestResolver();
        var translator = new FilterTranslator(resolver);

        var ex = Should.Throw<FilterParseException>(() => translator.Translate("emails[type eq \"a\u0000b\"]"));

        ex.Message.ShouldContain("not a valid search string");
    }

    // --- A non-string literal (e.g. `userName eq 3`) on a StringField/StringArrayField must be converted
    // to its invariant string form and go through the hash comparison (StringField.Equals/ArrayContainsExpression),
    // never the generic EqualExpression over string_value - otherwise it bypasses the ANSI-padding
    // protection StringField.Equals exists for. ---

    [Fact]
    public void equal_with_an_unquoted_number_on_a_string_field_hashes_its_invariant_string_form()
    {
        var expression = (EqualExpression)Translator.Translate("name eq 3")!;

        expression.Value.ShouldBe(StringNormalization.ValueHash("3", StringCasing.Insensitive));
    }

    [Fact]
    public void equal_with_an_unquoted_boolean_on_a_string_field_hashes_its_lowercase_invariant_form()
    {
        var expression = (EqualExpression)Translator.Translate("name eq true")!;

        expression.Value.ShouldBe(StringNormalization.ValueHash("true", StringCasing.Insensitive));
    }

    [Fact]
    public void equal_with_an_unquoted_number_on_a_string_array_field_hashes_its_invariant_string_form()
    {
        var expression = (ArrayContainsExpression)Translator.Translate("aliases eq 3")!;

        expression.Value.ShouldBe("3");
    }

    [Fact]
    public void not_equal_with_an_unquoted_number_on_a_string_field_negates_the_hash_comparison()
    {
        var expression = (NotExpression)Translator.Translate("name ne 3")!;

        var inner = (EqualExpression)expression.Inner;
        inner.Value.ShouldBe(StringNormalization.ValueHash("3", StringCasing.Insensitive));
    }

    // --- A resolver that maps a system field path (created_at/lastUpdatedAt) to a field whose type
    // doesn't match the system field's declared type (DateTime) is a resolver misconfiguration, not an
    // invalid filter: there's no well-formed filter string a caller could write to avoid it, so it's
    // InvalidOperationException. ---

    private sealed class FixedFieldResolver(Field field) : IQueryAttributeTypeResolver
    {
        public Field ResolveField(string attributePath) => field;
    }

    [Fact]
    public void created_at_resolved_as_a_string_field_is_a_resolver_misconfiguration()
    {
        var translator = new FilterTranslator(new FixedFieldResolver(new StringField(Duende.Storage.Internal.Querying.SystemFields.Created)));

        var ex = Should.Throw<InvalidOperationException>(() => translator.Translate("createdAt eq \"2024-01-01\""));

        ex.Message.ShouldContain("CREATEDAT");
        ex.Message.ShouldContain(nameof(FieldType.String));
        ex.Message.ShouldContain(nameof(FieldType.DateTime));
    }

    [Fact]
    public void last_updated_at_resolved_as_a_number_field_is_a_resolver_misconfiguration()
    {
        var translator = new FilterTranslator(new FixedFieldResolver(new NumberField(Duende.Storage.Internal.Querying.SystemFields.LastUpdated)));

        var ex = Should.Throw<InvalidOperationException>(() => translator.Translate("lastUpdatedAt eq \"2024-01-01\""));

        ex.Message.ShouldContain("LASTUPDATEDAT");
        ex.Message.ShouldContain(nameof(FieldType.Number));
        ex.Message.ShouldContain(nameof(FieldType.DateTime));
    }

    [Fact]
    public void created_at_resolved_as_a_date_time_field_translates_without_error()
    {
        var translator = new FilterTranslator(new FixedFieldResolver(Duende.Storage.Internal.Querying.SystemFields.CreatedAtField));

        var expression = translator.Translate("createdAt eq \"2024-01-01\"");

        _ = expression.ShouldNotBeNull();
    }

    // --- `ne` on a multi-valued field means NOT EXISTS item = value (not "every item differs"); this is
    // pre-existing behaviour on main. The translator-level shape (NotExpression wrapping ArrayContainsExpression,
    // reusing TranslateEqual) is pinned here; the end-to-end exclude/include behaviour against stored data is
    // pinned in FilterTranslatorIntegrationTests (SharedIntegrationTests), unchanged by this change. ---

    [Fact]
    public void not_equal_on_an_array_field_negates_the_array_contains_expression()
    {
        var expression = (NotExpression)Translator.Translate("tags ne \"Bob\"")!;

        var inner = (ArrayContainsExpression)expression.Inner;
        inner.Field.Casing.ShouldBe(StringCasing.Sensitive);
        inner.Value.ShouldBe("Bob");
    }
}
