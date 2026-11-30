// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Duende.UserManagement.Scim.Internal;

internal sealed class ScimPolicyWarningValidator(ILogger<ScimPolicyWarningValidator> logger)
    : IValidateOptions<ScimOAuthOptions>
{
    private int _logged;

    public ValidateOptionsResult Validate(string? name, ScimOAuthOptions options)
    {
        if (name != Options.DefaultName || Interlocked.Exchange(ref _logged, 1) != 0)
        {
            return ValidateOptionsResult.Skip;
        }

        if (ScimPolicyNames.IsReadCustom(options))
        {
            logger.ScimCustomAuthorizationPolicy(LogLevel.Warning, "read", ScimPolicyNames.ResolveRead(options));
        }

        if (ScimPolicyNames.IsWriteCustom(options))
        {
            logger.ScimCustomAuthorizationPolicy(LogLevel.Warning, "write", ScimPolicyNames.ResolveWrite(options));
        }

        return ValidateOptionsResult.Skip;
    }
}
