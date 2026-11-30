// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.IdentityServer.Models;
using Duende.UserManagement.Membership;

namespace Duende.UserManagement.Scim.Internal.Endpoints.Groups;

/// <summary>
/// Shared sort-field mapping for SCIM Group list and search endpoints.
/// </summary>
internal static class ScimGroupSortHelper
{
    /// <summary>
    /// Maps a SCIM <c>sortBy</c> attribute name to a <see cref="GroupSortField"/>.
    /// Returns <c>false</c> when <paramref name="sortBy"/> names an attribute groups can't be sorted on.
    /// </summary>
    internal static bool TryMapSortBy(
        string? sortBy,
        StorageSortDirection direction,
        out SortBy.SortByField<GroupSortField>? sort)
    {
        sort = null;
        if (string.IsNullOrWhiteSpace(sortBy))
        {
            return true;
        }

        if (!string.Equals(
                ScimAttributeName.RemoveSchemaUrn(sortBy, ScimConstants.GroupSchemaUrn),
                ScimConstants.Attributes.DisplayName,
                StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var modelDirection = direction == StorageSortDirection.Descending
            ? SortDirection.Descending
            : SortDirection.Ascending;
        sort = SortBy.Field(GroupSortField.Name, modelDirection);
        return true;
    }

    internal static string UnsupportedSortByDetail(string? sortBy) =>
        $"sortBy attribute '{sortBy}' is not supported. Groups can be sorted by '{ScimConstants.Attributes.DisplayName}' only.";
}
