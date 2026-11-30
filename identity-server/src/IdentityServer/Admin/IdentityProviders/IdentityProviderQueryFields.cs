// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

namespace Duende.IdentityServer.Admin.IdentityProviders;

/// <summary>
/// The names of the built-in identity provider fields a filter expression
/// (<see cref="Models.SearchExpression"/>) can refer to, for example <c>displayName sw "Acme"</c>. Names
/// are case-insensitive. Any other name refers to an extended attribute of the identity provider's schema,
/// which must be queryable; because the schema depends on the provider's <see cref="IdentityProviderFilter.Type"/>,
/// extended attributes can only be used through the <c>IIdentityProviderAdmin.QueryAsync(SchemaId, QueryRequest, Ct)</c>
/// overload that states the schema. A schema attribute can't use a built-in field's name (<c>scheme</c>,
/// <c>displayName</c>, <c>enabled</c>, <c>type</c>), whatever the provider type: it is rejected when the schema
/// is saved or registered.
/// </summary>
public static class IdentityProviderQueryFields
{
    /// <summary>The provider's unique authentication scheme name.</summary>
    public const string Scheme = "scheme";

    /// <summary>The provider's display name.</summary>
    public const string DisplayName = "displayName";

    /// <summary>Whether the provider is enabled.</summary>
    public const string Enabled = "enabled";

    /// <summary>The provider's type, e.g. <c>oidc</c> or <c>saml</c>.</summary>
    public const string Type = "type";

    /// <summary>When the provider was first saved.</summary>
    public const string Created = "created_at";

    /// <summary>The time of the last successful save of the provider, whether or not any value changed.</summary>
    public const string LastUpdated = "last_updated_at";
}
