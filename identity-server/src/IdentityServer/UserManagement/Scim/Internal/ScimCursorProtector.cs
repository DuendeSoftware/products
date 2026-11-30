// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using System.Diagnostics.CodeAnalysis;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Duende.Spaces;
using Microsoft.AspNetCore.DataProtection;

namespace Duende.UserManagement.Scim.Internal;

internal enum ScimCursorError
{
    None,
    InvalidCursor,
    ExpiredCursor,
    InvalidCount
}

internal sealed record ScimCallerIdentity(string Issuer, string? Subject, string? ClientId);

internal sealed record ScimCursorContext(
    string QueryFingerprint,
    string CallerFingerprint,
    string SpaceId)
{
    internal bool Matches(ScimCursorContext other) =>
        string.Equals(QueryFingerprint, other.QueryFingerprint, StringComparison.Ordinal) &&
        string.Equals(CallerFingerprint, other.CallerFingerprint, StringComparison.Ordinal) &&
        string.Equals(SpaceId, other.SpaceId, StringComparison.Ordinal);

    internal static bool TryCreate(
        ClaimsPrincipal principal,
        string resourceType,
        string? filter,
        string? sortBy,
        string? sortOrder,
        IEnumerable<string>? attributes,
        IEnumerable<string>? excludedAttributes,
        ISpaceContextAccessor? spaceContextAccessor,
        [NotNullWhen(true)] out ScimCursorContext? context)
    {
        context = null;
        var callers = principal.Identities
            .Select(TryGetCallerIdentity)
            .OfType<ScimCallerIdentity>()
            .OrderBy(identity => identity.Issuer, StringComparer.Ordinal)
            .ThenBy(identity => identity.Subject, StringComparer.Ordinal)
            .ThenBy(identity => identity.ClientId, StringComparer.Ordinal)
            .ToArray();
        if (callers.Length == 0)
        {
            return false;
        }

        var spaceId = spaceContextAccessor?.GetSpaceIdOrDefault().Value.ToString("D") ?? "default";
        var canonicalAttributes = Canonicalize(attributes);
        var canonicalExcludedAttributes = Canonicalize(excludedAttributes);
        context = new ScimCursorContext(
            ComputeQueryFingerprint(
                resourceType, filter, sortBy, sortOrder, canonicalAttributes, canonicalExcludedAttributes),
            ComputeCallerFingerprint(callers),
            spaceId);

        return true;
    }

    private static ScimCallerIdentity? TryGetCallerIdentity(ClaimsIdentity identity)
    {
        if (!identity.IsAuthenticated)
        {
            return null;
        }

        var subject = identity.FindFirst("sub");
        if (string.IsNullOrWhiteSpace(subject?.Value))
        {
            subject = identity.FindFirst(ClaimTypes.NameIdentifier);
        }

        var clientId = identity.FindFirst("client_id");
        if (string.IsNullOrWhiteSpace(clientId?.Value))
        {
            clientId = identity.FindFirst("azp");
        }

        var issuer = identity.FindFirst("iss")?.Value;
        if (string.IsNullOrWhiteSpace(issuer))
        {
            issuer = subject?.Issuer is { Length: > 0 } subjectIssuer &&
                     !string.Equals(subjectIssuer, ClaimsIdentity.DefaultIssuer, StringComparison.Ordinal)
                ? subjectIssuer
                : clientId?.Issuer is { Length: > 0 } clientIssuer &&
                  !string.Equals(clientIssuer, ClaimsIdentity.DefaultIssuer, StringComparison.Ordinal)
                    ? clientIssuer
                    : null;
        }

        return string.IsNullOrWhiteSpace(issuer) ||
               (string.IsNullOrWhiteSpace(subject?.Value) && string.IsNullOrWhiteSpace(clientId?.Value))
            ? null
            : new ScimCallerIdentity(
                issuer,
                string.IsNullOrWhiteSpace(subject?.Value) ? null : subject.Value,
                string.IsNullOrWhiteSpace(clientId?.Value) ? null : clientId.Value);
    }

    private static string[] Canonicalize(IEnumerable<string>? attributes) => attributes?
        .Select(attribute => attribute.ToUpperInvariant())
        .Distinct(StringComparer.Ordinal)
        .Order(StringComparer.Ordinal)
        .ToArray() ?? [];

    private static string ComputeQueryFingerprint(
        string resourceType,
        string? filter,
        string? sortBy,
        string? sortOrder,
        string[] attributes,
        string[] excludedAttributes)
    {
        var query = new CursorQuery(resourceType, filter, sortBy, sortOrder, attributes, excludedAttributes);
        return Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(query)));
    }

    private static string ComputeCallerFingerprint(ScimCallerIdentity[] callers) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(callers)));

    private sealed record CursorQuery(
        string ResourceType,
        string? Filter,
        string? SortBy,
        string? SortOrder,
        string[] Attributes,
        string[] ExcludedAttributes);
}

internal sealed class ScimCursorProtector
{
    private const int CurrentVersion = 4;
    private readonly IDataProtector _protector;
    private readonly TimeProvider _timeProvider;

    public ScimCursorProtector(IDataProtectionProvider provider, TimeProvider timeProvider)
    {
        _protector = provider.CreateProtector("Duende.UserManagement.Scim.Cursor", $"v{CurrentVersion}");
        _timeProvider = timeProvider;
    }

    internal string Protect(string storageCursor, ScimCursorContext context, int pageSize, TimeSpan timeout)
    {
        var payload = new CursorPayload(
            CurrentVersion,
            GetExpirationUtcTicks(timeout),
            context,
            pageSize,
            storageCursor);

        return _protector.Protect(JsonSerializer.Serialize(payload));
    }

    internal bool TryUnprotect(
        string cursor,
        ScimCursorContext expectedContext,
        int pageSize,
        out string? storageCursor,
        out ScimCursorError error)
    {
        storageCursor = null;
        error = ScimCursorError.InvalidCursor;

        CursorPayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<CursorPayload>(_protector.Unprotect(cursor));
        }
        catch (CryptographicException)
        {
            return false;
        }
        catch (JsonException)
        {
            return false;
        }

        if (payload is null || payload.Version != CurrentVersion || payload.Context is null)
        {
            return false;
        }

        if (payload.ExpiresAtUtcTicks <= _timeProvider.GetUtcNow().UtcTicks)
        {
            error = ScimCursorError.ExpiredCursor;
            return false;
        }

        if (!payload.Context.Matches(expectedContext))
        {
            return false;
        }

        if (payload.PageSize != pageSize)
        {
            error = ScimCursorError.InvalidCount;
            return false;
        }

        storageCursor = payload.StorageCursor;
        error = ScimCursorError.None;
        return true;
    }

    private long GetExpirationUtcTicks(TimeSpan timeout) =>
        checked(_timeProvider.GetUtcNow().UtcTicks +
                TimeSpan.FromSeconds(ScimCapabilityResolver.GetCursorTimeoutSeconds(timeout)).Ticks);

    private sealed record CursorPayload(
        int Version,
        long ExpiresAtUtcTicks,
        ScimCursorContext Context,
        int PageSize,
        string StorageCursor);
}
