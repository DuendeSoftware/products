// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

namespace Duende.IdentityServer.Admin.ApiResources;

/// <summary>
/// Fields available for sorting API resource queries.
/// </summary>
public enum ApiResourceSortField
{
    /// <summary>Sort by name.</summary>
    Name,

    /// <summary>Sort by enabled status.</summary>
    Enabled,

    /// <summary>Sort by when the API resource was first saved.</summary>
    Created,

    /// <summary>Sort by the time of the last successful save of the API resource, whether or not any value changed.</summary>
    LastUpdated
}
