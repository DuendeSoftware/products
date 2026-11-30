// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.


#nullable enable

using Duende.IdentityServer.Models;

namespace Duende.IdentityServer.Validation;

/// <summary>
/// Carries additional context about the secret being validated, so secret validators can make decisions that
/// depend on who the secret belongs to.
/// </summary>
public sealed class SecretValidationContext
{
    /// <summary>
    /// The client being authenticated, or <see langword="null"/> when the secret belongs to something else
    /// (for example an API resource authenticating at the introspection endpoint).
    /// </summary>
    public Client? Client { get; init; }
}
