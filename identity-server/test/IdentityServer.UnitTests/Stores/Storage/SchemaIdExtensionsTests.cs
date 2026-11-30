// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using Duende.IdentityServer.Stores.Storage;
using Duende.IdentityServer.DataExtensions;

namespace UnitTests.Stores.Storage;

public class SchemaIdExtensionsTests
{
    [Fact]
    public void oidc_identity_provider_has_expected_value() =>
        SchemaId.OidcIdentityProvider.Value.ShouldBe("idp:oidc");

    [Fact]
    public void saml_identity_provider_has_expected_value() =>
        SchemaId.SamlIdentityProvider.Value.ShouldBe("idp:saml");

    [Fact]
    public void build_identity_provider_id_prefixes_provider_type()
    {
        var schemaId = SchemaId.BuildIdentityProviderId("custom");

        schemaId.Value.ShouldBe("idp:custom");
    }

    [Fact]
    public void build_identity_provider_id_throws_for_null_type()
    {
        var exception = Should.Throw<ArgumentNullException>(() => SchemaId.BuildIdentityProviderId(null!));

        exception.ParamName.ShouldBe("type");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void build_identity_provider_id_throws_for_empty_or_whitespace_type(string type)
    {
        var exception = Should.Throw<ArgumentException>(() => SchemaId.BuildIdentityProviderId(type));

        exception.ParamName.ShouldBe("type");
    }

    [Theory]
    [InlineData("oidc")]
    [InlineData("saml")]
    [InlineData("custom")]
    public void try_get_identity_provider_type_extracts_type_from_idp_schema(string type)
    {
        var schemaId = SchemaId.BuildIdentityProviderId(type);

        var found = SchemaIdExtensions.TryGetIdentityProviderType(schemaId, out var extracted);

        found.ShouldBeTrue();
        extracted.ShouldBe(type);
    }

    [Fact]
    public void try_get_identity_provider_type_returns_false_for_non_idp_schema()
    {
        var found = SchemaIdExtensions.TryGetIdentityProviderType(SchemaId.Client, out var extracted);

        found.ShouldBeFalse();
        extracted.ShouldBe("");
    }

    [Fact]
    public void try_get_identity_provider_type_returns_false_for_idp_prefix_with_empty_type() =>
        SchemaIdExtensions.TryGetIdentityProviderType(SchemaId.Create("idp:"), out _).ShouldBeFalse();
}
