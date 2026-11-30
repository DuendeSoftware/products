// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using System.Text.Json;
using Duende.UserManagement.Scim.Internal.Models;

namespace Duende.UserManagement.Scim.Internal;

internal static class ScimAttributePath
{
    internal static ReadOnlySpan<char> RootAttributeName(string path)
    {
        var end = path.AsSpan().IndexOfAny('[', '.');
        return end < 0 ? path.AsSpan() : path.AsSpan(0, end);
    }

    internal static bool IsReadOnlyCommonAttribute(string path)
    {
        var name = RootAttributeName(path);
        return name.Equals(ScimConstants.Attributes.Id, StringComparison.OrdinalIgnoreCase)
            || name.Equals(ScimConstants.Attributes.Schemas, StringComparison.OrdinalIgnoreCase)
            || name.Equals(ScimConstants.Attributes.Meta, StringComparison.OrdinalIgnoreCase);
    }

    internal static ScimOperationResult? NameWithWhitespaceError(ScimPatchOperation op)
    {
        var name = op.Path is not null
            ? HasWhitespaceOutsideValueFilter(op.Path) ? op.Path : null
            : op.Value.ValueKind == JsonValueKind.Object
                ? op.Value.EnumerateObject().Select(property => property.Name).FirstOrDefault(key => key.Any(char.IsWhiteSpace))
                : null;

        return name is null
            ? null
            : ScimOperationResult.Error(400, ScimConstants.ErrorTypes.InvalidPath,
                $"Invalid attribute name in '{name}': attribute names cannot contain whitespace.");
    }

    private static bool HasWhitespaceOutsideValueFilter(string path)
    {
        var open = path.IndexOf('[', StringComparison.Ordinal);
        var close = path.LastIndexOf(']');
        return open < 0 || close < open
            ? path.Any(char.IsWhiteSpace)
            : path[..open].Any(char.IsWhiteSpace) || path[(close + 1)..].Any(char.IsWhiteSpace);
    }
}
