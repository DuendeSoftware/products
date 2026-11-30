// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using System.Text.Json.Nodes;

namespace Duende.Platform.UserManagement.Scim.Compatibility;

internal sealed record UserSnapshot(IReadOnlyDictionary<string, JsonNode?> Attributes)
{
    public JsonNode? this[string code] => Attributes[code];

    public string[] ChangedSince(UserSnapshot before) =>
    [
        .. before.Attributes.Keys.Union(Attributes.Keys)
            .Where(code => !before.Attributes.TryGetValue(code, out var was) ||
                           !Attributes.TryGetValue(code, out var now) || !JsonNode.DeepEquals(was, now))
            .Order(StringComparer.Ordinal)
    ];
}
