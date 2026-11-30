// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

namespace Duende.IdentityServer.Admin.SamlServiceProviders;

/// <summary>
/// The names of the built-in SAML service provider fields a filter expression
/// (<see cref="Models.SearchExpression"/>) can refer to, for example <c>entityId sw "https://"</c>. Names
/// are case-insensitive. Any other name refers to an extended attribute of the SAML service provider
/// schema, which must be queryable. A schema attribute can't use a built-in field's name: it is rejected when
/// the schema is saved or registered.
/// </summary>
public static class SamlServiceProviderQueryFields
{
    /// <summary>The service provider's unique SAML entity ID.</summary>
    public const string EntityId = "entityId";

    /// <summary>The service provider's display name.</summary>
    public const string DisplayName = "displayName";

    /// <summary>Whether the service provider is enabled.</summary>
    public const string Enabled = "enabled";

    /// <summary>When the SAML service provider was first saved.</summary>
    public const string Created = "created_at";

    /// <summary>The time of the last successful save of the SAML service provider, whether or not any value changed.</summary>
    public const string LastUpdated = "last_updated_at";
}
