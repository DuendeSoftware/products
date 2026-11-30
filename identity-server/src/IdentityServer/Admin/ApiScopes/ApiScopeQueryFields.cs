// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

namespace Duende.IdentityServer.Admin.ApiScopes;

/// <summary>
/// The names of the built-in API scope fields a filter expression (<see cref="Models.SearchExpression"/>) can
/// refer to, for example <c>name sw "a"</c>. Names are case-insensitive. Any other name refers to an extended
/// attribute of the API scope schema, which must be queryable. A schema attribute can't use a built-in field's
/// name: it is rejected when the schema is saved or registered.
/// </summary>
public static class ApiScopeQueryFields
{
    /// <summary>The scope's unique name.</summary>
    public const string Name = "name";

    /// <summary>Whether the API scope is enabled.</summary>
    public const string Enabled = "enabled";

    /// <summary>When the API scope was first saved.</summary>
    public const string Created = "created_at";

    /// <summary>The time of the last successful save of the API scope, whether or not any value changed.</summary>
    public const string LastUpdated = "last_updated_at";
}
