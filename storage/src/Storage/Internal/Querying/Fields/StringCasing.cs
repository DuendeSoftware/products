// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

namespace Duende.Storage.Internal.Querying.Fields;

/// <summary>
/// The casing a string search field's values (and field path identity) are compared with.
/// </summary>
/// <remarks>
/// This type is for usage by Duende Software products, is not supported for end user consumption, and not subject to semantic versioning rules.
/// </remarks>
public enum StringCasing
{
    /// <summary>
    /// Values are folded to uppercase before comparison or storage (the historical, default behavior).
    /// </summary>
    Insensitive = 0,

    /// <summary>
    /// Values are compared and stored as-is, without folding casing.
    /// </summary>
    Sensitive = 1,
}
