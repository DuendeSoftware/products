// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.
#nullable enable

using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;

namespace Duende.IdentityServer.DataExtensions.Internal.Storage;

/// <summary>
/// Helpers for serializing and deserializing extended attribute values
/// between <see cref="AttributeValueDso.V1"/> DSO lists and <see cref="AttributeValueCollection"/> or
/// <see cref="AttributeValue"/> sequences.
/// </summary>
/// <remarks>
/// This type is for usage by Duende Software products, is not supported for end user consumption,
/// and is not subject to semantic versioning rules.
/// </remarks>
internal static class EavMapper
{
    /// <summary>
    /// Serializes an <see cref="AttributeValueCollection"/> to a list of DSO entries.
    /// Scalar values are stored as their native CLR types; date and datetime values are stored
    /// as ISO-8601 strings to preserve precision across serialization round-trips.
    /// Complex and list values are stored as-is.
    /// </summary>
    public static IReadOnlyList<AttributeValueDso.V1> ToDsoList(AttributeValueCollection attributes)
    {
        if (attributes.Count == 0)
        {
            return [];
        }

        return [.. attributes.Select(ToDso)];
    }

    /// <summary>
    /// Serializes an <see cref="AttributeValue"/> sequence to a list of DSO entries.
    /// </summary>
    public static IReadOnlyList<AttributeValueDso.V1> ToDsoList(IEnumerable<AttributeValue> attributes) =>
        [.. attributes.Select(ToDso)];

    /// <summary>
    /// Deserializes DSO entries into an <see cref="AttributeValueCollection"/> using the provided schema
    /// to determine each attribute's type. Attributes not present in the schema are silently skipped.
    /// Complex and list attribute types are supported.
    /// </summary>
    public static IEnumerable<AttributeValue> ToAttributeValues(
        IReadOnlyList<AttributeValueDso.V1> dsos,
        IReadOnlyAttributeSchema? schema)
    {
        if (schema is null)
        {
            yield break;
        }

        foreach (var dso in dsos)
        {
            if (!schema.AttributeDefinitions.TryGetValue(AttributeCode.Load(dso.Name), out var definition))
            {
                continue;
            }

            var code = definition.Code;
            switch (ConvertValue(dso.Value, definition.AttributeType))
            {
                case bool boolValue:
                    yield return AttributeValue.Load(code, boolValue);
                    break;
                case DateOnly dateValue:
                    yield return AttributeValue.Load(code, dateValue);
                    break;
                case DateTimeOffset dateTimeValue:
                    yield return AttributeValue.Load(code, dateTimeValue);
                    break;
                case decimal decimalValue:
                    yield return AttributeValue.Load(code, decimalValue);
                    break;
                case int intValue:
                    yield return AttributeValue.Load(code, intValue);
                    break;
                case string stringValue:
                    yield return AttributeValue.Load(code, stringValue);
                    break;
                case IReadOnlyDictionary<string, object> dict:
                    yield return AttributeValue.Load(code, dict);
                    break;
                case IReadOnlyList<object> list:
                    yield return AttributeValue.Load(code, list);
                    break;
            }
        }
    }

    /// <summary>
    /// Converts a raw stored value (a <see cref="JsonElement"/>, an already-typed CLR value, or a nested
    /// dictionary/list of either) to the CLR representation its schema <paramref name="type"/> expects, at any
    /// nesting depth. A value that can't be converted to its schema type is dropped, the same as an unknown
    /// top-level attribute; a nested property the schema doesn't define is kept as stored. This is the single
    /// conversion every attribute read path (DataExtensions admins, user profile storage, user profile queries)
    /// shares, so they stay consistent with each other.
    /// </summary>
    internal static object? ConvertValue(object? rawValue, AttributeType type) =>
        type switch
        {
            ScalarAttributeType scalar => ConvertScalar(rawValue, scalar.DataType),
            ComplexAttributeType complex => ConvertComplex(rawValue, complex),
            ListAttributeType list => ConvertList(rawValue, list),
            _ => null
        };

    internal static object? ConvertScalar(object? rawValue, ScalarDataType dataType)
    {
        var value = rawValue is JsonElement je ? NormalizeJsonElement(je) : rawValue;
        if (value is null || value is IReadOnlyDictionary<string, object> or IReadOnlyList<object>)
        {
            return null;
        }

        // Handle already-typed CLR values directly, avoiding culture-sensitive ToString() round-trips.
        switch (dataType)
        {
            case ScalarDataType.Boolean when value is bool b:
                return b;
            case ScalarDataType.Date when value is DateOnly d:
                return d;
            case ScalarDataType.DateTime when value is DateTimeOffset dto:
                return dto;
            case ScalarDataType.Decimal when value is decimal dec:
                return dec;
            case ScalarDataType.Decimal when value is double dbl:
                return dbl is > (double)decimal.MinValue and < (double)decimal.MaxValue ? (decimal)dbl : null;
            case ScalarDataType.Integer when value is int i:
                return i;
            case ScalarDataType.Integer when value is decimal dec2 && dec2 == decimal.Truncate(dec2) && dec2 >= int.MinValue && dec2 <= int.MaxValue:
                return (int)dec2;
            case ScalarDataType.Integer when value is double dbl2 && dbl2 == Math.Truncate(dbl2) && dbl2 >= int.MinValue && dbl2 <= int.MaxValue:
                return (int)dbl2;
            case ScalarDataType.String when value is string s:
                return s;
        }

        // Fall back to invariant string parsing for other representations.
        var stringValue = value as string
            ?? (value is IFormattable f ? f.ToString(null, CultureInfo.InvariantCulture) : value.ToString());
        if (stringValue is null)
        {
            return null;
        }

        return dataType switch
        {
            ScalarDataType.Boolean => bool.TryParse(stringValue, out var boolValue) ? boolValue : null,
            ScalarDataType.Date => DateOnly.TryParse(stringValue, CultureInfo.InvariantCulture, out var dateValue) ? dateValue : null,
            ScalarDataType.DateTime => DateTimeOffset.TryParse(stringValue, CultureInfo.InvariantCulture, out var dateTimeValue) ? dateTimeValue : null,
            ScalarDataType.Decimal => decimal.TryParse(stringValue, CultureInfo.InvariantCulture, out var decimalValue) ? decimalValue : null,
            ScalarDataType.Integer => int.TryParse(stringValue, CultureInfo.InvariantCulture, out var intValue) ? intValue : null,
            ScalarDataType.String => stringValue,
            _ => throw new InvalidOperationException($"Unknown scalar data type: {dataType}")
        };
    }

    // Builds the nested dictionary with a case-insensitive comparer, matching how consumers (schema lookups,
    // SCIM path resolution) compare property names. Walks a JsonElement's properties directly instead of
    // normalizing it into a plain dictionary first (which would collapse a duplicate JSON property name by
    // last-value-wins before this method could apply its own rule), so every stored representation — including
    // genuine duplicate keys — reaches the same resolution rule: a collision between two stored keys that fold
    // to the same schema property (letter-case differences, or duplicate JSON property names) is resolved by
    // schema property, not by raw key string — the first stored key wins, is renamed to the schema's spelling,
    // and only then converted to its property's type. A property the schema doesn't define is kept under its
    // stored key (first one wins on a raw collision). A value that can't be converted to its property's type
    // is dropped, even if a later, convertible duplicate for the same property exists: the first stored key
    // already won the slot.
    private static ReadOnlyDictionary<string, object>? ConvertComplex(object? rawValue, ComplexAttributeType type)
    {
        var chosen = new Dictionary<AttributeCode, object?>();
        var unknown = new Dictionary<string, object?>();

        if (rawValue is JsonElement { ValueKind: JsonValueKind.Object } element)
        {
            foreach (var property in element.EnumerateObject())
            {
                AddComplexProperty(chosen, unknown, type, property.Name, property.Value);
            }
        }
        else
        {
            var normalized = rawValue is JsonElement je ? NormalizeJsonElement(je) : rawValue;
            if (normalized is not IEnumerable<KeyValuePair<string, object>> pairs)
            {
                return null;
            }

            foreach (var (key, raw) in pairs)
            {
                AddComplexProperty(chosen, unknown, type, key, raw);
            }
        }

        var result = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in unknown)
        {
            _ = result.TryAdd(key, value!);
        }

        foreach (var (canonicalKey, value) in chosen)
        {
            if (!type.TryGetProperty(canonicalKey.Value, out _, out var property))
            {
                continue;
            }

            var converted = ConvertValue(value, property.Type);
            var isExplicitNull = value is null or JsonElement { ValueKind: JsonValueKind.Null };
            if (converted is not null || isExplicitNull)
            {
                result[canonicalKey.Value] = converted!;
            }
        }

        return result.AsReadOnly();
    }

    private static void AddComplexProperty(
        Dictionary<AttributeCode, object?> chosen,
        Dictionary<string, object?> unknown,
        ComplexAttributeType type,
        string key,
        object? raw)
    {
        if (!type.TryGetProperty(key, out var canonicalKey, out _))
        {
            var subValue = raw is JsonElement je ? NormalizeJsonElement(je) : raw;
            _ = unknown.TryAdd(key, subValue);
            return;
        }

        if (!chosen.ContainsKey(canonicalKey))
        {
            chosen[canonicalKey] = raw;
        }
    }

    private static ReadOnlyCollection<object>? ConvertList(object? rawValue, ListAttributeType type)
    {
        if (rawValue is JsonElement { ValueKind: JsonValueKind.Array } arrayElement)
        {
            var resultFromJson = new List<object>();
            foreach (var item in arrayElement.EnumerateArray())
            {
                var converted = ConvertValue(item, type.ElementType);
                if (converted is not null || item.ValueKind == JsonValueKind.Null)
                {
                    resultFromJson.Add(converted!);
                }
            }
            return resultFromJson.AsReadOnly();
        }

        var value = rawValue is JsonElement je ? NormalizeJsonElement(je) : rawValue;
        if (value is not IReadOnlyList<object> items)
        {
            return null;
        }

        var result = new List<object>(items.Count);
        foreach (var item in items)
        {
            var converted = ConvertValue(item, type.ElementType);
            if (converted is not null || item is null)
            {
                result.Add(converted!);
            }
        }
        return result.AsReadOnly();
    }

    /// <summary>
    /// Converts a read-only collection of <see cref="AttributeValue"/> instances to a mutable
    /// <see cref="AttributeValueCollection"/>.
    /// </summary>
    public static AttributeValueCollection ToMutableCollection(IReadOnlyCollection<AttributeValue> attributes)
    {
        var collection = new AttributeValueCollection();
        foreach (var attr in attributes)
        {
            collection.Set(attr);
        }
        return collection;
    }

    private static AttributeValueDso.V1 ToDso(AttributeValue attribute) => new(
        attribute.Code.Value,
        attribute.UntypedValue switch
        {
            null => null,
            string s => s,
            bool b => b,
            int i => i,
            decimal d => d,
            IReadOnlyDictionary<string, object> or IReadOnlyList<object> => attribute.UntypedValue,
            DateOnly date => date.ToString("O", CultureInfo.InvariantCulture),
            DateTimeOffset dto => dto.ToString("O", CultureInfo.InvariantCulture),
            IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
            _ => attribute.UntypedValue.ToString()!
        });

    /// <summary>
    /// Converts a <see cref="JsonElement"/> to a CLR object suitable for domain use. An object with duplicate
    /// property names never throws: the last occurrence wins, the same as assigning into a
    /// <see cref="Dictionary{TKey,TValue}"/> by indexer.
    /// </summary>
    internal static object? NormalizeJsonElement(JsonElement element) =>
        element.ValueKind switch
        {
            JsonValueKind.String => element.GetString(),
            JsonValueKind.Number => element.TryGetDecimal(out var d) ? d : element.GetDouble(),
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Null => null,
            JsonValueKind.Undefined => null,
            JsonValueKind.Object => (object)BuildNormalizedObject(element).AsReadOnly(),
            JsonValueKind.Array => element.EnumerateArray()
                .Select(NormalizeJsonElement)
                .ToList()
                .AsReadOnly(),
            _ => element.GetRawText()
        };

    private static Dictionary<string, object?> BuildNormalizedObject(JsonElement element)
    {
        var result = new Dictionary<string, object?>();
        foreach (var property in element.EnumerateObject())
        {
            result[property.Name] = NormalizeJsonElement(property.Value);
        }

        return result;
    }
}
