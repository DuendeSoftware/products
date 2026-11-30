// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

namespace Duende.UserManagement.Membership;

/// <summary>
/// Represents a role configuration returned by admin read operations.
/// Immutable read model -- to modify, use <see cref="ToUpdate"/> to obtain a mutable
/// <see cref="UpdateRole"/> and pass it to <see cref="IRoleAdmin.UpdateAsync"/>.
/// </summary>
public sealed class RoleConfiguration
{
    /// <summary>
    /// The name of the role.
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// An optional description of the role.
    /// </summary>
    public string? Description { get; init; }

    /// <summary>
    /// When the role was first saved. System-maintained; not settable through <see cref="ToUpdate"/> or
    /// <see cref="ToCreate"/>.
    /// </summary>
    public required DateTimeOffset Created { get; init; }

    /// <summary>
    /// The time of the last successful save of the role, whether or not any value changed.
    /// System-maintained; not settable through <see cref="ToUpdate"/> or <see cref="ToCreate"/>.
    /// </summary>
    public required DateTimeOffset LastUpdated { get; init; }

    /// <summary>
    /// Creates a create model from this configuration.
    /// </summary>
    public CreateRole ToCreate() => new()
    {
        Name = Name,
        Description = Description
    };

    /// <summary>
    /// Creates an update model from this configuration.
    /// </summary>
    public UpdateRole ToUpdate() => new()
    {
        Name = Name,
        Description = Description
    };
}
