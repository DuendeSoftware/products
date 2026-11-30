// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using Duende.Storage.Internal.Querying.Expressions;
using Duende.Storage.Internal.Querying.Fields;
using Duende.Storage.Internal.Querying.SearchFields;

namespace Duende.Storage.Internal.Querying;

/// <summary>
/// Pins the current deterministic hashing (and uppercasing/LIKE-value folding) of search field values and
/// field expressions for representative mixed-case and non-ASCII inputs, so a later change to how keys and
/// search fields are folded (for example, declared case sensitivity) can be shown not to change these
/// hashes for unaffected fields.
///
/// The expected literals below were captured from the current (unchanged) production code; they must never
/// be computed via the same production function they're pinning.
/// </summary>
public sealed class SearchFieldHashCompatibilityTests
{
    private static readonly StringField EmailsValueField = new("emails.Value");
    private static readonly ExactMatchField ApiKeyField = new("apiKey");
    private static readonly ExactMatchField TagsField = new("tags");
    private static readonly StringField TagField = new("Tag");
    private static readonly ExactMatchField ApiKeyPascalField = new("ApiKey");

    [Fact]
    public void string_scalar_field_path_and_values_are_pinned()
    {
        var field = SearchFieldValue.String(EmailsValueField, "Bob.Smith@Example.com");

        field.FieldPath.ShouldBe("EMAILS.VALUE");
        field.FieldPathId.ShouldBe(Guid.Parse("45aa6524-c732-d63a-ada3-56ad96a7fab6"));
        field.StringValue.ShouldBe("BOB.SMITH@EXAMPLE.COM");
        field.GuidValue.ShouldBe(Guid.Parse("f3363917-81a0-5b61-82a0-21210d176d5b"));
    }

    [Fact]
    public void string_array_item_field_path_and_values_are_pinned()
    {
        var field = SearchFieldValue.String(EmailsValueField, "straße-Ärger", itemIndex: 2);

        field.FieldPath.ShouldBe("EMAILS.VALUE");
        field.FieldPathId.ShouldBe(Guid.Parse("45aa6524-c732-d63a-ada3-56ad96a7fab6"));
        field.ItemIndex.ShouldBe(2);
        field.StringValue.ShouldBe("STRAßE-ÄRGER");
        field.GuidValue.ShouldBe(Guid.Parse("06507a9c-f4f8-b2d9-ea25-8d113aeb297f"));
    }

    [Fact]
    public void exact_match_scalar_field_path_and_value_are_pinned()
    {
        var field = SearchFieldValue.ExactMatch(ApiKeyField, "a\"b<c+d");

        field.FieldPath.ShouldBe("APIKEY");
        field.FieldPathId.ShouldBe(Guid.Parse("88f41d77-4171-d311-9138-eb60df756e6b"));
        field.StringValue.ShouldBeNull();
        field.GuidValue.ShouldBe(Guid.Parse("30435c34-b792-3e7d-a72a-ff093d0b2480"));
    }

    [Fact]
    public void exact_match_array_item_field_path_and_value_are_pinned()
    {
        var field = SearchFieldValue.ExactMatch(TagsField, "Straße", itemIndex: 1);

        field.FieldPath.ShouldBe("TAGS");
        field.FieldPathId.ShouldBe(Guid.Parse("9fdc1948-8322-2dad-ac18-ec754438428b"));
        field.ItemIndex.ShouldBe(1);
        field.StringValue.ShouldBeNull();
        field.GuidValue.ShouldBe(Guid.Parse("a43d4d11-0a64-15f0-6fcb-fec35f0fd1ed"));
    }

    [Fact]
    public void string_field_equals_hash_is_pinned()
    {
        var expression = (EqualExpression)new StringField("Tag").Equals("Straße-Ärger");

        expression.Value.ShouldBe(Guid.Parse("06507a9c-f4f8-b2d9-ea25-8d113aeb297f"));
    }

    [Fact]
    public void string_field_in_hashes_are_pinned()
    {
        var expression = (InExpression)new StringField("Tag").In(["Straße", "Ärger"]);

        expression.Values.Cast<Guid>().ShouldBe(
        [
            Guid.Parse("a43d4d11-0a64-15f0-6fcb-fec35f0fd1ed"),
            Guid.Parse("5c05fbaa-8b94-87f8-091a-03bbee772660"),
        ]);
    }

    [Fact]
    public void string_field_contains_like_value_is_pinned()
    {
        var expression = (ContainsExpression)new StringField("Tag").Contains("Straße+Ärger");

        expression.Value.ShouldBe("STRAßE+ÄRGER");
    }

    [Fact]
    public void string_field_starts_with_like_value_is_pinned()
    {
        var expression = (StartsWithExpression)new StringField("Tag").StartsWith("Straße");

        expression.Value.ShouldBe("STRAßE");
    }

    [Fact]
    public void string_field_ends_with_like_value_is_pinned()
    {
        var expression = (EndsWithExpression)new StringField("Tag").EndsWith("Ärger");

        expression.Value.ShouldBe("ÄRGER");
    }

    [Fact]
    public void exact_match_field_equals_hash_is_pinned()
    {
        var expression = (EqualExpression)new ExactMatchField("ApiKey").Equals("a\"b<c+d");

        expression.Value.ShouldBe(Guid.Parse("30435c34-b792-3e7d-a72a-ff093d0b2480"));
    }

    [Fact]
    public void exact_match_field_in_hashes_are_pinned()
    {
        var expression = (InExpression)new ExactMatchField("ApiKey").In(["Straße", "Ärger"]);

        expression.Values.Cast<Guid>().ShouldBe(
        [
            Guid.Parse("a43d4d11-0a64-15f0-6fcb-fec35f0fd1ed"),
            Guid.Parse("5c05fbaa-8b94-87f8-091a-03bbee772660"),
        ]);
    }

    [Fact]
    public void string_array_field_contains_hash_is_pinned()
    {
        var expression = (EqualExpression)new StringArrayField("Tags").Contains("Straße-Ärger");

        expression.Value.ShouldBe(Guid.Parse("06507a9c-f4f8-b2d9-ea25-8d113aeb297f"));
    }

    [Fact]
    public void search_fields_builder_add_string_is_pinned()
    {
        var values = new SearchFieldsBuilder()
            .Add(TagField, "Straße-Ärger")
            .Build();

        var field = values.Single();
        field.FieldPath.ShouldBe("TAG");
        field.StringValue.ShouldBe("STRAßE-ÄRGER");
        field.GuidValue.ShouldBe(Guid.Parse("06507a9c-f4f8-b2d9-ea25-8d113aeb297f"));
    }

    [Fact]
    public void search_fields_builder_add_exact_match_is_pinned()
    {
        var values = new SearchFieldsBuilder()
            .Add(ApiKeyPascalField, "a\"b<c+d")
            .Build();

        var field = values.Single();
        field.FieldPath.ShouldBe("APIKEY");
        field.StringValue.ShouldBeNull();
        field.GuidValue.ShouldBe(Guid.Parse("30435c34-b792-3e7d-a72a-ff093d0b2480"));
    }
}
