// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Logging;

namespace Duende.UserManagement.Scim.Internal;

/// <summary>
/// Authorization handler that validates the authenticated user has one of the required SCIM scopes.
/// Handles both individual scope claims (array format) and space-delimited scope claims (single string).
/// </summary>
internal sealed class ScimScopeAuthorizationHandler(ILogger<ScimScopeAuthorizationHandler> logger)
    : AuthorizationHandler<ScimScopeRequirement>
{
    protected override Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        ScimScopeRequirement requirement)
    {
        var scopeClaims = context.User.FindAll("scope");

        var userScopes = new HashSet<string>(StringComparer.Ordinal);

        foreach (var claim in scopeClaims)
        {
            // Handle space-delimited format (single claim with multiple scopes)
            if (claim.Value.Contains(' ', StringComparison.Ordinal))
            {
                foreach (var scope in claim.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                {
                    _ = userScopes.Add(scope);
                }
            }
            else
            {
                // Handle individual claim format (one claim per scope)
                _ = userScopes.Add(claim.Value);
            }
        }

        foreach (var requiredScope in requirement.RequiredScopes)
        {
            if (userScopes.Contains(requiredScope))
            {
                context.Succeed(requirement);
                return Task.CompletedTask;
            }
        }

        // An unauthenticated request fails on authentication; a scope message would point at the wrong cause.
        if (context.User.Identity?.IsAuthenticated == true && logger.IsEnabled(LogLevel.Debug))
        {
            logger.ScimScopeAuthorizationFailed(
                LogLevel.Debug,
                string.Join(" or ", requirement.RequiredScopes),
                string.Join(", ", userScopes
                    .OrderBy(scope => scope, StringComparer.Ordinal)
                    .Select(scope => scope.Length == 0 ? "(empty)" : scope)));
        }

        return Task.CompletedTask;
    }
}
