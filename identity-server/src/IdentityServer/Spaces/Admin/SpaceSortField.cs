// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

namespace Duende.Spaces;

/// <summary>
/// Fields available for sorting space queries.
/// </summary>
public enum SpaceSortField
{
    /// <summary>Sort by space name.</summary>
    Name,

    /// <summary>Sort by enabled status.</summary>
    Enabled,

    /// <summary>Sort by when the space was first saved.</summary>
    Created,

    /// <summary>Sort by the time of the last successful save of the space, whether or not any value changed.</summary>
    LastUpdated
}
