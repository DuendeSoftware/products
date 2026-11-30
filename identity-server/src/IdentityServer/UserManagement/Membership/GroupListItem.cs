// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

namespace Duende.UserManagement.Membership;

/// <summary>
/// List DTO for Group query results.
/// </summary>
public sealed record GroupListItem
{
    /// <summary>
    /// The unique identifier of the group.
    /// </summary>
    public required GroupId Id { get; init; }

    /// <summary>
    /// The name of the group.
    /// </summary>
    public required GroupName Name { get; init; }

    /// <summary>
    /// An optional description of the group.
    /// </summary>
    public GroupDescription? Description { get; init; }

    /// <summary>
    /// An optional identifier assigned by an external system, such as the SCIM client that provisions the group.
    /// It is not required to be unique.
    /// </summary>
    public GroupExternalId? ExternalId { get; init; }

    /// <summary>When the group was first saved.</summary>
    public required DateTimeOffset Created { get; init; }

    /// <summary>The time of the last successful save of the group, whether or not any value changed.</summary>
    public required DateTimeOffset LastUpdated { get; init; }
}
