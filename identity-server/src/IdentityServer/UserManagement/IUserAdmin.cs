// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.UserManagement.Authentication;
using Duende.UserManagement.Membership;
using Duende.UserManagement.Profiles;

namespace Duende.UserManagement;

/// <summary>
/// Provides administrative operations for managing users.
/// </summary>
public interface IUserAdmin
{
    /// <summary>
    /// Attempts to remove the specified user entirely.
    /// </summary>
    /// <param name="subjectId">The subject identifier of the user.</param>
    /// <param name="ct">A cancellation token.</param>
    /// <returns><c>true</c> if the user was removed successfully; otherwise, <c>false</c>.</returns>
    Task<bool> TryRemoveAsync(UserSubjectId subjectId, Ct ct);

    /// <summary>
    /// Sets whether the specified user is active. Users are active unless marked inactive.
    /// The User Management authenticators refuse an inactive user, and the default
    /// User Management profile service uses this state to tell IdentityServer whether the user is active.
    /// </summary>
    /// <param name="subjectId">The subject identifier of the user.</param>
    /// <param name="isActive">Whether the user should be active.</param>
    /// <param name="ct">A cancellation token.</param>
    /// <returns><c>true</c> if the user was found and updated; <c>false</c> if the user does not exist or was changed concurrently.</returns>
    Task<bool> TrySetIsActiveAsync(UserSubjectId subjectId, bool isActive, Ct ct);

    /// <summary>
    /// Gets whether the specified user is active. Users are active unless marked inactive.
    /// </summary>
    /// <param name="subjectId">The subject identifier of the user.</param>
    /// <param name="ct">A cancellation token.</param>
    /// <returns><c>true</c> or <c>false</c> if the user exists; otherwise, <c>null</c>.</returns>
    Task<bool?> TryGetIsActiveAsync(UserSubjectId subjectId, Ct ct);

    /// <summary>
    /// Gets the membership administration service.
    /// </summary>
    IMembershipAdmin Membership { get; }

    /// <summary>
    /// Gets the user profile administration service.
    /// </summary>
    IUserProfileAdmin Profiles { get; }

    /// <summary>
    /// Gets the user authenticators administration service.
    /// </summary>
    IUserAuthenticatorsAdmin Authenticators { get; }
}
