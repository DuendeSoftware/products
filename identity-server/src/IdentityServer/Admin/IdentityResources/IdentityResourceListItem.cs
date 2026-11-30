// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

namespace Duende.IdentityServer.Admin.IdentityResources;

/// <summary>
/// Summary representation of an identity resource for list/query operations.
/// </summary>
public sealed record IdentityResourceListItem
{
    /// <summary>Storage identifier.</summary>
    public required IdentityResourceId Id { get; init; }

    /// <summary>The unique name of the identity resource.</summary>
    public required string Name { get; init; }

    /// <summary>Display name.</summary>
    public string? DisplayName { get; init; }

    /// <summary>Whether the identity resource is enabled.</summary>
    public bool Enabled { get; init; }

    /// <summary>Description.</summary>
    public string? Description { get; init; }

    /// <summary>When the identity resource was first saved.</summary>
    public required DateTimeOffset Created { get; init; }

    /// <summary>The time of the last successful save of the identity resource, whether or not any value changed.</summary>
    public required DateTimeOffset LastUpdated { get; init; }
}
