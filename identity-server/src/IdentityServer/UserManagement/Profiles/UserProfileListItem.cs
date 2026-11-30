// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

namespace Duende.UserManagement.Profiles;

/// <summary>
/// Represents a user profile in a list query result, containing the subject ID and all schema attribute values.
/// </summary>
public sealed record UserProfileListItem
{
    internal UserProfileListItem(UserSubjectId subjectId, IReadOnlyDictionary<string, object> attributes, bool isActive, DateTimeOffset created, DateTimeOffset lastUpdated)
    {
        SubjectId = subjectId;
        Attributes = attributes;
        IsActive = isActive;
        Created = created;
        LastUpdated = lastUpdated;
    }

    /// <summary>
    /// The unique subject identifier of the user.
    /// </summary>
    public UserSubjectId SubjectId { get; }

    /// <summary>
    /// The schema attribute values, keyed by attribute name.
    /// </summary>
    public IReadOnlyDictionary<string, object> Attributes { get; }

    /// <summary>
    /// Whether the user is active. An inactive user cannot sign in and is not issued new tokens.
    /// </summary>
    public bool IsActive { get; }

    /// <summary>
    /// When the profile was first saved.
    /// </summary>
    public DateTimeOffset Created { get; }

    /// <summary>
    /// The time of the last successful save of the profile, whether or not any value changed.
    /// </summary>
    public DateTimeOffset LastUpdated { get; }
}
