// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.
#nullable enable

using Duende.IdentityServer.Stores.Storage;
using Duende.Spaces;
using Duende.Spaces.Internal.Storage;
using Duende.UserManagement;
using Duende.UserManagement.Profiles;
using Microsoft.Extensions.Logging;

namespace Duende.IdentityServer.DataExtensions.Internal.Storage;

/// <summary>
/// Identifies the entity a stored attribute value read belongs to, for the warning
/// <see cref="AttributeValueReader"/> logs when it skips values. The logged ID is the entity's
/// natural unique key, not its storage ID: it's the identifier an administrator recognizes.
/// </summary>
internal readonly record struct StoredAttributeOwner(string EntityType, string EntityId, SchemaId SchemaId)
{
    internal const string UserProfile = "user_profile";
    internal const string Client = "client";
    internal const string ApiScope = "api_scope";
    internal const string ApiResource = "api_resource";
    internal const string IdentityResource = "identity_resource";
    internal const string IdentityProvider = "identity_provider";
    internal const string SamlServiceProvider = "saml_service_provider";
    internal const string Space = "space";

    internal static StoredAttributeOwner ForUserProfile(UserSubjectId subjectId) =>
        new(UserProfile, subjectId.Value, SchemaId.UserProfile);

    internal static StoredAttributeOwner ForClient(ClientDso.V1 dso) =>
        new(Client, dso.ClientId, SchemaId.Client);

    internal static StoredAttributeOwner ForApiScope(ApiScopeDso.V1 dso) =>
        new(ApiScope, dso.Name, SchemaId.ApiScope);

    internal static StoredAttributeOwner ForApiResource(ApiResourceDso.V1 dso) =>
        new(ApiResource, dso.Name, SchemaId.ApiResource);

    internal static StoredAttributeOwner ForIdentityResource(IdentityResourceDso.V1 dso) =>
        new(IdentityResource, dso.Name, SchemaId.IdentityResource);

    internal static StoredAttributeOwner ForIdentityProvider(IdentityProviderDso.V1 dso) =>
        new(IdentityProvider, dso.Scheme, SchemaId.BuildIdentityProviderId(dso.Type));

    internal static StoredAttributeOwner ForSamlServiceProvider(SamlServiceProviderDso.V1 dso) =>
        new(SamlServiceProvider, dso.EntityId, SchemaId.SamlServiceProvider);

    internal static StoredAttributeOwner ForSpace(SpaceDso.V1 dso) =>
        new(Space, dso.SpaceId.ToString(), SchemaId.Space);
}

/// <summary>
/// Reads stored attribute values through <see cref="EavMapper.ConvertStored"/>, logging one warning per
/// entity read when at least one stored value no longer complies with its schema and is skipped.
/// Registered as a singleton: it holds no per-request state.
/// </summary>
internal sealed class AttributeValueReader(ILogger<AttributeValueReader> logger)
{
    private const int MaxPathsInMessage = 20;

    /// <summary>
    /// Converts <paramref name="dsos"/> strictly under <paramref name="schema"/>, logging one warning
    /// naming <paramref name="owner"/> and listing the skipped paths (never the skipped values) when at
    /// least one stored value no longer complies and was left out.
    /// </summary>
    internal EavMapper.ConvertedAttributes Read(
        IReadOnlyList<AttributeValueDso.V1>? dsos, IReadOnlyAttributeSchema? schema, StoredAttributeOwner owner)
    {
        var result = EavMapper.ConvertStored(dsos, schema);
        if (result.InvalidPaths.Count > 0)
        {
            logger.StoredAttributeValuesSkipped(owner.EntityType, owner.EntityId, owner.SchemaId.Value, FormatPaths(result.InvalidPaths));
        }

        return result;
    }

    /// <summary>
    /// Same as <see cref="Read"/>, but never logs. Used for write-side re-reads, where the values are
    /// about to be re-validated and re-encoded, not reported to an administrator.
    /// </summary>
    internal static EavMapper.ConvertedAttributes ReadSilently(IReadOnlyList<AttributeValueDso.V1>? dsos, IReadOnlyAttributeSchema? schema) =>
        EavMapper.ConvertStored(dsos, schema);

    private static string FormatPaths(IReadOnlyList<string> paths)
    {
        if (paths.Count <= MaxPathsInMessage)
        {
            return $"[{string.Join(", ", paths)}]";
        }

        var shown = string.Join(", ", paths.Take(MaxPathsInMessage));
        return $"[{shown}, and {paths.Count - MaxPathsInMessage} more]";
    }
}
