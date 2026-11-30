// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.IdentityServer.Models;
using Duende.Storage.Internal;
using Duende.Storage.Internal.Querying;
using Duende.Storage.Internal.Querying.Fields;

namespace Duende.UserManagement.Membership.Internal.Storage;

/// <summary>
/// Resolves query attribute paths to storage Field types for Group entities.
/// Maps well-known group attribute names (e.g., "displayName") to the same
/// <see cref="GroupRepository.SearchFieldDefinitions"/> field objects <see cref="GroupRepository"/> writes with,
/// so a field's path and <see cref="StringCasing"/> can never diverge between writing and querying.
/// </summary>
internal sealed class GroupAttributeTypeResolver : IQueryAttributeTypeResolver
{
    private static readonly Dictionary<string, Field> Fields = new(StringComparer.OrdinalIgnoreCase)
    {
        ["displayName"] = GroupRepository.SearchFieldDefinitions.Name,
        ["externalId"] = GroupRepository.SearchFieldDefinitions.ExternalId,
    };

    /// <inheritdoc />
    public Field ResolveField(string attributePath)
    {
        // Handle system timestamp fields available on all entity types
        if (string.Equals(attributePath, SystemFields.CreatedAttributeName, StringComparison.OrdinalIgnoreCase))
        {
            return SystemFields.CreatedAtField;
        }

        if (string.Equals(attributePath, SystemFields.LastUpdatedAttributeName, StringComparison.OrdinalIgnoreCase))
        {
            return SystemFields.LastUpdatedAtField;
        }

        if (Fields.TryGetValue(attributePath, out var field))
        {
            return field;
        }

        var supported = Fields.Keys.Concat([SystemFields.CreatedAttributeName, SystemFields.LastUpdatedAttributeName]);
        throw new InvalidQueryException(InvalidQueryReason.UnknownAttribute, attributePath,
            $"Unknown group attribute: {attributePath}. Supported attributes: {string.Join(", ", supported)}");
    }
}
