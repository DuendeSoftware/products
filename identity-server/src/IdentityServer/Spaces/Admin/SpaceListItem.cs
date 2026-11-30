// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.Storage;

namespace Duende.Spaces;

/// <summary>
/// Summary representation for list/query operations.
/// </summary>
public sealed record SpaceListItem
{
    /// <summary>Storage identifier.</summary>
    public required SpaceId Id { get; init; }

    /// <summary>Display name.</summary>
    public required string Name { get; init; }

    /// <summary>Whether the space is enabled.</summary>
    public bool Enabled { get; init; }

    /// <summary>The pool identifier.</summary>
    public required PoolId PoolId { get; init; }

    /// <summary>Number of configured match patterns.</summary>
    public int MatchPatternCount { get; init; }

    /// <summary>Whether the space is logically deleted.</summary>
    public bool IsDeleted { get; init; }

    /// <summary>When the space was first saved.</summary>
    public required DateTimeOffset Created { get; init; }

    /// <summary>The time of the last successful save of the space, whether or not any value changed.</summary>
    public required DateTimeOffset LastUpdated { get; init; }
}
