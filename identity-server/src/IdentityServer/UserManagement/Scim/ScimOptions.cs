// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

namespace Duende.UserManagement.Scim;

/// <summary>Options for configuring SCIM capabilities.</summary>
public sealed class ScimOptions
{
    /// <summary>
    /// Whether SCIM discovery advertises the changePassword capability: <c>changePassword.supported</c>
    /// in <c>/ServiceProviderConfig</c>, and the <c>password</c> attribute in the User schema.
    /// It doesn't block password writes: while user authentication is enabled, a client with the
    /// <c>scim</c> scope can set and remove passwords whatever this value is.
    /// When <c>null</c> (default), auto-detected from DI by checking
    /// whether <c>IPasswordAuthenticator</c> is registered.
    /// </summary>
    public bool? ChangePassword { get; set; }

    /// <summary>
    /// Maximum number of resources returned in a single list response.
    /// Defaults to 200.
    /// </summary>
    public int MaxResults { get; set; } = 200;

    /// <summary>
    /// How long a SCIM cursor remains valid.
    /// Defaults to one hour. Fractional seconds are rounded up to whole seconds.
    /// Must be positive and at most <see cref="int.MaxValue"/> seconds; validated at startup.
    /// </summary>
    public TimeSpan CursorTimeout { get; set; } = TimeSpan.FromHours(1);

    /// <summary>
    /// Maximum number of group members included in a single group response.
    /// When a group has more members than this limit, the members array is truncated
    /// and a warning is logged. Callers can use <c>excludedAttributes=members</c> to
    /// skip member loading entirely for large groups.
    /// Defaults to 100.
    /// </summary>
    public int MaxGroupMembersInResponse { get; set; } = 100;

    /// <summary>
    /// Maximum number of operations allowed in a single bulk request.
    /// If exceeded, the service provider returns HTTP 413.
    /// Defaults to 100.
    /// </summary>
    public int MaxBulkOperations { get; set; } = 100;

    /// <summary>
    /// Maximum payload size (in bytes) allowed for a single bulk request.
    /// The limit applies to the request body bytes whether or not a
    /// <c>Content-Length</c> header is present. If exceeded, the service provider
    /// returns HTTP 413.
    /// Defaults to 1,048,576 (1 MB).
    /// </summary>
    public int MaxBulkPayloadSize { get; set; } = 1_048_576;
}
