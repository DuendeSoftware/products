// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.
#nullable enable

namespace Duende.IdentityServer.DataExtensions;

/// <summary>
///     Specifies how string values of a scalar attribute are compared.
/// </summary>
public enum AttributeCasing
{
    /// <summary>
    ///     String values are compared case-insensitively. The default.
    /// </summary>
    Insensitive = 0,

    /// <summary>
    ///     String values are compared case-sensitively. Only valid for <see cref="ScalarDataType.String"/>
    ///     attributes.
    /// </summary>
    Sensitive = 1
}
