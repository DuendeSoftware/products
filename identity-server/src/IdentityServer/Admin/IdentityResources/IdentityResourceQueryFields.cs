// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

namespace Duende.IdentityServer.Admin.IdentityResources;

/// <summary>
/// The names of the built-in identity resource fields a filter expression (<see cref="Models.SearchExpression"/>)
/// can refer to, for example <c>name sw "a"</c>. Names are case-insensitive. Any other name refers to an
/// extended attribute of the identity resource schema, which must be queryable. A schema attribute can't use a
/// built-in field's name: it is rejected when the schema is saved or registered.
/// </summary>
public static class IdentityResourceQueryFields
{
    /// <summary>The resource's unique name.</summary>
    public const string Name = "name";

    /// <summary>Whether the identity resource is enabled.</summary>
    public const string Enabled = "enabled";

    /// <summary>When the identity resource was first saved.</summary>
    public const string Created = "created_at";

    /// <summary>The time of the last successful save of the identity resource, whether or not any value changed.</summary>
    public const string LastUpdated = "last_updated_at";
}
