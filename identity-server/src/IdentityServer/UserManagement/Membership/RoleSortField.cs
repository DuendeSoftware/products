// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

namespace Duende.UserManagement.Membership;

/// <summary>
/// Sort field options for role queries.
/// </summary>
public enum RoleSortField
{
    /// <summary>Sort by role name.</summary>
    Name,

    /// <summary>Sort by role description.</summary>
    Description,

    /// <summary>Sort by when the role was first saved.</summary>
    Created,

    /// <summary>Sort by the time of the last successful save of the role, whether or not any value changed.</summary>
    LastUpdated
}
