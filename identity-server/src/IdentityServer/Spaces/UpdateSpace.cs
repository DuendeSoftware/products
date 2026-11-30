// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.IdentityServer.DataExtensions;

namespace Duende.Spaces;

/// <summary>
/// Represents the configuration used to update an existing space.
/// </summary>
/// <remarks>
/// <see cref="SpaceConfiguration.PoolId"/> is immutable after creation and cannot be changed via
/// update. Deletion state is managed exclusively through <see cref="ISpaceAdmin.DeleteAsync"/>,
/// <see cref="ISpaceAdmin.UndeleteAsync"/> and <see cref="ISpaceAdmin.PurgeAsync"/>.
/// </remarks>
public sealed class UpdateSpace
{
    /// <summary>Gets or sets the display name for this space.</summary>
    /// <remarks>Must not be empty or whitespace and must not exceed 500 characters.</remarks>
    public required string Name { get; set; }

    /// <summary>Gets or sets whether this space is enabled.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Gets or sets the match patterns used to route requests to this space.</summary>
    public required List<SpaceMatchPattern> MatchPatterns { get; set; }

    /// <summary>
    /// Gets or sets the schema-validated extended properties for this space.
    /// Requires a space schema to be registered via <c>ISchemaStore</c>.
    /// </summary>
    public AttributeValueCollection ExtendedProperties { get; set; } = new();
}
