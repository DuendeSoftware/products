// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using System.Globalization;
using System.Text.Json;
using Duende.Storage.Internal.Querying;
using Microsoft.AspNetCore.Http;

namespace Duende.UserManagement.Scim.Internal.Endpoints.Users;

/// <summary>
/// Shared helper methods for SCIM endpoint query-string parsing and precondition checks.
/// </summary>
internal static class ScimEndpointHelpers
{
    /// <summary>
    /// Evaluates the <c>If-Match</c> precondition header for optimistic concurrency.
    /// Returns an error <see cref="IResult"/> when the precondition fails, or <c>null</c> when
    /// the request should proceed (header absent, wildcard, or version matches).
    /// </summary>
    internal static IResult? CheckIfMatch(HttpContext context, int? currentVersion)
    {
        var ifMatch = context.Request.Headers.IfMatch.FirstOrDefault();
        return CheckIfMatch(ifMatch, currentVersion);
    }

    internal static IResult? CheckIfMatch(string? ifMatch, int? currentVersion)
    {
        if (ifMatch is null)
        {
            return null; // No header — proceed
        }

        if (!ScimETag.TryCreate(ifMatch, out var etag))
        {
            return ScimResults.Error(400, ScimConstants.ErrorTypes.InvalidSyntax, "Invalid ETag format.");
        }

        if (currentVersion is not null && !etag.Matches(currentVersion.Value))
        {
            return ScimResults.Error(412, detail: "Precondition failed: ETag mismatch.");
        }

        return null; // Passes
    }

    internal static ScimOperationResult? CheckIfMatchResult(string? ifMatch, int? currentVersion)
    {
        if (ifMatch is null)
        {
            return null;
        }

        if (!ScimETag.TryCreate(ifMatch, out var etag))
        {
            return ScimOperationResult.Error(400, ScimConstants.ErrorTypes.InvalidSyntax, "Invalid ETag format.");
        }

        if (currentVersion is not null && !etag.Matches(currentVersion.Value))
        {
            return ScimOperationResult.Error(412, detail: "Precondition failed: ETag mismatch.");
        }

        return null;
    }

    /// <summary>
    /// Evaluates the <c>If-None-Match</c> precondition header for conditional GETs.
    /// Returns a 304 <see cref="IResult"/> when the resource has not been modified,
    /// an error when the header is malformed, or <c>null</c> when the full response should be sent.
    /// </summary>
    internal static IResult? CheckIfNoneMatch(HttpContext context, int currentVersion)
    {
        var ifNoneMatch = context.Request.Headers.IfNoneMatch.FirstOrDefault();
        if (ifNoneMatch is null)
        {
            return null; // No header — proceed with full response
        }

        if (!ScimETag.TryCreate(ifNoneMatch, out var etag))
        {
            return ScimResults.Error(400, ScimConstants.ErrorTypes.InvalidSyntax, "Invalid ETag format.");
        }

        if (etag.Matches(currentVersion))
        {
            return ScimResults.NotModified();
        }

        return null; // Version differs — send full response
    }

    /// <summary>
    /// Parses a comma-separated attribute list (e.g. SCIM <c>attributes</c> or
    /// <c>excludedAttributes</c> query parameter) into a case-insensitive set, with the
    /// <paramref name="schemaUrn"/> prefix removed from each name.
    /// Returns null when the input is null or whitespace-only.
    /// </summary>
    internal static HashSet<string>? ParseAttributeSet(string? attributes, string schemaUrn)
    {
        if (string.IsNullOrWhiteSpace(attributes))
        {
            return null;
        }

        return ParseAttributeSet(
            attributes.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            schemaUrn);
    }

    /// <summary>
    /// Parses an array of attribute names into a case-insensitive set, with the
    /// <paramref name="schemaUrn"/> prefix removed from each name.
    /// Returns null when the array is null or empty.
    /// </summary>
    internal static HashSet<string>? ParseAttributeSet(string[]? attributes, string schemaUrn)
    {
        if (attributes is null || attributes.Length == 0)
        {
            return null;
        }

        return new HashSet<string>(
            // A JSON body can carry null entries; they pass through so ScimPagination can reject them with a 400.
            attributes.Select(attribute => attribute is null ? null! : ScimAttributeName.RemoveSchemaUrn(attribute, schemaUrn)),
            StringComparer.OrdinalIgnoreCase);
    }

    internal static bool TryParseCount(string? value, out int? count)
    {
        if (value is null)
        {
            count = null;
            return true;
        }

        if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
        {
            count = parsed;
            return true;
        }

        count = null;
        return false;
    }

    internal static bool TryParseCount(JsonElement? value, out int? count)
    {
        if (value is null || value.Value.ValueKind == JsonValueKind.Null)
        {
            count = null;
            return true;
        }

        if (value.Value.ValueKind == JsonValueKind.Number && value.Value.TryGetInt32(out var parsed))
        {
            count = parsed;
            return true;
        }

        if (value.Value.ValueKind == JsonValueKind.String &&
            int.TryParse(value.Value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed))
        {
            count = parsed;
            return true;
        }

        count = null;
        return false;
    }

    /// <summary>
    /// Tries to parse the SCIM <c>sortOrder</c> value into a <see cref="SortDirection"/>.
    /// A <c>null</c> value means <c>sortOrder</c> was absent and defaults to
    /// <see cref="SortDirection.Ascending"/> per RFC 7644 §3.4.2.3. Any other value must be
    /// "ascending" or "descending" (case-insensitive); anything else, including an empty string,
    /// is rejected.
    /// </summary>
    internal static bool TryParseSortDirection(string? sortOrder, out SortDirection direction)
    {
        if (sortOrder is null)
        {
            direction = SortDirection.Ascending;
            return true;
        }

        if (string.Equals(sortOrder, "ascending", StringComparison.OrdinalIgnoreCase))
        {
            direction = SortDirection.Ascending;
            return true;
        }

        if (string.Equals(sortOrder, "descending", StringComparison.OrdinalIgnoreCase))
        {
            direction = SortDirection.Descending;
            return true;
        }

        direction = SortDirection.Ascending;
        return false;
    }

    /// <summary>
    /// Builds the SCIM error detail message for an unsupported <c>sortOrder</c> value.
    /// </summary>
    internal static string UnsupportedSortOrderDetail(string? sortOrder) =>
        $"Unsupported sortOrder '{sortOrder}'. Allowed values are 'ascending' and 'descending'.";
}
