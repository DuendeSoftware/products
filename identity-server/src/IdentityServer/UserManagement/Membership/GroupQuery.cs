// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

namespace Duende.UserManagement.Membership;

/// <summary>
/// Filter criteria for group queries.
/// </summary>
public sealed record GroupFilter
{
    /// <summary>
    /// Filter by group name (contains match).
    /// </summary>
    public string? Name { get; init; }

    /// <summary>
    /// Filter by group description (contains match).
    /// </summary>
    public string? Description { get; init; }
}

/// <summary>
/// Sort field options for group queries.
/// </summary>
public enum GroupSortField
{
    /// <summary>Sort by group name.</summary>
    Name,

    /// <summary>Sort by group description.</summary>
    Description,

    /// <summary>Sort by when the group was first saved.</summary>
    Created,

    /// <summary>Sort by the time of the last successful save of the group, whether or not any value changed.</summary>
    LastUpdated
}
