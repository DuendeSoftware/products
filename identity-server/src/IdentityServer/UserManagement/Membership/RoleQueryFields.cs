// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

namespace Duende.UserManagement.Membership;

/// <summary>
/// The names of the built-in role fields a filter expression (<see cref="Duende.IdentityServer.Models.SearchExpression"/>)
/// can refer to, for example <c>name sw "a"</c>. Names are case-insensitive. Roles have no extended
/// attributes, so no other names can be used besides these and <see cref="Created"/>/<see cref="LastUpdated"/>.
/// </summary>
public static class RoleQueryFields
{
    /// <summary>The role's unique name.</summary>
    public const string Name = "name";

    /// <summary>The role's description.</summary>
    public const string Description = "description";

    /// <summary>When the role was first saved.</summary>
    public const string Created = "created_at";

    /// <summary>The time of the last successful save of the role, whether or not any value changed.</summary>
    public const string LastUpdated = "last_updated_at";
}
