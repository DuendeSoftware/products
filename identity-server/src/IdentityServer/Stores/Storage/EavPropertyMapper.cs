// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.IdentityServer.DataExtensions;
using Duende.IdentityServer.DataExtensions.Internal;

namespace Duende.IdentityServer.Stores.Storage;

/// <summary>
/// IS-specific helper for flattening attribute values into the <c>Properties</c> dictionaries on runtime
/// models such as <see cref="Duende.IdentityServer.Models.Client.Properties"/>.
/// </summary>
internal static class EavPropertyMapper
{
    /// <summary>
    /// Converts attribute values to a flat runtime <c>Properties</c> dictionary: every defined attribute, of
    /// every type, as an invariant string (<see cref="AttributeDateFormats.FormatInvariant"/>), keyed by its
    /// code. A Complex or List value is flattened by path, one key per leaf, the same path syntax as the
    /// shared reader's warning (<c>code.prop</c>, <c>code[2]</c>, and so on). An empty list or complex value
    /// produces no keys.
    /// </summary>
    internal static Dictionary<string, string> ToProperties(IEnumerable<AttributeValue> attributes)
    {
        var result = new Dictionary<string, string>();
        foreach (var attribute in attributes)
        {
            AddProperties(result, attribute.Code.Value, attribute.UntypedValue);
        }

        return result;
    }

    private static void AddProperties(Dictionary<string, string> result, string path, object? value)
    {
        switch (value)
        {
            case null:
                break;
            case IReadOnlyDictionary<string, object> dict:
                foreach (var (key, propValue) in dict)
                {
                    AddProperties(result, $"{path}.{key}", propValue);
                }

                break;
            case IReadOnlyList<object> list:
                for (var i = 0; i < list.Count; i++)
                {
                    AddProperties(result, $"{path}[{i}]", list[i]);
                }

                break;
            default:
                result[path] = AttributeDateFormats.FormatInvariant(value);
                break;
        }
    }
}
