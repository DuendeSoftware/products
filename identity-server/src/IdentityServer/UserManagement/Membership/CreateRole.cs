// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

namespace Duende.UserManagement.Membership;

/// <summary>
/// Represents a role used to create a new role.
/// </summary>
public sealed class CreateRole
{
    /// <summary>
    /// The name of the role.
    /// </summary>
    public required string Name { get; set; }

    /// <summary>
    /// An optional description of the role.
    /// </summary>
    public string? Description { get; set; }
}
