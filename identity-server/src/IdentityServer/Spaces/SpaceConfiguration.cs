// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.Storage;
using Duende.IdentityServer.DataExtensions;

namespace Duende.Spaces;

/// <summary>
/// Represents the read-only configuration of a space, returned by <see cref="ISpaceAdmin.GetAsync"/>.
/// To modify, use <see cref="ToUpdate"/> to obtain a mutable <see cref="UpdateSpace"/> and pass it to
/// <see cref="ISpaceAdmin.UpdateAsync"/>.
/// </summary>
public sealed class SpaceConfiguration
{
    /// <summary>Gets the display name for this space.</summary>
    /// <remarks>Must not be empty or whitespace and must not exceed 500 characters.</remarks>
    public required string Name { get; init; }

    /// <summary>Gets whether this space is enabled.</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>Gets the match patterns used to route requests to this space.</summary>
    public required IReadOnlyList<SpaceMatchPattern> MatchPatterns
    {
        get => matchPatterns;
        init => matchPatterns = new List<SpaceMatchPattern>(value).AsReadOnly();
    }

    private readonly IReadOnlyList<SpaceMatchPattern> matchPatterns = [];

    /// <summary>Gets the pool identifier assigned to this space. Immutable after creation.</summary>
    public required PoolId PoolId { get; init; }

    /// <summary>Gets whether this space has been logically deleted.</summary>
    public bool IsDeleted { get; init; }

    /// <summary>
    /// Gets the schema-validated extended properties for this space.
    /// Requires a space schema to be registered via <c>ISchemaStore</c>.
    /// </summary>
    public AttributeValueCollection ExtendedProperties { get; init; } = new();

    /// <summary>
    /// When the space was first saved. System-maintained; not settable through <see cref="ToUpdate"/> or
    /// <see cref="ToCreate"/>.
    /// </summary>
    public required DateTimeOffset Created { get; init; }

    /// <summary>
    /// The time of the last successful save of the space, whether or not any value changed.
    /// System-maintained; not settable through <see cref="ToUpdate"/> or <see cref="ToCreate"/>.
    /// </summary>
    public required DateTimeOffset LastUpdated { get; init; }

    /// <summary>
    /// Creates an update model from this configuration.
    /// </summary>
    public UpdateSpace ToUpdate() => new()
    {
        Name = Name,
        Enabled = Enabled,
        MatchPatterns = [.. MatchPatterns],
        ExtendedProperties = CopyExtendedProperties()
    };

    /// <summary>
    /// Creates a create model from this configuration.
    /// </summary>
    public CreateSpace ToCreate() => new()
    {
        Name = Name,
        Enabled = Enabled,
        MatchPatterns = [.. MatchPatterns],
        PoolId = PoolId,
        ExtendedProperties = CopyExtendedProperties()
    };

    /// <summary>
    /// Returns a read-only <see cref="Space"/> view of this configuration.
    /// </summary>
    internal Space ToSpace(SpaceId id) =>
        new()
        {
            Id = id,
            Name = Name,
            Enabled = Enabled,
            MatchPatterns = MatchPatterns,
            PoolId = PoolId,
            ExtendedProperties = [.. ExtendedProperties]
        };

    private AttributeValueCollection CopyExtendedProperties()
    {
        var copy = new AttributeValueCollection();
        foreach (var attribute in ExtendedProperties)
        {
            copy.Set(attribute);
        }

        return copy;
    }
}
