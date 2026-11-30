// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.IdentityModel;
using Duende.Spaces;
using Duende.UserManagement.Scim.Internal.Models;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Duende.UserManagement.Scim.Internal;

/// <summary>
/// Logs each SCIM request (Debug structure, Trace redacted values) and each SCIM error response with a
/// 4xx status (Information), so identity provider integrations can be diagnosed from logs.
/// </summary>
#pragma warning disable CA1812 // Avoid uninstantiated internal classes
internal sealed class ScimDiagnosticsFilter(ILogger<ScimDiagnosticsFilter> logger) : IEndpointFilter
{
    private static readonly object FailureLoggedKey = new();
    private static readonly object RequestCaptureKey = new();

    internal static void Apply(RouteGroupBuilder group)
    {
        _ = group.AddEndpointFilter<ScimDiagnosticsFilter>();
        ((IEndpointConventionBuilder)group).Finally(builder =>
        {
            var next = builder.RequestDelegate ??
                throw new InvalidOperationException("The SCIM request delegate has not been created.");

            builder.RequestDelegate = context => InvokeRequestAsync(context, next);
        });
    }

    private static async Task InvokeRequestAsync(HttpContext context, RequestDelegate next)
    {
        var logger = context.RequestServices.GetRequiredService<ILogger<ScimDiagnosticsFilter>>();
        var logRequest = logger.IsEnabled(LogLevel.Debug);
        RequestCapture? capture = null;

        if (logRequest)
        {
            BufferedRequestBody? bufferedBody = null;
            if (context.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody != false)
            {
                // Avoid spooling ordinary request bodies containing credentials to temporary files.
                bufferedBody = new BufferedRequestBody(context.Request.Body);
                context.Request.Body = bufferedBody;
                context.Response.RegisterForDispose(bufferedBody);
            }

            capture = new RequestCapture(bufferedBody);
            context.Items[RequestCaptureKey] = capture;
        }

        try
        {
            await next(context);

            if (context.Response.StatusCode is >= 400 and < 500 &&
                !context.Items.ContainsKey(FailureLoggedKey))
            {
                LogFailure(context, logger, context.Response.StatusCode, null, null);
            }
        }
        catch (BadHttpRequestException ex) when (ex.StatusCode is >= 400 and < 500)
        {
            if (logger.IsEnabled(LogLevel.Debug))
            {
                logger.ScimRequestRejected(LogLevel.Debug, ex.StatusCode, ex.GetType().Name);
            }

            if (!context.Items.ContainsKey(FailureLoggedKey))
            {
                LogFailure(context, logger, ex.StatusCode, null, null);
            }

            throw;
        }
        finally
        {
            if (capture is { Logged: false })
            {
                await LogRequestAsync(context, logger, capture);
            }

            if (capture is not null)
            {
                _ = context.Items.Remove(RequestCaptureKey);
            }
        }
    }

    private static async Task LogRequestAsync(
        HttpContext context,
        ILogger logger,
        RequestCapture capture)
    {
        if (logger.IsEnabled(LogLevel.Debug))
        {
            capture.Logged = true;
            var request = context.Request;
            var logValues = logger.IsEnabled(LogLevel.Trace);
            var body = capture.Body is null
                ? (Structure: string.Empty, Values: string.Empty)
                : await ReadBufferedBodyAsync(context, capture.Body, logger, logValues);

            logger.ScimRequestReceived(
                LogLevel.Debug,
                request.Method,
                request.PathBase.Value ?? string.Empty,
                request.Path.Value ?? string.Empty,
                GetClientId(context),
                GetSpaceId(context),
                body.Structure);

            if (logger.IsEnabled(LogLevel.Trace))
            {
                logger.ScimRequestBodyValues(
                    LogLevel.Trace,
                    request.Method,
                    request.PathBase.Value ?? string.Empty,
                    request.Path.Value ?? string.Empty,
                    GetClientId(context),
                    GetSpaceId(context),
                    body.Values);
            }
        }
    }

    private static async Task<(string Structure, string Values)> ReadBufferedBodyAsync(
        HttpContext context,
        BufferedRequestBody body,
        ILogger logger,
        bool logValues)
    {
        try
        {
            var endPosition = body.Position;
            var length = endPosition;
            if (length <= 0)
            {
                return ("[body not read]", "[body not read]");
            }

            if (!body.IsComplete)
            {
                var marker = $"[partially read body, {length} bytes]";
                return (marker, marker);
            }

            if (length > int.MaxValue)
            {
                var marker = $"[body too large to log, {length} bytes]";
                return (marker, marker);
            }

            var bytes = new byte[(int)length];
            body.Position = 0;
            try
            {
                await body.ReadExactlyAsync(bytes, Ct.None);
            }
            finally
            {
                body.Position = endPosition;
            }

            var serializerOptions = context.RequestServices
                .GetService<IOptions<JsonOptions>>()?
                .Value
                .SerializerOptions;
            return (
                ScimLogRedactor.Describe(bytes, context.Request.ContentType, serializerOptions),
                logValues
                    ? ScimLogRedactor.Redact(
                        bytes,
                        context.Request.ContentType,
                        serializerOptions)
                    : string.Empty);
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or ObjectDisposedException)
        {
            logger.ScimRequestBodyCaptureFailed(LogLevel.Warning, ex);
            return ("[body unavailable]", "[body unavailable]");
        }
    }

    public async ValueTask<object?> InvokeAsync(
        EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var httpContext = context.HttpContext;
        if (httpContext.Items.TryGetValue(RequestCaptureKey, out var value) &&
            value is RequestCapture capture)
        {
            await LogRequestAsync(httpContext, logger, capture);
        }

        var result = await next(context);

        if (!httpContext.Items.ContainsKey(FailureLoggedKey) &&
            result is IStatusCodeHttpResult { StatusCode: >= 400 and < 500 } statusResult &&
            result is IValueHttpResult { Value: ScimErrorResponse error })
        {
            LogFailure(httpContext, logger, statusResult.StatusCode.Value, error.ScimType, error.Detail);
        }

        return result;
    }

    internal static void LogFailure(
        HttpContext context,
        ILogger logger,
        int statusCode,
        string? scimType,
        string? detail)
    {
        if (logger.IsEnabled(LogLevel.Information))
        {
            var request = context.Request;
            logger.ScimRequestFailed(
                LogLevel.Information,
                request.Method,
                request.PathBase.Value ?? string.Empty,
                request.Path.Value ?? string.Empty,
                GetClientId(context),
                GetSpaceId(context),
                statusCode,
                scimType,
                detail);
        }

        context.Items[FailureLoggedKey] = true;
    }

    internal static void LogFilterParseFailure(
        HttpContext context,
        ILogger logger,
        string resourceType,
        Exception exception,
        string detail)
    {
        if (logger.IsEnabled(LogLevel.Information))
        {
            logger.ScimFilterParseFailure(LogLevel.Information, resourceType, exception.GetType().Name, detail);
        }

        LogFailure(
            context,
            context.RequestServices.GetRequiredService<ILogger<ScimDiagnosticsFilter>>(),
            StatusCodes.Status400BadRequest,
            ScimConstants.ErrorTypes.InvalidFilter,
            detail);
    }

    internal static void LogFilterText(
        HttpContext context,
        ILogger logger,
        string resourceType,
        string? filter)
    {
        if (!string.IsNullOrEmpty(filter) && logger.IsEnabled(LogLevel.Trace))
        {
            logger.ScimFilterText(LogLevel.Trace, resourceType, filter);
        }
    }

    private static string? GetClientId(HttpContext context) =>
        context.User.FindFirst(JwtClaimTypes.ClientId)?.Value;

    private static string GetSpaceId(HttpContext context)
    {
        var accessor = context.RequestServices.GetService<ISpaceContextAccessor>();
        return (accessor?.GetSpaceIdOrDefault() ?? SpaceId.Default).ToString();
    }

    private sealed class RequestCapture(BufferedRequestBody? body)
    {
        public BufferedRequestBody? Body { get; } = body;
        public bool Logged { get; set; }
    }

    private sealed class BufferedRequestBody(Stream inner) : FileBufferingReadStream(inner, int.MaxValue)
    {
        public bool IsComplete { get; private set; }

        public override int Read(Span<byte> buffer)
        {
            var read = base.Read(buffer);
            IsComplete |= read == 0 && !buffer.IsEmpty;
            return read;
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, Ct cancellationToken = default)
        {
            var read = await base.ReadAsync(buffer, cancellationToken);
            IsComplete |= read == 0 && !buffer.IsEmpty;
            return read;
        }
    }
}
