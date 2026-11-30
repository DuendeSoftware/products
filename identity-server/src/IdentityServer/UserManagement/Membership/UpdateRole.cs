// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

namespace Duende.UserManagement.Membership;

/// <summary>
/// Represents a role used to update an existing role. Updating performs a full replacement: a
/// <see langword="null"/> <see cref="Description"/> clears the stored value.
/// </summary>
public sealed class UpdateRole
{
    /// <summary>
    /// The name of the role.
    /// </summary>
    public required string Name { get; set; }

    /// <summary>
    /// An optional description of the role. A <see langword="null"/> value clears the stored description.
    /// </summary>
    public string? Description { get; set; }
}
