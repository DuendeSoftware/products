// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using System.Reflection;
using Duende.Private.Licencing.V2;

namespace Duende.IdentityServer.Licensing.V2;

/// <summary>
/// Reads the licensing package's SKU catalog so callers (and tests) do not need to hand-maintain a literal
/// list of SKU ids that silently goes stale when the catalog changes.
/// </summary>
internal static class SkuCatalog
{
    /// <summary>
    /// Every SKU id defined on <c>SkuIds</c> whose value starts with <paramref name="prefix"/> (e.g.
    /// <c>"UM-"</c>), in declaration order. Found by reflection over <c>SkuIds</c>'s public static string
    /// fields, so a SKU added to the catalog is picked up automatically.
    /// </summary>
    internal static IReadOnlyList<string> IdsWithPrefix(string prefix) =>
        typeof(SkuIds).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.FieldType == typeof(string))
            .Select(field => (string)field.GetValue(null)!)
            .Where(id => id.StartsWith(prefix, StringComparison.Ordinal))
            .ToList();
}
