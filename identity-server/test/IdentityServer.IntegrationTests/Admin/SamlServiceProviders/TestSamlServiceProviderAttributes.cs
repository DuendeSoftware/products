// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.IdentityServer.DataExtensions;

namespace Duende.IdentityServer.IntegrationTests.Admin.SamlServiceProviders;

/// <summary>
/// Test-only attribute definitions for SAML service provider extended properties.
/// </summary>
internal static class TestSamlServiceProviderAttributes
{
    public static readonly TypedAttributeDefinition<string> Environment =
        new(AttributeCode.Create("environment"), new ScalarAttributeType(ScalarDataType.String));

    public static readonly TypedAttributeDefinition<int> Priority =
        new(AttributeCode.Create("priority"), new ScalarAttributeType(ScalarDataType.Integer));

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
        SchemaId = SchemaId.Create("saml-service-provider"),
        DisplayName = "SAML Service Provider",
        Description = "Extended attributes for SAML service providers.",
        AttributeDefinitions = [Environment, Priority, Detail, Details]
    };
}
