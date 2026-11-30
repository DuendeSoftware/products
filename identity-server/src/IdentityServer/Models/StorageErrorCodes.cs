// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.


#nullable enable

namespace Duende.IdentityServer.Models;

/// <summary>
/// Machine-readable error codes used by <see cref="StorageError"/>.
/// </summary>
public static class StorageErrorCodes
{
    /// <summary>
    /// Returned when an item already exists.
    /// </summary>
    public const string AlreadyExists = "already_exists";

    /// <summary>
    /// Returned when an item was not found.
    /// </summary>
    public const string NotFound = "not_found";

    /// <summary>
    /// Returned when a unique constraint was violated.
    /// </summary>
    public const string DuplicateValue = "duplicate_value";

    /// <summary>
    /// Returned when a version conflict occurred (optimistic concurrency).
    /// </summary>
    public const string VersionConflict = "version_conflict";

    /// <summary>
    /// Returned when validation failed.
    /// </summary>
    public const string ValidationFailed = "validation_failed";

    /// <summary>
    /// Returned when a required property is missing.
    /// </summary>
    public const string Required = "required";

    /// <summary>
    /// Returned when a property value is invalid.
    /// </summary>
    public const string InvalidValue = "invalid_value";
}
