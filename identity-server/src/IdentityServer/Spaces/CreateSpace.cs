// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.Storage;
using Duende.IdentityServer.DataExtensions;

namespace Duende.Spaces;

/// <summary>
/// Represents the configuration needed to create a new space.
/// </summary>
public sealed class CreateSpace
{
    /// <summary>Gets or sets the display name for the space.</summary>
    /// <remarks>Must not be empty or whitespace and must not exceed 500 characters.</remarks>
    public required string Name { get; set; }

    /// <summary>Gets or sets whether this space is enabled.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Gets or sets the match patterns used to route requests to this space.</summary>
    public required List<SpaceMatchPattern> MatchPatterns { get; set; }

    /// <summary>
    /// Gets or sets the optional pool ID to assign to the space. When <c>null</c>, the pool ID is
    /// auto-assigned. When specified, the value must be greater than zero and not already in use.
    /// </summary>
    public PoolId? PoolId { get; set; }

    /// <summary>
    /// Gets or sets the schema-validated extended properties for this space.
    /// Requires a space schema to be registered via <c>ISchemaStore</c>.
    /// </summary>
    public AttributeValueCollection ExtendedProperties { get; set; } = new();
}
