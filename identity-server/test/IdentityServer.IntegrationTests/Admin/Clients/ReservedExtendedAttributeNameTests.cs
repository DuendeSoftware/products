// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.IdentityServer.DataExtensions;
using Duende.IdentityServer.Stores.Storage;

namespace Duende.IdentityServer.IntegrationTests.Admin.Clients;

/// <summary>
/// Tests verifying that an extended attribute code colliding with a built-in search field (for example
/// <c>enabled</c>) is rejected by <see cref="ExtendedAttributeStorage.ValidateIndexable"/> -- the check every
/// entity write (create, update, secret add/delete) runs before it reaches storage -- whichever casing is used.
/// </summary>
public sealed class ReservedExtendedAttributeNameTests
{
    private static IReadOnlyAttributeSchema SchemaWithAttribute(string code, ScalarDataType type) =>
        new TestSchema(new Dictionary<AttributeCode, AttributeDefinition>
        {
            [AttributeCode.Create(code)] = new()
            {
                Code = AttributeCode.Create(code),
                AttributeType = new ScalarAttributeType(type),
                IsQueryable = true
            }
        });

    [Theory]
    [InlineData("enabled")]
    [InlineData("Enabled")]
    [InlineData("ENABLED")]
    public void client_write_with_colliding_code_is_rejected(string code)
    {
        var schema = SchemaWithAttribute(code, ScalarDataType.Boolean);
        var attributes = new[] { AttributeValue.Load(AttributeCode.Create(code), true) };

        var error = ExtendedAttributeStorage.ValidateIndexable(SchemaId.Client, schema, attributes);

        error.ShouldNotBeNull();
        error.Code.ShouldBe("validation_failed");
        error.PropertyNames.ShouldNotBeNull();
        error.PropertyNames.ShouldContain(p => p.Equals($"ExtendedProperties.{code}", StringComparison.OrdinalIgnoreCase));
        error.Message.ShouldContain("Enabled");
    }

    [Fact]
    public void client_write_with_non_colliding_code_succeeds()
    {
        var schema = SchemaWithAttribute("department", ScalarDataType.String);
        var attributes = new[] { AttributeValue.Load(AttributeCode.Create("department"), "Engineering") };

        ExtendedAttributeStorage.ValidateIndexable(SchemaId.Client, schema, attributes).ShouldBeNull();
    }

    [Fact]
    public void idp_custom_type_write_with_scheme_code_is_rejected()
    {
        var schemaId = SchemaId.BuildIdentityProviderId("custom");
        var schema = SchemaWithAttribute("scheme", ScalarDataType.String);
        var attributes = new[] { AttributeValue.Load(AttributeCode.Create("scheme"), "value") };

        var error = ExtendedAttributeStorage.ValidateIndexable(schemaId, schema, attributes);

        error.ShouldNotBeNull();
        error.Message.ShouldContain("Scheme");
    }

    private sealed class TestSchema(IReadOnlyDictionary<AttributeCode, AttributeDefinition> definitions) : IReadOnlyAttributeSchema
    {
        public IReadOnlyDictionary<AttributeCode, AttributeDefinition> AttributeDefinitions => definitions;
        public IReadOnlyDictionary<AttributeGroupCode, AttributeGroup> Groups { get; } = new Dictionary<AttributeGroupCode, AttributeGroup>();
    }
}
