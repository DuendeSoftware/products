// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Net.Http.Headers;

namespace Duende.UserManagement.Scim.Internal;

/// <summary>
/// Produces structural and privacy-redacted representations of a SCIM request body.
/// </summary>
internal static class ScimLogRedactor
{
    internal const string RedactedValue = "[redacted]";
    private const int MaxLogDepth = 64;

    internal static string Redact(
        ReadOnlyMemory<byte> body,
        string? contentType = null,
        JsonSerializerOptions? serializerOptions = null) =>
        Format(body, contentType, serializerOptions, includeValues: true);

    internal static string Describe(
        ReadOnlyMemory<byte> body,
        string? contentType = null,
        JsonSerializerOptions? serializerOptions = null) =>
        Format(body, contentType, serializerOptions, includeValues: false);

    private static string Format(
        ReadOnlyMemory<byte> body,
        string? contentType,
        JsonSerializerOptions? serializerOptions,
        bool includeValues)
    {
        if (body.IsEmpty)
        {
            return string.Empty;
        }

        JsonNode? root;
        try
        {
            var utf8Body = body;
            if (MediaTypeHeaderValue.TryParse(contentType, out var mediaType) &&
                mediaType.Encoding is { } encoding &&
                encoding.CodePage != Encoding.UTF8.CodePage)
            {
                utf8Body = Encoding.Convert(encoding, Encoding.UTF8, body.ToArray());
            }

            if (utf8Body.Span.StartsWith(Encoding.UTF8.Preamble))
            {
                utf8Body = utf8Body[Encoding.UTF8.Preamble.Length..];
            }

            root = JsonNode.Parse(
                utf8Body.Span,
                documentOptions: new JsonDocumentOptions
                {
                    AllowTrailingCommas = serializerOptions?.AllowTrailingCommas ?? false,
                    CommentHandling = serializerOptions?.ReadCommentHandling ?? JsonCommentHandling.Disallow,
                    // Bound recursive redaction even when the host accepts deeper JSON.
                    MaxDepth = serializerOptions is { MaxDepth: > 0 }
                        ? Math.Min(serializerOptions.MaxDepth, MaxLogDepth)
                        : MaxLogDepth
                });
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException)
        {
            // The raw text could contain a password in a form we cannot locate, so never log it.
            return $"[unparseable body, {body.Length} bytes]";
        }

        if (root is not JsonObject)
        {
            return $"[non-object body, {body.Length} bytes]";
        }

        try
        {
            if (includeValues)
            {
                RedactNode(root);
            }
            else
            {
                DescribeNode(root);
            }

            return root.ToJsonString();
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or JsonException)
        {
            // Never log a body if it cannot be safely redacted and serialized.
            return $"[unparseable body, {body.Length} bytes]";
        }
    }

    private static void DescribeNode(JsonNode node)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var key in obj.Select(p => p.Key).ToList())
                {
                    if (obj[key] is { } child && child is JsonObject or JsonArray)
                    {
                        DescribeNode(child);
                    }
                    else
                    {
                        obj[key] = DescribeValue(obj[key]);
                    }
                }

                break;

            case JsonArray array:
                for (var index = 0; index < array.Count; index++)
                {
                    if (array[index] is { } child && child is JsonObject or JsonArray)
                    {
                        DescribeNode(child);
                    }
                    else
                    {
                        array[index] = DescribeValue(array[index]);
                    }
                }

                break;
        }
    }

    private static string DescribeValue(JsonNode? node) => node?.GetValueKind() switch
    {
        JsonValueKind.String => "string",
        JsonValueKind.Number => "number",
        JsonValueKind.True or JsonValueKind.False => "boolean",
        _ => "null"
    };

    // Matches "password" and schema-qualified forms such as "urn:ietf:params:scim:schemas:core:2.0:User:password".
    // Logging runs before the request is validated, so a name the endpoint rejects, such as " password" or
    // "urn:...:User: password", is still redacted.
    private static bool IsPasswordName(string name) =>
        name[(name.LastIndexOf(':') + 1)..].Trim().Equals(ScimConstants.Attributes.Password, StringComparison.OrdinalIgnoreCase);

    private static void RedactNode(JsonNode? node, bool isPatchOperation = false)
    {
        switch (node)
        {
            case JsonObject obj:
                // PATCH operation targeting the password attribute: { "op": ..., "path": "password", "value": ... }
                var pathProperties = obj
                    .Where(p => p.Key.Equals("path", StringComparison.OrdinalIgnoreCase))
                    .ToList();
                var targetsPassword = pathProperties.Any(p =>
                    p.Value is JsonValue pathValue &&
                    pathValue.TryGetValue<string>(out var path) &&
                    path.Contains(ScimConstants.Attributes.Password, StringComparison.OrdinalIgnoreCase));
                var hasUnknownPatchTarget = obj.Any(p =>
                        p.Key.Equals("op", StringComparison.OrdinalIgnoreCase)) &&
                    !pathProperties.Any(p =>
                        p.Value is JsonValue pathValue &&
                        pathValue.TryGetValue<string>(out var path) &&
                        !string.IsNullOrWhiteSpace(path));
                var hasAmbiguousPatchTarget = isPatchOperation && pathProperties.Count > 1;
                var hasMissingPatchOperation = isPatchOperation &&
                    !obj.Any(p => p.Key.Equals("op", StringComparison.OrdinalIgnoreCase));

                foreach (var key in obj.Select(p => p.Key).ToList())
                {
                    if (IsPasswordName(key) ||
                        (key.Equals("value", StringComparison.OrdinalIgnoreCase) &&
                            (targetsPassword ||
                                hasAmbiguousPatchTarget ||
                                hasMissingPatchOperation ||
                                hasUnknownPatchTarget && obj[key] is not JsonObject)))
                    {
                        obj[key] = RedactedValue;
                    }
                    else
                    {
                        RedactNode(
                            obj[key],
                            key.Equals(ScimConstants.Attributes.Operations, StringComparison.OrdinalIgnoreCase));
                    }
                }

                break;

            case JsonArray array:
                foreach (var item in array)
                {
                    RedactNode(item, isPatchOperation);
                }

                break;
        }
    }
}
