// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

namespace Duende.UserManagement.Membership;

/// <summary>
/// Represents a group used to update an existing group. Updating performs a full replacement: a
/// <see langword="null"/> <see cref="Description"/> or <see cref="ExternalId"/> clears the stored value.
/// </summary>
public sealed class UpdateGroup
{
    /// <summary>
    /// The name of the group.
    /// </summary>
    public required string Name { get; set; }

    /// <summary>
    /// An optional description of the group. A <see langword="null"/> value clears the stored description.
    /// </summary>
    public string? Description { get; set; }

    /// <summary>
    /// An optional identifier assigned by an external system, such as the SCIM client that provisions the group.
    /// It is not required to be unique. A <see langword="null"/> value clears the stored external ID.
    /// </summary>
    public string? ExternalId { get; set; }
}
