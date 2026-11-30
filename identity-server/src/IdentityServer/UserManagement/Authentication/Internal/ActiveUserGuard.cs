// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.UserManagement.Internal;
using Duende.UserManagement.Internal.Storage;
using Microsoft.Extensions.Logging;

namespace Duende.UserManagement.Authentication.Internal;

/// <summary>
/// Lets authenticators refuse inactive users. Call it only after the credential has been verified,
/// so that a refusal never reveals whether the account exists.
/// </summary>
#pragma warning disable CA1812 // Avoid uninstantiated internal classes
internal sealed class ActiveUserGuard(UserRepository userRepository)
{
    /// <summary>
    /// Returns <c>true</c> if the user may sign in. A user with no user record at all counts as
    /// inactive, since only an existing record can ever be reactivated. Logs a refusal when the
    /// user is inactive or missing.
    /// </summary>
    internal async Task<bool> IsAllowedAsync(UserSubjectId subjectId, ILogger logger, Ct ct)
    {
        var record = await userRepository.TryReadAsync(subjectId, ct);
        if (record is { User.IsActive: true })
        {
            return true;
        }

        logger.UserRefusedBecauseInactive(LogLevel.Information, subjectId);
        return false;
    }
}
