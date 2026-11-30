// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

namespace Duende.UserManagement.Membership;

/// <summary>
/// The names of the built-in group fields a filter expression (<see cref="Duende.IdentityServer.Models.SearchExpression"/>)
/// can refer to, for example <c>displayName sw "a"</c>. Names are case-insensitive. Groups have no extended
/// attributes, so no other name can be used (besides the system fields <c>created_at</c> and
/// <c>last_updated_at</c>).
/// </summary>
public static class GroupQueryFields
{
    /// <summary>The group's unique name.</summary>
    public const string DisplayName = "displayName";

    /// <summary>The group's external identifier.</summary>
    public const string ExternalId = "externalId";

    /// <summary>When the group was first saved.</summary>
    public const string Created = "created_at";

    /// <summary>The time of the last successful save of the group, whether or not any value changed.</summary>
    public const string LastUpdated = "last_updated_at";
}
