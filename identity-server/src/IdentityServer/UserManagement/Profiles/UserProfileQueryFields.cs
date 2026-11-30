// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

namespace Duende.UserManagement.Profiles;

/// <summary>
/// The names of the built-in user profile fields a filter expression (<see cref="Duende.IdentityServer.Models.SearchExpression"/>)
/// or a <see cref="Duende.IdentityServer.Models.SortBy{TField}"/> can refer to, for example
/// <c>active eq true</c>. Names are case-insensitive. Any other name refers to an extended attribute of
/// the current user profile schema, which must be queryable (for example <c>userName</c>, when the schema
/// defines it). The system fields <c>created_at</c> and <c>last_updated_at</c> can also be used in a filter
/// expression, and, since <see cref="UserProfileSortField"/> has a typed member for each, as a typed sort
/// too; they work regardless of which profile schema is in effect, unlike a schema attribute such as
/// <c>email</c>.
/// </summary>
public static class UserProfileQueryFields
{
    /// <summary>
    /// The user's active state, copied onto the profile record from the user record
    /// (<see cref="IUserAdmin.TryGetIsActiveAsync"/>). Not a schema attribute: <c>active</c> is reserved and
    /// a schema can't define its own attribute with that code, so this name always resolves to the native
    /// state, the same way SCIM's native <c>active</c> always wins.
    /// </summary>
    public const string Active = "active";

    /// <summary>When the profile was first saved.</summary>
    public const string Created = "created_at";

    /// <summary>The time of the last successful save of the profile, whether or not any value changed.</summary>
    public const string LastUpdated = "last_updated_at";
}
