// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

namespace Duende.Storage.Internal.Querying;

public sealed class SystemFieldsTests
{
    [Theory]
    [InlineData(SystemFields.Created)]
    [InlineData(SystemFields.CreatedAttributeName)]
    [InlineData("createdat")]
    [InlineData("Created_At")]
    public void try_get_field_resolves_created_at_names_to_the_created_at_field(string fieldPath)
    {
        var resolved = SystemFields.TryGetField(fieldPath, out var field);

        resolved.ShouldBeTrue();
        field.ShouldBeSameAs(SystemFields.CreatedAtField);
    }

    [Theory]
    [InlineData(SystemFields.LastUpdated)]
    [InlineData(SystemFields.LastUpdatedAttributeName)]
    [InlineData("lastupdatedat")]
    [InlineData("Last_Updated_At")]
    public void try_get_field_resolves_last_updated_at_names_to_the_last_updated_at_field(string fieldPath)
    {
        var resolved = SystemFields.TryGetField(fieldPath, out var field);

        resolved.ShouldBeTrue();
        field.ShouldBeSameAs(SystemFields.LastUpdatedAtField);
    }

    [Fact]
    public void try_get_field_returns_false_for_an_unknown_path()
    {
        var resolved = SystemFields.TryGetField("someOtherField", out var field);

        resolved.ShouldBeFalse();
        field.ShouldBeNull();
    }
}
