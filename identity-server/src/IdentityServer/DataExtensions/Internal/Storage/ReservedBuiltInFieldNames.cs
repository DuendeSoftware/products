// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.
#nullable enable

using System.Diagnostics.CodeAnalysis;
using Duende.IdentityServer.Stores.Storage;
using Duende.IdentityServer.Stores.Storage.ApiResources;
using Duende.IdentityServer.Stores.Storage.ApiScopes;
using Duende.IdentityServer.Stores.Storage.Clients;
using Duende.IdentityServer.Stores.Storage.IdentityProviders;
using Duende.IdentityServer.Stores.Storage.IdentityResources;
using Duende.IdentityServer.Stores.Storage.SamlServiceProviders;
using Duende.Spaces;
using Duende.Spaces.Internal.Storage;
using Duende.UserManagement.Profiles;

namespace Duende.IdentityServer.DataExtensions.Internal.Storage;

/// <summary>
/// The built-in search field names each configuration entity type (and spaces) writes next to its extended
/// attributes, keyed by <see cref="SchemaId"/>. A schema attribute whose top-level code matches one of these
/// names (case-insensitively) can't be indexed: it would collide with the entity's own built-in field.
/// Each entity's own repository is the source of truth for its field paths (its <c>ReservedFieldNames</c>,
/// built from the same <c>Field</c> definitions <c>BuildSearchFields</c> writes), so this type only maps
/// <see cref="SchemaId"/> to that set.
/// </summary>
internal static class ReservedBuiltInFieldNames
{
    // Every AdminQueryModel without a custom builtInResolver (see
    // Duende.IdentityServer.Internal.AdminQueryModel) resolves "created_at"/"last_updated_at" to Storage's
    // system DateTimeFields, so no configuration entity or space can define either name as an ordinary
    // attribute either. Entities with their own resolver (user profiles) list these names explicitly
    // below instead of relying on this shared set.
    private static readonly string[] SystemTimestampFieldNames =
    [
        Duende.Storage.Internal.Querying.SystemFields.CreatedAttributeName,
        Duende.Storage.Internal.Querying.SystemFields.LastUpdatedAttributeName,
    ];

    private static readonly HashSet<string> Client = new(ClientRepository.ReservedFieldNames.Concat(SystemTimestampFieldNames), StringComparer.OrdinalIgnoreCase);

    private static readonly HashSet<string> ApiResource = new(ApiResourceRepository.ReservedFieldNames.Concat(SystemTimestampFieldNames), StringComparer.OrdinalIgnoreCase);

    private static readonly HashSet<string> ApiScope = new(ApiScopeRepository.ReservedFieldNames.Concat(SystemTimestampFieldNames), StringComparer.OrdinalIgnoreCase);

    private static readonly HashSet<string> IdentityResource = new(IdentityResourceRepository.ReservedFieldNames.Concat(SystemTimestampFieldNames), StringComparer.OrdinalIgnoreCase);

    private static readonly HashSet<string> SamlServiceProvider = new(SamlServiceProviderRepository.ReservedFieldNames.Concat(SystemTimestampFieldNames), StringComparer.OrdinalIgnoreCase);

    // Shared by every idp:* schema id, whatever the provider type (oidc, saml, and any custom type
    // registered through AddIdentityProvider<T>).
    private static readonly HashSet<string> IdentityProvider = new(IdentityProviderRepository.ReservedFieldNames.Concat(SystemTimestampFieldNames), StringComparer.OrdinalIgnoreCase);

    private static readonly HashSet<string> Space = new(SpaceRepository.ReservedFieldNames.Concat(SystemTimestampFieldNames), StringComparer.OrdinalIgnoreCase);

    // Duende.IdentityServer.DataExtensions.Internal.Storage.AttributeTypeResolver.ResolveField writes the
    // user's active state under the reserved search field path "$user.active", resolved from the public
    // name "active" (Duende.UserManagement.Profiles.UserProfileQueryFields.Active). A schema attribute
    // named "active" would collide with it. "created_at"/"last_updated_at" are also resolved for profiles
    // specifically (Duende.UserManagement.Profiles.UserProfileQueryFields), by name, to the storage-level
    // system fields (Duende.Storage.Internal.Querying.SystemFields).
    private static readonly HashSet<string> UserProfile = new(StringComparer.OrdinalIgnoreCase)
    {
        UserProfileQueryFields.Active,
        Duende.Storage.Internal.Querying.SystemFields.CreatedAttributeName,
        Duende.Storage.Internal.Querying.SystemFields.LastUpdatedAttributeName,
    };

    /// <summary>
    /// The reserved built-in field names for <paramref name="schemaId"/>, or <see langword="null"/> when
    /// <paramref name="schemaId"/> isn't one of the schemas with built-in fields.
    /// </summary>
    internal static HashSet<string>? ForSchema(SchemaId schemaId)
    {
        if (schemaId == SchemaId.Client)
        {
            return Client;
        }

        if (schemaId == SchemaId.ApiResource)
        {
            return ApiResource;
        }

        if (schemaId == SchemaId.ApiScope)
        {
            return ApiScope;
        }

        if (schemaId == SchemaId.IdentityResource)
        {
            return IdentityResource;
        }

        if (schemaId == SchemaId.SamlServiceProvider)
        {
            return SamlServiceProvider;
        }

        if (schemaId == SchemaId.Space)
        {
            return Space;
        }

        if (schemaId == SchemaId.UserProfile)
        {
            return UserProfile;
        }

        if (Duende.IdentityServer.Stores.Storage.SchemaIdExtensions.TryGetIdentityProviderType(schemaId, out _))
        {
            return IdentityProvider;
        }

        return null;
    }

    /// <summary>
    /// Returns the built-in field name <paramref name="code"/> collides with, when it does; otherwise
    /// <see langword="null"/>.
    /// </summary>
    internal static string? Reserved(SchemaId schemaId, AttributeCode code)
    {
        var names = ForSchema(schemaId);
        if (names is null)
        {
            return null;
        }

        return names.TryGetValue(code.Value, out var builtIn) ? builtIn : null;
    }

    /// <summary>
    /// Finds the first attribute in <paramref name="attributes"/> whose code collides with one of
    /// <paramref name="schemaId"/>'s built-in field names. Used by every write path of every entity type
    /// that stores extended attributes (configuration entities, spaces, user profiles), so a schema stored
    /// before a name became reserved can't be used to write a value under that name.
    /// </summary>
    internal static bool TryFindReserved(
        SchemaId schemaId,
        IEnumerable<AttributeValue> attributes,
        [NotNullWhen(true)] out AttributeCode? code,
        [NotNullWhen(true)] out string? builtIn)
    {
        foreach (var attribute in attributes)
        {
            if (Reserved(schemaId, attribute.Code) is { } reserved)
            {
                code = attribute.Code;
                builtIn = reserved;
                return true;
            }
        }

        code = null;
        builtIn = null;
        return false;
    }
}
