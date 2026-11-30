// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using Duende.Storage.Internal.Querying.Fields;

namespace Duende.Storage.Internal.Querying;

/// <summary>
/// Tests the casing model for string search fields: the default (<see cref="StringCasing.Insensitive"/>) PathId
/// and value hashes match the historical, unchanged behavior pinned by <c>SearchFieldHashCompatibilityTests</c>,
/// while a <see cref="StringCasing.Sensitive"/> field computes a different, independently pinned PathId and
/// keeps its values unfolded.
/// </summary>
public sealed class StringCasingTests
{
    [Fact]
    public void insensitive_is_the_default_casing_for_string_fields()
    {
        var field = new StringField("Tag");

        field.Casing.ShouldBe(StringCasing.Insensitive);
    }

    [Fact]
    public void insensitive_path_id_matches_the_historical_golden_value()
    {
        // Reuses the golden literal from SearchFieldHashCompatibilityTests.string_field_equals_hash_is_pinned
        // (field path "Tag"), proving the new PathId computation doesn't change insensitive field identity.
        var field = new StringField("Tag");

        field.PathId.ShouldBe(Guid.Parse("39f744e4-e556-a4b2-01eb-9471db89e7c9"));
    }

    [Fact]
    public void insensitive_value_hash_matches_the_historical_golden_value()
    {
        var field = new StringField("Tag");
        var expression = (Duende.Storage.Internal.Querying.Expressions.EqualExpression)field.Equals("Straße-Ärger");

        expression.Value.ShouldBe(Guid.Parse("06507a9c-f4f8-b2d9-ea25-8d113aeb297f"));
    }

    [Fact]
    public void sensitive_path_id_differs_from_insensitive_and_matches_the_pinned_literal()
    {
        var insensitive = new StringField("Tag");
        var sensitive = new StringField("Tag", casing: StringCasing.Sensitive);

        sensitive.PathId.ShouldNotBe(insensitive.PathId);

        // Pinned literal: DeterministicGuidGenerator.Create("TAG" + "\u001Fcs"), computed independently of the
        // production code this test protects, so a later change to the sensitive-path suffix is caught here.
        sensitive.PathId.ShouldBe(Guid.Parse("a85aeac7-7059-4487-4624-ce4f4cfa12f0"));
    }

    [Fact]
    public void sensitive_string_field_values_are_not_folded()
    {
        var field = new StringField("Tag", casing: StringCasing.Sensitive);
        var expression = (Duende.Storage.Internal.Querying.Expressions.ContainsExpression)field.Contains("Straße-Ärger");

        expression.Value.ShouldBe("Straße-Ärger");
    }

    [Fact]
    public void sensitive_string_field_equals_hash_is_the_hash_of_the_raw_value()
    {
        var field = new StringField("Tag", casing: StringCasing.Sensitive);
        var expression = (Duende.Storage.Internal.Querying.Expressions.EqualExpression)field.Equals("Straße-Ärger");

        expression.Value.ShouldBe(DeterministicGuidGenerator.Create("Straße-Ärger"));
    }

    [Fact]
    public void exact_match_field_supports_sensitive_casing()
    {
        var insensitive = new ExactMatchField("ApiKey");
        var sensitive = new ExactMatchField("ApiKey", StringCasing.Sensitive);

        insensitive.Casing.ShouldBe(StringCasing.Insensitive);
        sensitive.Casing.ShouldBe(StringCasing.Sensitive);
        sensitive.PathId.ShouldNotBe(insensitive.PathId);
    }

    [Fact]
    public void string_array_field_supports_sensitive_casing()
    {
        var insensitive = new StringArrayField("Tags");
        var sensitive = new StringArrayField("Tags", StringCasing.Sensitive);

        insensitive.Casing.ShouldBe(StringCasing.Insensitive);
        sensitive.Casing.ShouldBe(StringCasing.Sensitive);
        sensitive.PathId.ShouldNotBe(insensitive.PathId);
    }

    [Fact]
    public void sensitive_string_array_field_contains_hashes_the_raw_unfolded_value()
    {
        var sensitive = new StringArrayField("Tags", StringCasing.Sensitive);
        var insensitive = new StringArrayField("Tags");

        var sensitiveExpression = (Duende.Storage.Internal.Querying.Expressions.EqualExpression)sensitive.Contains("MiXeD-Case");
        var insensitiveExpression = (Duende.Storage.Internal.Querying.Expressions.EqualExpression)insensitive.Contains("MiXeD-Case");

        sensitiveExpression.Value.ShouldBe(DeterministicGuidGenerator.Create("MiXeD-Case"));
        insensitiveExpression.Value.ShouldBe(DeterministicGuidGenerator.Create("MIXED-CASE"));
        sensitiveExpression.Value.ShouldNotBe(insensitiveExpression.Value);
    }

    [Theory]
    [MemberData(nameof(NonStringFields))]
    public void non_string_fields_report_insensitive_casing(Field field)
    {
        field.Casing.ShouldBe(StringCasing.Insensitive);
        field.PathId.ShouldBe(StringNormalization.FieldPathId("PATH", StringCasing.Insensitive));
    }

    public static TheoryData<Field> NonStringFields() => new()
    {
        new NumberField("Path"),
        new BooleanField("Path"),
        new DateTimeField("Path"),
        new GuidField("Path"),
    };
}
