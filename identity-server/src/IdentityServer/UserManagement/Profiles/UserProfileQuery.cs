// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

namespace Duende.UserManagement.Profiles;

/// <summary>
/// Typed filter criteria for user profile queries.
/// </summary>
/// <remarks>
/// User profiles store only extended attributes defined by the current profile schema (see
/// <see cref="IUserProfileAdmin.GetSchemaAsync"/>); there is no attribute property every profile has besides
/// its subject ID, which is not a search field, and <see cref="Active"/>, which is a copy of the user's
/// active state (<see cref="IUserAdmin.TryGetIsActiveAsync"/>), not a schema attribute. Filter by a schema
/// attribute, using a
/// <see cref="Duende.IdentityServer.Models.SearchExpression"/> instead.
/// </remarks>
public sealed record UserProfileFilter
{
    /// <summary>
    /// Matches profiles whose copy of the user's active state (<see cref="UserProfileQueryFields.Active"/>)
    /// equals this value. A missing value means active (the profile was written before this field
    /// existed), so <see langword="true"/> also matches a profile with no stored value.
    /// </summary>
    public bool? Active { get; init; }
}

/// <summary>
/// Sort field options for user profile queries.
/// </summary>
public enum UserProfileSortField
{
    /// <summary>Sort by the user's active state (<see cref="UserProfileQueryFields.Active"/>).</summary>
    Active,

    /// <summary>Sort by when the profile was first saved.</summary>
    Created,

    /// <summary>Sort by the time of the last successful save of the profile, whether or not any value changed.</summary>
    LastUpdated
}
