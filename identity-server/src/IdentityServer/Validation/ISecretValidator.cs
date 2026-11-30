// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.


#nullable enable

using Duende.IdentityServer.Models;

namespace Duende.IdentityServer.Validation;

/// <summary>
/// Service for validating a received secret against a stored secret
/// </summary>
public interface ISecretValidator
{
    /// <summary>
    /// Validates a secret
    /// </summary>
    /// <param name="secrets">The stored secrets.</param>
    /// <param name="parsedSecret">The received secret.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>A validation result</returns>
    Task<SecretValidationResult> ValidateAsync(IEnumerable<Secret> secrets, ParsedSecret parsedSecret, Ct ct);

    /// <summary>
    /// Validates a secret, with additional context about who the secret belongs to.
    /// </summary>
    /// <param name="secrets">The stored secrets.</param>
    /// <param name="parsedSecret">The received secret.</param>
    /// <param name="context">Additional context about the secret being validated.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>A validation result</returns>
    /// <remarks>
    /// Implementations that need the context should override this method. The default implementation ignores
    /// the context and forwards to <see cref="ValidateAsync(IEnumerable{Secret}, ParsedSecret, Ct)"/>.
    /// </remarks>
    Task<SecretValidationResult> ValidateAsync(IEnumerable<Secret> secrets, ParsedSecret parsedSecret, SecretValidationContext context, Ct ct) =>
        ValidateAsync(secrets, parsedSecret, ct);
}
