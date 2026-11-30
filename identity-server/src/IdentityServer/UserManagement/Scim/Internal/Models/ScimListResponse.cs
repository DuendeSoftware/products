// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using System.Text.Json.Serialization;

namespace Duende.UserManagement.Scim.Internal.Models;

internal sealed record ScimListResponse<T>
{
    [JsonPropertyName(ScimConstants.Attributes.Schemas)]
    public string[] Schemas { get; init; } = [ScimConstants.ListResponseSchemaUrn];

    [JsonPropertyName(ScimConstants.Attributes.TotalResults)]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? TotalResults { get; init; }

    [JsonPropertyName(ScimConstants.Attributes.StartIndex)]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? StartIndex { get; init; }

    [JsonPropertyName(ScimConstants.Attributes.ItemsPerPage)]
    public required int ItemsPerPage { get; init; }

    [JsonPropertyName(ScimConstants.Attributes.NextCursor)]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? NextCursor { get; init; }

    [JsonPropertyName(ScimConstants.Attributes.PreviousCursor)]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PreviousCursor { get; init; }

    [JsonPropertyName(ScimConstants.Attributes.Resources)]
    public required IReadOnlyList<T> Resources { get; init; }
}
