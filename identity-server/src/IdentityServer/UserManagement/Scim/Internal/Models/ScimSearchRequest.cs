// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using System.Text.Json.Serialization;
using System.Text.Json;

namespace Duende.UserManagement.Scim.Internal.Models;

internal sealed record ScimSearchRequest
{
    private string? _cursor;
    private int? _startIndex;

    [JsonPropertyName(ScimConstants.Attributes.Schemas)]
    public string[]? Schemas { get; init; }

    [JsonPropertyName(ScimConstants.Attributes.Filter)]
    public string? Filter { get; init; }

    [JsonPropertyName(ScimConstants.Attributes.SortBy)]
    public string? SortBy { get; init; }

    [JsonPropertyName(ScimConstants.Attributes.SortOrder)]
    public string? SortOrder { get; init; }

    [JsonPropertyName(ScimConstants.Attributes.StartIndex)]
    public int? StartIndex
    {
        get => _startIndex;
        init
        {
            _startIndex = value;
            HasStartIndex = true;
        }
    }

    [JsonPropertyName(ScimConstants.Attributes.Count)]
    public JsonElement? Count { get; init; }

    [JsonPropertyName(ScimConstants.Attributes.Cursor)]
    public string? Cursor
    {
        get => _cursor;
        init
        {
            _cursor = value;
            HasCursor = true;
        }
    }

    [JsonIgnore]
    internal bool HasStartIndex { get; private init; }

    [JsonIgnore]
    internal bool HasCursor { get; private init; }

    [JsonPropertyName(ScimConstants.Attributes.AttributesParam)]
    public string[]? Attributes { get; init; }

    [JsonPropertyName(ScimConstants.Attributes.ExcludedAttributes)]
    public string[]? ExcludedAttributes { get; init; }
}
