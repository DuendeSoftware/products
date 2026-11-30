// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

namespace Duende.IdentityServer.Admin.Clients;

/// <summary>
/// The names of the built-in client fields a filter expression (<see cref="Models.SearchExpression"/>) can
/// refer to, for example <c>clientName sw "a"</c>. Names are case-insensitive. Any other name refers to an
/// extended attribute. A schema attribute can't use a built-in field's name: it is rejected when the schema is
/// saved or registered.
/// </summary>
public static class ClientQueryFields
{
    /// <summary>The OAuth <c>client_id</c>.</summary>
    public const string ClientId = "clientId";

    /// <summary>The client's display name.</summary>
    public const string ClientName = "clientName";

    /// <summary>Whether the client is enabled.</summary>
    public const string Enabled = "enabled";

    /// <summary>The allowed grant types (multi-valued: <c>eq</c> matches any of them).</summary>
    public const string GrantType = "grantType";

    /// <summary>The allowed CORS origins (multi-valued: <c>eq</c> matches any of them).</summary>
    public const string AllowedCorsOrigin = "allowedCorsOrigin";

    /// <summary>When the client was first saved.</summary>
    public const string Created = "created_at";

    /// <summary>The time of the last successful save of the client, whether or not any value changed.</summary>
    public const string LastUpdated = "last_updated_at";
}
