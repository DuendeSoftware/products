// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.Spaces;
using Duende.UserManagement.Scim.Internal.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;

namespace Duende.UserManagement.Scim.Internal;

internal sealed class ScimPagination(
    ScimCapabilityResolver capabilities,
    ScimCursorProtector cursorProtector,
    TimeSpan cursorTimeout,
    ISpaceContextAccessor? spaceContextAccessor)
{
    internal const int MaxCursorLength = 4096;

    private ScimCursorContext? _cursorContext;

    internal bool CursorMode { get; private set; }
    internal int StartIndex { get; private set; }
    internal int PageSize { get; private set; }
    internal string? StorageCursor { get; private set; }

    /// <summary>
    /// True when cursor pagination was requested with a <c>count</c> of zero or less (RFC 9865 §2: a negative
    /// value is treated as zero). Callers should skip fetching/mapping resources and return only a total count.
    /// </summary>
    internal bool CountIsZero { get; private set; }

    internal static string? GetContinuationToken(string? token, bool hasMore, string direction)
    {
        if (!hasMore)
        {
            return null;
        }

        return !string.IsNullOrEmpty(token) ? token : throw new InvalidOperationException(
            $"Storage reported more results but did not provide a {direction} continuation token.");
    }

    internal IResult? Prepare<T>(
        HttpContext context,
        string resourceType,
        bool cursorMode,
        bool startIndexSpecified,
        int? startIndex,
        bool countIsValid,
        int? count,
        StringValues cursor,
        string? filter,
        string? sortBy,
        string? sortOrder,
        IEnumerable<string>? attributes,
        IEnumerable<string>? excludedAttributes)
    {
        if (cursorMode && startIndexSpecified)
        {
            return ScimResults.Error(400, ScimConstants.ErrorTypes.InvalidValue,
                "The cursor and startIndex parameters cannot be used together.");
        }

        if (!countIsValid)
        {
            return cursorMode
                ? ScimResults.Error(400, ScimConstants.ErrorTypes.InvalidCount,
                    "The count parameter must be an integer.")
                : Results.StatusCode(StatusCodes.Status400BadRequest);
        }

        if (attributes?.Any(attribute => attribute is null) == true ||
            excludedAttributes?.Any(attribute => attribute is null) == true)
        {
            return ScimResults.Error(400, ScimConstants.ErrorTypes.InvalidValue,
                "The attributes and excludedAttributes parameters must not contain null values.");
        }

        CursorMode = cursorMode;
        StartIndex = Math.Max(1, startIndex ?? 1);

        var resolvedCount = count ?? capabilities.DefaultPageSize;
        PageSize = cursorMode
            ? resolvedCount
            : Math.Clamp(resolvedCount, 1, capabilities.MaxPageSize);

        if (!cursorMode)
        {
            return null;
        }

        // RFC 9865 §2: a negative count is interpreted as 0, and a count of 0 means "return the total
        // but no resources". This is the one case where a cursor-mode response carries a total count.
        if (PageSize > capabilities.MaxPageSize)
        {
            return ScimResults.Error(400, ScimConstants.ErrorTypes.InvalidCount,
                $"The count parameter must be between 0 and {capabilities.MaxPageSize}.");
        }

        CountIsZero = PageSize <= 0;

        if (!ScimCursorContext.TryCreate(
                context.User, resourceType, filter, sortBy, sortOrder, attributes, excludedAttributes,
                spaceContextAccessor, out _cursorContext))
        {
            return ScimResults.Error(403,
                "Cursor pagination requires an authenticated caller with a stable issuer-qualified identifier.");
        }

        if (cursor.Count > 1)
        {
            return ScimResults.Error(400, ScimConstants.ErrorTypes.InvalidCursor, "The cursor is invalid.");
        }

        var cursorValue = cursor.ToString();
        if (!string.IsNullOrEmpty(cursorValue))
        {
            if (cursorValue.Length > MaxCursorLength)
            {
                return ScimResults.Error(400, ScimConstants.ErrorTypes.InvalidCursor,
                    "The cursor is invalid or cannot be used for this request.");
            }

            if (!cursorProtector.TryUnprotect(
                    cursorValue, _cursorContext, PageSize, out var storageCursor, out var cursorError))
            {
                return ScimResults.Error(400, cursorError switch
                {
                    ScimCursorError.ExpiredCursor => ScimConstants.ErrorTypes.ExpiredCursor,
                    ScimCursorError.InvalidCount => ScimConstants.ErrorTypes.InvalidCount,
                    _ => ScimConstants.ErrorTypes.InvalidCursor
                }, "The cursor is invalid or cannot be used for this request.");
            }

            StorageCursor = storageCursor;
        }

        return null;
    }

    internal IResult CreateResponse<T>(
        IReadOnlyList<T> resources,
        int? totalCount = null,
        string? nextToken = null,
        string? previousToken = null)
    {
        if (CountIsZero)
        {
            // Deliberate exception to "cursor pages omit totals": RFC 9865 §2 requires totalResults when
            // count is 0, even though cursor pagination normally omits it.
            return ScimResults.Ok(new ScimListResponse<T>
            {
                TotalResults = totalCount ?? 0,
                StartIndex = null,
                ItemsPerPage = 0,
                NextCursor = null,
                PreviousCursor = null,
                Resources = Array.Empty<T>()
            });
        }

        return ScimResults.Ok(new ScimListResponse<T>
        {
            TotalResults = CursorMode ? null : totalCount ?? 0,
            StartIndex = CursorMode ? null : StartIndex,
            ItemsPerPage = resources.Count,
            NextCursor = Protect(nextToken),
            PreviousCursor = Protect(previousToken),
            Resources = resources
        });
    }

    private string? Protect(string? token) =>
        _cursorContext is not null && token is not null
            ? cursorProtector.Protect(token, _cursorContext, PageSize, cursorTimeout)
            : null;
}
