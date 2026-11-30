// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

namespace Duende.Spaces;

/// <summary>
/// The names of the built-in space fields a filter expression (<see cref="Duende.IdentityServer.Models.SearchExpression"/>) can
/// refer to, for example <c>name sw "a"</c>. Names are case-insensitive. Any other name refers to an
/// extended attribute of the space schema, which must be queryable. A schema attribute can't use a built-in
/// field's name: it is rejected when the schema is saved or registered.
/// </summary>
public static class SpaceQueryFields
{
    /// <summary>The space's name.</summary>
    public const string Name = "name";

    /// <summary>Whether the space is enabled.</summary>
    public const string Enabled = "enabled";

    /// <summary>Whether the space is logically deleted.</summary>
    public const string IsDeleted = "isDeleted";

    /// <summary>When the space was first saved.</summary>
    public const string Created = "created_at";

    /// <summary>The time of the last successful save of the space, whether or not any value changed.</summary>
    public const string LastUpdated = "last_updated_at";
}
