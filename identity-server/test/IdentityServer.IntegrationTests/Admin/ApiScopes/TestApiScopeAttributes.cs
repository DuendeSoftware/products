// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.IdentityServer.DataExtensions;

namespace Duende.IdentityServer.IntegrationTests.Admin.ApiScopes;

/// <summary>
/// Test-only attribute definitions for API scope extended properties.
/// These are example attributes used exclusively in integration tests.
/// </summary>
internal static class TestApiScopeAttributes
{
    public static readonly TypedAttributeDefinition<string> Owner =
        new(AttributeCode.Create("owner"), new ScalarAttributeType(ScalarDataType.String));

    public static readonly TypedAttributeDefinition<int> Version =
        new(AttributeCode.Create("version"), new ScalarAttributeType(ScalarDataType.Integer));

    public static readonly TypedAttributeDefinition<IReadOnlyDictionary<string, object>> Item =
        new(AttributeCode.Create("item"), new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
        {
            [AttributeCode.Create("count")] = ComplexAttributeProperty.Of(ScalarDataType.Integer),
            [AttributeCode.Create("on")] = ComplexAttributeProperty.Of(ScalarDataType.Date),
            [AttributeCode.Create("at")] = ComplexAttributeProperty.Of(ScalarDataType.DateTime)
        }));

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
        SchemaId = SchemaId.Create("api-scope"),
        DisplayName = "API Scope",
        Description = "Extended attributes for API scopes.",
        AttributeDefinitions = [Owner, Version, Item, Detail, Details]
    };
}
