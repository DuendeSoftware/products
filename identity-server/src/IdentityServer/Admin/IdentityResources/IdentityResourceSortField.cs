// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

namespace Duende.IdentityServer.Admin.IdentityResources;

/// <summary>
/// Fields available for sorting identity resource queries.
/// </summary>
public enum IdentityResourceSortField
{
    /// <summary>Sort by name.</summary>
    Name,

    /// <summary>Sort by enabled status.</summary>
    Enabled,

    /// <summary>Sort by when the identity resource was first saved.</summary>
    Created,

    /// <summary>Sort by the time of the last successful save of the identity resource, whether or not any value changed.</summary>
    LastUpdated
}
