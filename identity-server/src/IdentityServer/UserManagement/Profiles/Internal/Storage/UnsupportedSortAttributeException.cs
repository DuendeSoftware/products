// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using Duende.IdentityServer.Models;

namespace Duende.UserManagement.Profiles.Internal.Storage;

/// <summary>
/// Thrown when a sort attribute cannot be resolved. It deliberately does not derive from
/// <see cref="NotSupportedException"/>, which callers map to a filter error.
/// </summary>
#pragma warning disable CA1032, CA1064 // Internal exception, only ever created by UserProfileReader with a sort attribute and its cause
internal sealed class UnsupportedSortAttributeException(string sortBy, InvalidQueryException inner)
    : Exception($"sortBy attribute '{sortBy}' is not supported: {inner.Message}", inner);
#pragma warning restore CA1032, CA1064
