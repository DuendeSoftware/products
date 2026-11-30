// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

namespace Duende.UserManagement.Membership;

/// <summary>
/// Represents a group configuration returned by admin read operations.
/// Immutable read model -- to modify, use <see cref="ToUpdate"/> to obtain a mutable
/// <see cref="UpdateGroup"/> and pass it to <see cref="IGroupAdmin.UpdateAsync"/>.
/// </summary>
public sealed class GroupConfiguration
{
    /// <summary>
    /// The name of the group.
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// An optional description of the group.
    /// </summary>
    public string? Description { get; init; }

    /// <summary>
    /// An optional identifier assigned by an external system, such as the SCIM client that provisions the group.
    /// It is not required to be unique.
    /// </summary>
    public string? ExternalId { get; init; }

    /// <summary>
    /// When the group was first saved. System-maintained; not settable through <see cref="ToUpdate"/> or
    /// <see cref="ToCreate"/>.
    /// </summary>
    public required DateTimeOffset Created { get; init; }

    /// <summary>
    /// The time of the last successful save of the group, whether or not any value changed.
    /// System-maintained; not settable through <see cref="ToUpdate"/> or <see cref="ToCreate"/>.
    /// </summary>
    public required DateTimeOffset LastUpdated { get; init; }

    /// <summary>
    /// Creates a create model from this configuration.
    /// </summary>
    public CreateGroup ToCreate() => new()
    {
        Name = Name,
        Description = Description,
        ExternalId = ExternalId
    };

    /// <summary>
    /// Creates an update model from this configuration.
    /// </summary>
    public UpdateGroup ToUpdate() => new()
    {
        Name = Name,
        Description = Description,
        ExternalId = ExternalId
    };
}
