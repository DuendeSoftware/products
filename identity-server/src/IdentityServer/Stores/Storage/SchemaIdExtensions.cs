// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using Duende.IdentityServer.DataExtensions;

namespace Duende.IdentityServer.Stores.Storage;

/// <summary>
///     Provides well-known <see cref="SchemaId"/> constants for built-in IdentityServer
///     configuration stores.
/// </summary>
public static class SchemaIdExtensions
{
    internal const string IdentityProviderPrefix = "idp:";

    private static readonly SchemaId ClientSchemaId = SchemaId.Create("client");
    private static readonly SchemaId ApiResourceSchemaId = SchemaId.Create("api-resource");
    private static readonly SchemaId ApiScopeSchemaId = SchemaId.Create("api-scope");
    private static readonly SchemaId IdentityResourceSchemaId = SchemaId.Create("identity-resource");
    private static readonly SchemaId SamlServiceProviderSchemaId = SchemaId.Create("saml-service-provider");
    private static readonly SchemaId OidcIdentityProviderSchemaId = SchemaId.Create("idp:oidc");
    private static readonly SchemaId SamlIdentityProviderSchemaId = SchemaId.Create("idp:saml");

    extension(SchemaId)
    {
        /// <summary>The well-known schema ID for client extended properties.</summary>
        public static SchemaId Client => ClientSchemaId;

        /// <summary>The well-known schema ID for API resource extended properties.</summary>
        public static SchemaId ApiResource => ApiResourceSchemaId;

        /// <summary>The well-known schema ID for API scope extended properties.</summary>
        public static SchemaId ApiScope => ApiScopeSchemaId;

        /// <summary>The well-known schema ID for identity resource extended properties.</summary>
        public static SchemaId IdentityResource => IdentityResourceSchemaId;

        /// <summary>The well-known schema ID for SAML service provider extended properties.</summary>
        public static SchemaId SamlServiceProvider => SamlServiceProviderSchemaId;

        /// <summary>The well-known schema ID for OIDC identity provider extended properties.</summary>
        public static SchemaId OidcIdentityProvider => OidcIdentityProviderSchemaId;

        /// <summary>The well-known schema ID for SAML identity provider extended properties.</summary>
        public static SchemaId SamlIdentityProvider => SamlIdentityProviderSchemaId;

        /// <summary>
        /// Builds a per-type schema ID for identity provider extended properties.
        /// The schema ID is derived from the provider's <c>Type</c> field (for example, <c>"oidc"</c> produces <c>"idp:oidc"</c>).
        /// </summary>
        public static SchemaId BuildIdentityProviderId(string type)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(type);
            return SchemaId.Create($"{IdentityProviderPrefix}{type}");
        }
    }

    /// <summary>
    /// Extracts the provider type from an identity provider <see cref="SchemaId"/> (one built by
    /// <c>SchemaId.BuildIdentityProviderId</c>, e.g. <c>"idp:oidc"</c>).
    /// </summary>
    /// <param name="schemaId">The schema ID to parse.</param>
    /// <param name="type">When this method returns <see langword="true"/>, the provider type extracted from <paramref name="schemaId"/>.</param>
    /// <returns><see langword="true"/> if <paramref name="schemaId"/> is an identity provider schema with a non-empty type; otherwise, <see langword="false"/>.</returns>
    internal static bool TryGetIdentityProviderType(SchemaId schemaId, out string type)
    {
        var value = schemaId.Value;
        if (value.StartsWith(IdentityProviderPrefix, StringComparison.OrdinalIgnoreCase))
        {
            var candidate = value[IdentityProviderPrefix.Length..];
            if (!string.IsNullOrEmpty(candidate))
            {
                type = candidate;
                return true;
            }
        }

        type = "";
        return false;
    }
}
