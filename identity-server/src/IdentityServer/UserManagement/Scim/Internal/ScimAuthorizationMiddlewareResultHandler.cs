// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.IdentityServer.Configuration.DependencyInjection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.AspNetCore.Http;
using Microsoft.Net.Http.Headers;

namespace Duende.UserManagement.Scim.Internal;

/// <summary>
/// Decorates the registered <see cref="IAuthorizationMiddlewareResultHandler"/> so that
/// 401 and 403 responses on SCIM data endpoints carry a SCIM error body (RFC 7644 section 3.12).
/// </summary>
internal sealed class ScimAuthorizationMiddlewareResultHandler(
    Decorator<IAuthorizationMiddlewareResultHandler> inner)
    : IAuthorizationMiddlewareResultHandler
{
    internal const string UnauthorizedDetail = "Authentication is required to access this resource.";
    internal const string ForbiddenDetail = "The request is not authorized to perform this operation.";

    private const string InsufficientScopeChallenge = "Bearer error=\"insufficient_scope\"";

    public async Task HandleAsync(
        RequestDelegate next,
        HttpContext context,
        AuthorizationPolicy policy,
        PolicyAuthorizationResult authorizeResult)
    {
        // The inner handler runs first so challenge and forbid behave as they do without this decorator
        await inner.Instance.HandleAsync(next, context, policy, authorizeResult);

        if ((!authorizeResult.Challenged && !authorizeResult.Forbidden)
            || context.GetEndpoint()?.Metadata.GetMetadata<ScimDataEndpointMetadata>() is null
            || context.Response.HasStarted
            || InnerWroteResponse(context.Response))
        {
            return;
        }

        var status = context.Response.StatusCode;
        if (status is not (StatusCodes.Status401Unauthorized or StatusCodes.Status403Forbidden))
        {
            return;
        }

        if (status == StatusCodes.Status403Forbidden
            && !context.Response.Headers.ContainsKey(HeaderNames.WWWAuthenticate)
            && HasScimBearerIdentity(context))
        {
            context.Response.Headers.WWWAuthenticate = InsufficientScopeChallenge;
        }

        var detail = status == StatusCodes.Status401Unauthorized ? UnauthorizedDetail : ForbiddenDetail;
        await ScimResults.Error(status, detail).ExecuteAsync(context);
    }

    // HasStarted stays false when a host buffers the response, so also leave a response
    // alone that the inner handler already gave content.
    private static bool InnerWroteResponse(HttpResponse response) =>
        response.ContentType is not null
        || response.ContentLength is not null
        || response.Body is { CanSeek: true, Length: > 0 };

    private static bool HasScimBearerIdentity(HttpContext context) =>
        context.User.Identities.Any(identity =>
            identity is { IsAuthenticated: true, AuthenticationType: ScimConstants.AuthenticationScheme });
}
