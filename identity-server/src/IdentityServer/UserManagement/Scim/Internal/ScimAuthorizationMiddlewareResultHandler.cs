// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.IdentityServer.Configuration.DependencyInjection;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Net.Http.Headers;

namespace Duende.UserManagement.Scim.Internal;

/// <summary>
/// Decorates the registered <see cref="IAuthorizationMiddlewareResultHandler"/> so that
/// 401 and 403 responses on SCIM data endpoints carry a SCIM error body (RFC 7644 section 3.12).
/// </summary>
internal sealed class ScimAuthorizationMiddlewareResultHandler(
    Decorator<IAuthorizationMiddlewareResultHandler> inner,
    IAuthenticationSchemeProvider schemes)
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
            && UsesBearerScheme(context.Request)
            && await ForbidUsedJwtBearerAsync(context, policy))
        {
            context.Response.Headers.WWWAuthenticate = InsufficientScopeChallenge;
        }

        var detail = status == StatusCodes.Status401Unauthorized ? UnauthorizedDetail : ForbiddenDetail;
        await ScimResults.Error(status, detail).ExecuteAsync(context);
    }

    // Mirrors the scheme selection of the default result handler's forbid
    private async Task<bool> ForbidUsedJwtBearerAsync(HttpContext context, AuthorizationPolicy policy)
    {
        if (policy.AuthenticationSchemes.Count == 0)
        {
            var defaultScheme = await schemes.GetDefaultForbidSchemeAsync();
            return defaultScheme is not null && await ResolvesToJwtBearerAsync(context, defaultScheme.Name);
        }

        foreach (var name in policy.AuthenticationSchemes)
        {
            if (await ResolvesToJwtBearerAsync(context, name))
            {
                return true;
            }
        }

        return false;
    }

    // Authentication handlers forward a forbid before handling it (ForwardForbid, then
    // ForwardDefaultSelector, then ForwardDefault), so the scheme that forbids can differ from the named one.
    // A ForwardDefaultSelector is host code, so it isn't called a second time here: such a route gets no
    // insufficient_scope, which RFC 6750 allows. The JWT bearer scheme must also have authenticated the
    // caller; an invalid bearer token next to another scheme's sign-in isn't an insufficient scope.
    private static async Task<bool> ResolvesToJwtBearerAsync(HttpContext context, string name)
    {
        const int maxForwards = 10;
        var handlers = context.RequestServices.GetRequiredService<IAuthenticationHandlerProvider>();

        for (var i = 0; i <= maxForwards; i++)
        {
            var handler = await handlers.GetHandlerAsync(context, name);
            var (forbid, selector, fallback) = handler switch
            {
                AuthenticationHandler<JwtBearerOptions> h =>
                    (h.Options.ForwardForbid, h.Options.ForwardDefaultSelector, h.Options.ForwardDefault),
                AuthenticationHandler<PolicySchemeOptions> h =>
                    (h.Options.ForwardForbid, h.Options.ForwardDefaultSelector, h.Options.ForwardDefault),
                _ => (null, null, null)
            };

            if (forbid is null && selector is not null)
            {
                return false;
            }

            var target = forbid ?? fallback;
            if (string.IsNullOrEmpty(target) || target == name)
            {
                // The policy evaluator already authenticated this scheme; the handler returns its cached result
                return handler is JwtBearerHandler jwt && (await jwt.AuthenticateAsync()).Succeeded;
            }

            name = target;
        }

        return false;
    }

    // HasStarted stays false when a host buffers the response, so also leave a response
    // alone that the inner handler already gave content.
    private static bool InnerWroteResponse(HttpResponse response) =>
        response.ContentType is not null
        || response.ContentLength is not null
        || response.Body is { CanSeek: true, Length: > 0 };

    private static bool UsesBearerScheme(HttpRequest request) =>
        request.Headers.Authorization.ToString()
            .StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase);
}
