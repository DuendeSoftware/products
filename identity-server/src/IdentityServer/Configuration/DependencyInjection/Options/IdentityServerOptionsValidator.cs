// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Microsoft.Extensions.Options;

namespace Duende.IdentityServer.Configuration;

/// <summary>
/// Validates <see cref="IdentityServerOptions"/> at startup.
/// </summary>
internal sealed class IdentityServerOptionsValidator : IValidateOptions<IdentityServerOptions>
{
    public ValidateOptionsResult Validate(string? name, IdentityServerOptions options)
    {
        if (options.MaxPrivateKeyJwtLifetime is <= 0)
        {
            return ValidateOptionsResult.Fail(
                "IdentityServerOptions.MaxPrivateKeyJwtLifetime must be greater than 0 seconds, or null for no limit.");
        }

        return ValidateOptionsResult.Success;
    }
}
