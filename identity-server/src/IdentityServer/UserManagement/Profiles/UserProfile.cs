// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.IdentityServer.DataExtensions;
using Duende.IdentityServer.Internal;

namespace Duende.UserManagement.Profiles;

/// <summary>
/// Represents a user profile containing the subject identifier and a collection of attribute values.
/// </summary>
public sealed record UserProfile
{
    internal UserProfile(Internal.UserProfile profile)
    {
        if (profile.Timestamps is not { } timestamps)
        {
            throw new InvalidOperationException(
                "A public UserProfile can only be built from a profile read from storage, which always has timestamps.");
        }

        SubjectId = profile.SubjectId;
        Schema = profile.Schema;
        Attributes = profile.Attributes;
        Created = timestamps.Created;
        LastUpdated = timestamps.LastUpdated;
    }

    /// <summary>
    /// Builds a public profile from an internal one whose own <see cref="Internal.UserProfile.Timestamps"/>
    /// isn't necessarily set (for example a profile just built for a write), using explicit times instead.
    /// Used by write paths that already know the times without a further storage read.
    /// </summary>
    internal UserProfile(Internal.UserProfile profile, DateTimeOffset created, DateTimeOffset lastUpdated)
    {
        SubjectId = profile.SubjectId;
        Schema = profile.Schema;
        Attributes = profile.Attributes;
        Created = created;
        LastUpdated = lastUpdated;
    }

    internal UserProfile(Internal.UserProfile profile, EntityTimestamps timestamps)
        : this(profile, timestamps.Created, timestamps.LastUpdated)
    {
    }

    /// <summary>
    /// Gets the subject identifier that uniquely identifies the user.
    /// </summary>
    public UserSubjectId SubjectId { get; }

    /// <summary>
    /// Gets the schema used to interpret and validate the profile's attributes.
    /// </summary>
    /// <remarks>
    /// The schema is a snapshot and is not refreshed automatically when schema definitions change.
    /// </remarks>
    public IReadOnlyAttributeSchema Schema { get; }

    /// <summary>
    /// Gets the full set of attribute values stored on this profile, keyed by attribute code.
    /// </summary>
    public IReadOnlyDictionary<AttributeCode, AttributeValue> Attributes { get; }

    /// <summary>
    /// When the profile was first saved.
    /// </summary>
    public DateTimeOffset Created { get; }

    /// <summary>
    /// The time of the last successful save of the profile, whether or not any value changed.
    /// </summary>
    public DateTimeOffset LastUpdated { get; }

    /// <summary>
    /// Creates a new mutable attribute value collection, validated against the profile's <see cref="Schema"/>,
    /// independent of this profile, suitable for passing to <c>TryUpdateAsync</c> after making edits.
    /// </summary>
    /// <returns>A new <see cref="AttributeValueCollection"/> initialized from this profile's attributes.</returns>
    public AttributeValueCollection ToUpdate() => new(Schema, Attributes.Values);
}
