// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.IdentityServer.DataExtensions;
using Duende.IdentityServer.Internal;

namespace Duende.UserManagement.Profiles.Internal;

#pragma warning disable CS1573 // Parameter 'parameter' has no matching param tag in the XML comment for 'parameter' (but other parameters do)
internal sealed class UserProfile
{
    private readonly Dictionary<AttributeCode, AttributeValue> _attributes;

    private UserProfile(
        UserProfileId id,
        UserSubjectId subjectId,
        IReadOnlyAttributeSchema schema,
        IEnumerable<AttributeValue> attributes,
        bool isActive,
        EntityTimestamps? timestamps)
    {
        Id = id;
        SubjectId = subjectId;
        Schema = schema;
        IsActive = isActive;
        Timestamps = timestamps;
        _attributes = attributes.ToDictionary(a => a.Code, a => a);
    }

    internal UserProfile(
        UserSubjectId subjectId,
        IReadOnlyAttributeSchema schema,
        ValidatedAttributeValueCollection attributes) :
        this(UserProfileId.New(), subjectId, schema, attributes, isActive: true, timestamps: null)
    {
    }

    internal UserProfileId Id { get; }

    internal UserSubjectId SubjectId { get; }

    internal IReadOnlyAttributeSchema Schema { get; }

    /// <summary>
    /// A copy of the user's active state, kept in step with the user record on every write
    /// so it can be filtered and sorted on alongside profile attributes.
    /// </summary>
    internal bool IsActive { get; set; }

    /// <summary>
    /// The profile's <c>created_at</c>/<c>last_updated_at</c> times as read from Storage. Only set on
    /// profiles built from a read (<see cref="Load"/>); a profile built for a write (create or update)
    /// has no times yet, so this is <see langword="null"/> until the write completes and the profile is
    /// re-read.
    /// </summary>
    internal EntityTimestamps? Timestamps { get; }

    internal IReadOnlyDictionary<AttributeCode, AttributeValue> Attributes => _attributes;

    internal void ReplaceAttributes(ValidatedAttributeValueCollection attributes)
    {
        _attributes.Clear();
        foreach (var attribute in attributes)
        {
            _attributes[attribute.Code] = attribute;
        }
    }

    internal static UserProfile Load(
        UserProfileId id,
        UserSubjectId subjectId,
        IReadOnlyAttributeSchema schema,
        IEnumerable<AttributeValue> attributes,
        bool isActive,
        EntityTimestamps timestamps) =>
        new(id, subjectId, schema, attributes, isActive, timestamps);
}
