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
    /// The result of <see cref="ConvertStored"/>: the values that complied with the schema, and the stored
    /// paths of the values that were skipped because they no longer do. Known paths use the schema spelling;
    /// a stored name that isn't a valid <see cref="AttributeCode"/> is reported as <c>&lt;invalid-name&gt;</c>.
    /// Never contains a value or path for a stored null, at any level: a null has nothing to leave out.
    /// </summary>
    public readonly record struct ConvertedAttributes(IReadOnlyList<AttributeValue> Values, IReadOnlyList<string> InvalidPaths);

    private const string InvalidNamePlaceholder = "<invalid-name>";

    /// <summary>
    /// Serializes attribute values to a list of DSO entries, after checking every value complies with
    /// <paramref name="schema"/> (<see cref="AttributeValueCompliance.GetErrors"/>): no undefined code, no
    /// duplicate code, no CLR type mismatch at any depth, and no null at any level. Date and DateTime values
    /// are written with <see cref="AttributeDateFormats.Format(DateOnly)"/> at every level, replacing the
    /// culture-dependent "O" format and System.Text.Json's own formatting of nested values. Empty input
    /// returns an empty list, even with a null schema. A null schema with values, or any compliance error,
    /// throws <see cref="InvalidOperationException"/>: callers validate first, so this is a defensive guard.
    /// </summary>
    public static IReadOnlyList<AttributeValueDso.V1> ToDsoList(IReadOnlyAttributeSchema? schema, IEnumerable<AttributeValue> attributes)
    {
        ArgumentNullException.ThrowIfNull(attributes);

        var attributeList = attributes as IReadOnlyCollection<AttributeValue> ?? [.. attributes];
        if (attributeList.Count == 0)
        {
            return [];
        }

        if (schema is null)
        {
            throw new InvalidOperationException(
                "Cannot write attribute values without a schema. Validate the values against a schema first.");
        }

        var errors = AttributeValueCompliance.GetErrors(schema, attributeList);
        if (errors.Count > 0)
        {
            throw new InvalidOperationException(
                $"The attribute values do not comply with the schema: {string.Join("; ", errors)}");
        }

        return [.. attributeList.Select(ToDso)];
    }

    /// <summary>
    /// Converts DSO entries to attribute values using <paramref name="schema"/> to determine each
    /// attribute's type, strictly: a value that doesn't comply with its schema type, at any depth, is left
    /// out, and so is every nested property or list element the schema doesn't define, and every DSO entry
    /// the schema doesn't define. A stored null, at any level, is left out too, but never reported: no value
    /// is lost. When two or more stored entries resolve to the same schema code (letter-case differences,
    /// or a genuine duplicate name), the first one wins the slot, even if its own value doesn't comply and
    /// nothing is added for it; every later entry for that code is skipped and reported, the same rule
    /// <see cref="ConvertComplexStrict"/> applies to a folded nested key.
    /// <see cref="ConvertedAttributes.InvalidPaths"/> lists every other value left out, in stored
    /// order, by its path (<c>code</c>, <c>code.prop</c>, <c>code[2]</c>, <c>code[2].prop</c>, and so on).
    /// With no schema, returns no values and no paths.
    /// </summary>
    public static ConvertedAttributes ConvertStored(IReadOnlyList<AttributeValueDso.V1>? dsos, IReadOnlyAttributeSchema? schema)
    {
        if (schema is null || dsos is null || dsos.Count == 0)
        {
            return new ConvertedAttributes([], []);
        }

        var values = new List<AttributeValue>();
        var invalidPaths = new List<string>();
        var claimedCodes = new HashSet<AttributeCode>();

        foreach (var dso in dsos)
        {
            AttributeDefinition? definition = null;
            if (AttributeCode.TryCreate(dso.Name, out var code))
            {
                _ = schema.AttributeDefinitions.TryGetValue(code, out definition);
            }

            if (definition is null)
            {
                if (!IsStoredNull(dso.Value))
                {
                    invalidPaths.Add(FormatStoredName(dso.Name));
                }

                continue;
            }

            var path = definition.Code.Value;

            // A later stored entry that resolves to an already-claimed definition code (letter-case
            // differences, or a genuine duplicate name) is skipped and reported at that code's path: the
            // first stored entry already won the slot, the same rule ConvertComplexStrict applies to a
            // folded nested key, even when the first entry's own value is itself a stored null or doesn't
            // comply and nothing was added for it.
            if (!claimedCodes.Add(definition.Code))
            {
                invalidPaths.Add(path);
                continue;
            }

            if (IsStoredNull(dso.Value))
            {
                continue;
            }

            var (isNull, converted) = ConvertNode(dso.Value, definition.AttributeType, path, topLevel: true, invalidPaths);
            if (!isNull && converted is not null)
            {
                values.Add(ToAttributeValue(definition.Code, converted));
            }
        }

        return new ConvertedAttributes(values, invalidPaths);
    }

    /// <summary>
    /// Whether <paramref name="rawValue"/> is a stored null, which has nothing to leave out.
    /// </summary>
    private static bool IsStoredNull(object? rawValue) =>
        rawValue is null or JsonElement { ValueKind: JsonValueKind.Null or JsonValueKind.Undefined };

    /// <summary>
    /// Writes a stored name for a log path: the schema spelling when the schema defines it, otherwise the
    /// stored text as is when it's a valid <see cref="AttributeCode"/>, otherwise <c>&lt;invalid-name&gt;</c>
    /// (a stored name can't put arbitrary text into logs).
    /// </summary>
    private static string FormatStoredName(string name) =>
        AttributeCode.TryCreate(name, out var code) ? code.Value : InvalidNamePlaceholder;

    /// <summary>
    /// Converts a single node (an attribute's whole value, a complex property or a list element) at
    /// <paramref name="path"/>. Returns <c>(true, null)</c> for a stored null (skipped, not reported), or
    /// <c>(false, value)</c> otherwise; the returned value is <see langword="null"/> when the node
    /// doesn't comply, and <paramref name="invalidPaths"/> already has <paramref name="path"/> added for it
    /// (or, for a nested path, whatever more specific path the failure happened at).
    /// </summary>
    private static (bool IsNull, object? Value) ConvertNode(
        object? rawValue, AttributeType type, string path, bool topLevel, List<string> invalidPaths)
    {
        if (IsStoredNull(rawValue))
        {
            return (true, null);
        }

        switch (type)
        {
            case ScalarAttributeType scalar:
                var scalarResult = ConvertScalarStrict(rawValue!, scalar.DataType, topLevel);
                if (scalarResult is null)
                {
                    invalidPaths.Add(path);
                }

                return (false, scalarResult);

            case ComplexAttributeType complex:
                return (false, ConvertComplexStrict(rawValue, complex, path, invalidPaths));

            case ListAttributeType list:
                return (false, ConvertListStrict(rawValue, list, path, invalidPaths));

            default:
                invalidPaths.Add(path);
                return (false, null);
        }
    }

    /// <summary>
    /// Converts a scalar value, strictly, per the schema-compliant stored-form rules: a JSON representation
    /// or a canonical string at any depth, and additionally the User Management 1.0.0 legacy forms when
    /// <paramref name="topLevel"/> is <see langword="true"/>. A value already of the schema's CLR type is
    /// accepted as is. Never throws, never rounds: a value that doesn't comply returns <see langword="null"/>.
    /// </summary>
    private static object? ConvertScalarStrict(object rawValue, ScalarDataType dataType, bool topLevel)
    {
        switch (dataType)
        {
            case ScalarDataType.Boolean when rawValue is bool boolValue:
                return boolValue;
            case ScalarDataType.Date when rawValue is DateOnly dateValue:
                return dateValue;
            case ScalarDataType.DateTime when rawValue is DateTimeOffset dateTimeValue:
                return dateTimeValue;
            case ScalarDataType.Decimal when rawValue is decimal decimalValue:
                return decimalValue;
            case ScalarDataType.Integer when rawValue is int intValue:
                return intValue;
            case ScalarDataType.String when rawValue is string stringValue:
                return stringValue;
        }

        if (rawValue is JsonElement { ValueKind: JsonValueKind.True or JsonValueKind.False } boolElement)
        {
            var value = boolElement.ValueKind == JsonValueKind.True;
            return dataType switch
            {
                ScalarDataType.Boolean => value,
                ScalarDataType.String => value ? "true" : "false",
                _ => null
            };
        }

        if (rawValue is JsonElement { ValueKind: JsonValueKind.Number } numberElement)
        {
            return ConvertNumericText(numberElement.GetRawText(), dataType);
        }

        if (rawValue is JsonElement { ValueKind: JsonValueKind.String } stringElement)
        {
            return ConvertScalarText(stringElement.GetString()!, dataType, topLevel);
        }

        if (rawValue is string clrText)
        {
            return ConvertScalarText(clrText, dataType, topLevel);
        }

        // Anything else (a dictionary or list under a scalar, a double, a CLR value of the wrong schema
        // type, and so on) doesn't comply.
        return null;
    }

    private static object? ConvertNumericText(string text, ScalarDataType dataType) =>
        dataType switch
        {
            ScalarDataType.Integer => TryParseIntegerText(text, out var intValue) ? intValue : null,
            ScalarDataType.Decimal => TryParseDecimalText(text, out var decimalValue) ? decimalValue : null,
            ScalarDataType.String => TryParseDecimalText(text, out var stringDecimalValue)
                ? stringDecimalValue.ToString(CultureInfo.InvariantCulture)
                : null,
            _ => null
        };

    private static object? ConvertScalarText(string text, ScalarDataType dataType, bool topLevel) =>
        dataType switch
        {
            ScalarDataType.Boolean => text switch
            {
                "true" => true,
                "false" => false,
                "True" when topLevel => true,
                "False" when topLevel => false,
                _ => null
            },
            ScalarDataType.Integer => TryParseIntegerText(text, out var intValue) ? intValue : null,
            ScalarDataType.Decimal => TryParseDecimalText(text, out var decimalValue) ? decimalValue : null,
            ScalarDataType.String => text,
            ScalarDataType.Date => AttributeDateFormats.TryParseDate(text, out var date)
                ? date
                : topLevel && AttributeDateFormats.TryParseLegacyTopLevelDate(text, out var legacyDate)
                    ? legacyDate
                    : null,
            ScalarDataType.DateTime => AttributeDateFormats.TryParseDateTime(text, out var dateTime)
                ? dateTime
                : topLevel && AttributeDateFormats.TryParseLegacyTopLevelDateTime(text, out var legacyDateTime)
                    ? legacyDateTime
                    : null,
            _ => null
        };

    /// <summary>
    /// Whether <paramref name="text"/> matches the Integer stored-form rule: an optional leading minus, then
    /// either a single <c>0</c> or a non-zero digit followed by digits, with no leading zeros, in
    /// <see cref="int"/> range.
    /// </summary>
    private static bool TryParseIntegerText(string text, out int value)
    {
        value = 0;
        if (text.Length == 0)
        {
            return false;
        }

        var i = 0;
        if (text[0] == '-')
        {
            i = 1;
        }

        if (i >= text.Length)
        {
            return false;
        }

        if (text[i] == '0')
        {
            if (i + 1 != text.Length)
            {
                return false;
            }
        }
        else
        {
            if (text[i] is < '1' or > '9')
            {
                return false;
            }

            for (var j = i + 1; j < text.Length; j++)
            {
                if (text[j] is < '0' or > '9')
                {
                    return false;
                }
            }
        }

        return int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);
    }

    /// <summary>
    /// Whether <paramref name="text"/> matches the Decimal stored-form rule: it parses (invariant, a leading
    /// sign and a decimal point only, no thousands separator and no exponent) and the parsed value's own
    /// invariant text equals <paramref name="text"/> exactly. The round-trip check rejects anything decimal
    /// can't represent exactly, including a fraction long enough to lose precision.
    /// </summary>
    private static bool TryParseDecimalText(string text, out decimal value)
    {
        value = 0m;
        const NumberStyles styles = NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint;
        if (!decimal.TryParse(text, styles, CultureInfo.InvariantCulture, out var parsed))
        {
            return false;
        }

        if (!string.Equals(parsed.ToString(CultureInfo.InvariantCulture), text, StringComparison.Ordinal))
        {
            return false;
        }

        value = parsed;
        return true;
    }

    // Builds the nested dictionary with a case-insensitive comparer, matching how consumers (schema lookups,
    // SCIM path resolution) compare property names. Walks a JsonElement's properties directly instead of
    // normalizing it into a plain dictionary first (which would collapse a duplicate JSON property name by
    // last-value-wins before this method could apply its own rule), so every stored representation, including
    // genuine duplicate keys, reaches the same resolution rule: a collision between two stored keys that fold
    // to the same schema property (letter-case differences, or duplicate JSON property names) is resolved by
    // schema property, not by raw key string: the first stored key wins, is renamed to the schema's spelling,
    // and only then converted to its property's type. A later key that folds to an already-chosen property is
    // skipped and reported at its property's path. A property the schema doesn't define is reported by its
    // stored name. A value that doesn't comply with its property's type is reported too, even if a later,
    // compliant duplicate for the same property exists: the first stored key already won the slot.
    private static ReadOnlyDictionary<string, object>? ConvertComplexStrict(
        object? rawValue, ComplexAttributeType type, string path, List<string> invalidPaths)
    {
        List<(string RawKey, object? Raw)> pairs;
        if (rawValue is JsonElement { ValueKind: JsonValueKind.Object } element)
        {
            pairs = [.. element.EnumerateObject().Select(p => (p.Name, (object?)p.Value))];
        }
        else if (rawValue is IReadOnlyDictionary<string, object> dict)
        {
            pairs = [.. dict.Select(kv => (kv.Key, (object?)kv.Value))];
        }
        else
        {
            invalidPaths.Add(path);
            return null;
        }

        var chosen = new Dictionary<AttributeCode, object?>();
        foreach (var (rawKey, raw) in pairs)
        {
            if (!type.TryGetProperty(rawKey, out var canonicalKey, out _))
            {
                invalidPaths.Add($"{path}.{FormatStoredName(rawKey)}");
                continue;
            }

            if (chosen.ContainsKey(canonicalKey))
            {
                invalidPaths.Add($"{path}.{canonicalKey.Value}");
                continue;
            }

            chosen[canonicalKey] = raw;
        }

        var result = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        foreach (var (canonicalKey, raw) in chosen)
        {
            _ = type.TryGetProperty(canonicalKey.Value, out _, out var property);
            var propertyPath = $"{path}.{canonicalKey.Value}";
            var (isNull, converted) = ConvertNode(raw, property.Type, propertyPath, topLevel: false, invalidPaths);
            if (!isNull && converted is not null)
            {
                result[canonicalKey.Value] = converted;
            }
        }

        return result.AsReadOnly();
    }

    private static ReadOnlyCollection<object>? ConvertListStrict(
        object? rawValue, ListAttributeType type, string path, List<string> invalidPaths)
    {
        List<object?> items;
        if (rawValue is JsonElement { ValueKind: JsonValueKind.Array } arrayElement)
        {
            items = [.. arrayElement.EnumerateArray().Select(e => (object?)e)];
        }
        else if (rawValue is IReadOnlyList<object> list)
        {
            items = [.. list];
        }
        else
        {
            invalidPaths.Add(path);
            return null;
        }

        var result = new List<object>(items.Count);
        for (var i = 0; i < items.Count; i++)
        {
            var elementPath = $"{path}[{i}]";
            var (isNull, converted) = ConvertNode(items[i], type.ElementType, elementPath, topLevel: false, invalidPaths);
            if (!isNull && converted is not null)
            {
                result.Add(converted);
            }
        }

        return result.AsReadOnly();
    }

    private static AttributeValue ToAttributeValue(AttributeCode code, object converted) =>
        converted switch
        {
            bool boolValue => AttributeValue.Load(code, boolValue),
            DateOnly dateValue => AttributeValue.Load(code, dateValue),
            DateTimeOffset dateTimeValue => AttributeValue.Load(code, dateTimeValue),
            decimal decimalValue => AttributeValue.Load(code, decimalValue),
            int intValue => AttributeValue.Load(code, intValue),
            string stringValue => AttributeValue.Load(code, stringValue),
            IReadOnlyDictionary<string, object> dict => AttributeValue.Load(code, dict),
            IReadOnlyList<object> list => AttributeValue.Load(code, list),
            _ => throw new InvalidOperationException($"Unexpected converted value type: {converted.GetType()}.")
        };

    /// <summary>
    /// Converts a raw stored or lookup scalar value to the CLR representation its schema <paramref name="dataType"/>
    /// expects, leniently: a value already of the schema CLR type is used as is, a <see cref="JsonElement"/>
    /// is normalized first, a numeric CLR value is coerced across types (including truncating a whole
    /// decimal or double into range for Integer), and any other representation falls back to invariant
    /// string parsing. A Date or DateTime string is parsed as input (<see cref="AttributeDateFormats.TryParseDate"/>,
    /// <see cref="AttributeDateFormats.TryParseInputDateTime"/>): a DateTime without an offset is read as UTC,
    /// never the server's local offset. Used only for lookup values, by <see cref="AttributeSearchFields.UniqueKey"/>:
    /// stored values are read strictly, through <see cref="ConvertStored"/>.
    /// </summary>
    internal static object? CoerceLookupScalar(object? rawValue, ScalarDataType dataType)
    {
        var value = rawValue is JsonElement je ? NormalizeJsonElement(je) : rawValue;
        if (value is null || value is IReadOnlyDictionary<string, object> or IReadOnlyList<object>)
        {
            return null;
        }

        // A number the stored JSON holds beyond decimal range only reaches here as a double, and rendering it
        // as text would change it ("Infinity", "1E+30"), so it doesn't fit a string.
        if (value is double && dataType == ScalarDataType.String)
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

        if (value is string text)
        {
            return dataType switch
            {
                ScalarDataType.Boolean => bool.TryParse(text, out var boolValue) ? boolValue : null,
                ScalarDataType.Date => AttributeDateFormats.TryParseDate(text, out var dateValue) ? dateValue : null,
                ScalarDataType.DateTime => AttributeDateFormats.TryParseInputDateTime(text, out var dateTimeValue) ? dateTimeValue : null,
                ScalarDataType.Decimal => decimal.TryParse(text, CultureInfo.InvariantCulture, out var decimalValue) ? decimalValue : null,
                ScalarDataType.Integer => int.TryParse(text, CultureInfo.InvariantCulture, out var intValue) ? intValue : null,
                ScalarDataType.String => text,
                _ => throw new InvalidOperationException($"Unknown scalar data type: {dataType}")
            };
        }

        // Fall back to invariant string parsing for other representations (e.g. an IFormattable CLR value).
        var stringValue = value is IFormattable f ? f.ToString(null, CultureInfo.InvariantCulture) : value.ToString();
        if (stringValue is null)
        {
            return null;
        }

        return dataType switch
        {
            ScalarDataType.Boolean => bool.TryParse(stringValue, out var boolValue) ? boolValue : null,
            ScalarDataType.Date => AttributeDateFormats.TryParseDate(stringValue, out var dateValue) ? dateValue : null,
            ScalarDataType.DateTime => AttributeDateFormats.TryParseInputDateTime(stringValue, out var dateTimeValue) ? dateTimeValue : null,
            ScalarDataType.Decimal => decimal.TryParse(stringValue, CultureInfo.InvariantCulture, out var decimalValue) ? decimalValue : null,
            ScalarDataType.Integer => int.TryParse(stringValue, CultureInfo.InvariantCulture, out var intValue) ? intValue : null,
            ScalarDataType.String => stringValue,
            _ => throw new InvalidOperationException($"Unknown scalar data type: {dataType}")
        };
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
        FormatStoredValue(attribute.UntypedValue));

    /// <summary>
    /// Formats a value for storage, replacing every <see cref="DateOnly"/> and <see cref="DateTimeOffset"/>,
    /// at any depth, with <see cref="AttributeDateFormats.Format(DateOnly)"/> text, so the stored text no longer
    /// depends on System.Text.Json's own formatting of nested values. Every other value is written as
    /// before: a scalar as its native CLR type, a complex or list value as a copied tree with its leaves
    /// formatted the same way.
    /// </summary>
    private static object? FormatStoredValue(object? value) =>
        value switch
        {
            null => null,
            string s => s,
            bool b => b,
            int i => i,
            decimal d => d,
            DateOnly date => AttributeDateFormats.Format(date),
            DateTimeOffset dto => AttributeDateFormats.Format(dto),
            IReadOnlyDictionary<string, object> dict => FormatStoredDictionary(dict),
            IReadOnlyList<object> list => FormatStoredList(list),
            IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString()!
        };

    private static ReadOnlyDictionary<string, object> FormatStoredDictionary(IReadOnlyDictionary<string, object> dict)
    {
        var result = new Dictionary<string, object>(dict.Count, StringComparer.Ordinal);
        foreach (var (key, value) in dict)
        {
            if (FormatStoredValue(value) is { } formatted)
            {
                result[key] = formatted;
            }
        }

        return result.AsReadOnly();
    }

    private static ReadOnlyCollection<object> FormatStoredList(IReadOnlyList<object> list)
    {
        var result = new List<object>(list.Count);
        foreach (var item in list)
        {
            if (FormatStoredValue(item) is { } formatted)
            {
                result.Add(formatted);
            }
        }

        return result.AsReadOnly();
    }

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
