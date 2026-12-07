// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.IdentityServer.Stores.Storage;
using Duende.IdentityServer.Stores.Storage.IdentityProviders;
using Duende.IdentityServer.DataExtensions;

namespace Duende.IdentityServer.IntegrationTests.Admin.IdentityProviders;

internal static class TestIdentityProviderAttributes
{
    public static readonly TypedAttributeDefinition<string> TenantId =
        new(AttributeCode.Create("tenant_id"), new ScalarAttributeType(ScalarDataType.String));

    public static readonly TypedAttributeDefinition<IReadOnlyDictionary<string, object>> Detail =
        new(AttributeCode.Create("detail"), new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
        {
            [AttributeCode.Create("age")] = ComplexAttributeProperty.Of(ScalarDataType.Integer)
        }));

    public static readonly TypedAttributeDefinition<IReadOnlyList<object>> Details =
        new(AttributeCode.Create("details"), new ListAttributeType(new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
        {
            [AttributeCode.Create("age")] = ComplexAttributeProperty.Of(ScalarDataType.Integer)
        })));

    public static readonly SchemaConfiguration Schema = new()
    {
        SchemaId = SchemaId.OidcIdentityProvider,
        DisplayName = "OIDC Identity Provider (test)",
        Description = "Test schema for OIDC identity providers with extended attributes.",
        AttributeDefinitions =
        [
            ..DefaultOidcProviderSchema.CreateSchema().AttributeDefinitions,
            TenantId,
            Detail,
            Details
        ]
    };
}
