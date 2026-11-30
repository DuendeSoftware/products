// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

namespace Duende.UserManagement.Membership;

/// <summary>
/// Represents a group used to create a new group.
/// </summary>
public sealed class CreateGroup
{
    /// <summary>
    /// The name of the group.
    /// </summary>
    public required string Name { get; set; }

    /// <summary>
    /// An optional description of the group.
    /// </summary>
    public string? Description { get; set; }

    /// <summary>
    /// An optional identifier assigned by an external system, such as the SCIM client that provisions the group.
    /// It is not required to be unique.
    /// </summary>
    public string? ExternalId { get; set; }
}
