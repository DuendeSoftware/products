// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.
#nullable enable

namespace Duende.IdentityServer.DataExtensions.Internal;

/// <summary>
/// The single compliance check for an <see cref="AttributeValue"/> against an
/// <see cref="IReadOnlyAttributeSchema"/>: every code must be defined, each used only once, the CLR type must
/// match exactly, and nothing may be null at any level (a top-level value, a nested property value, or a
/// list element). Used by <see cref="AttributeValueCollection"/>'s <c>Set</c>, <c>TrySet</c> and
/// <c>TryValidateAgainst</c>, by <c>UserProfileRepository.ValidateAttributes</c>, and by
/// <see cref="Storage.EavMapper.ToDsoList"/>.
/// </summary>
/// <remarks>
/// This type is for usage by Duende Software products, is not supported for end user consumption,
/// and is not subject to semantic versioning rules.
/// </remarks>
internal static class AttributeValueCompliance
{
    /// <summary>
    /// Checks every attribute in <paramref name="attributes"/> against <paramref name="schema"/>: an
    /// undefined code, a code used more than once, an <see cref="AttributeValue{T}"/> of the wrong CLR type
    /// for its definition, a null <see cref="AttributeValue.UntypedValue"/>, and, for Complex and List, at
    /// any depth, an unknown property, two keys that fold to the same property, a null property value, a
    /// null list element, and a CLR type that isn't exactly the schema's. Messages contain names and type
    /// names, never values.
    /// </summary>
    public static IReadOnlyList<string> GetErrors(IReadOnlyAttributeSchema schema, IEnumerable<AttributeValue> attributes)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(attributes);

        var errors = new List<string>();
        var seen = new HashSet<AttributeCode>();

        foreach (var attribute in attributes)
        {
            if (!seen.Add(attribute.Code))
            {
                errors.Add($"The attributes contain more than one attribute named '{attribute.Code}'.");
                continue;
            }

            if (!schema.AttributeDefinitions.TryGetValue(attribute.Code, out var definition))
            {
                errors.Add($"Attribute '{attribute.Code}' is not defined in the schema.");
                continue;
            }

            if (!AttributeTypeMatchesValue(definition, attribute))
            {
                var expected = ExpectedTypeName(definition);
                errors.Add($"Attribute '{attribute.Code}' type mismatch: expected '{expected}'.");
                continue;
            }

            if (attribute.UntypedValue is null)
            {
                errors.Add($"Attribute '{attribute.Code}' has a null value.");
                continue;
            }

            switch (definition.AttributeType)
            {
                case ComplexAttributeType complexType when attribute.UntypedValue is IReadOnlyDictionary<string, object> dict:
                    CollectComplexValueErrors(attribute.Code, dict, complexType, errors);
                    break;
                case ListAttributeType listType when attribute.UntypedValue is IReadOnlyList<object> list:
                    CollectListValueErrors(attribute.Code, list, listType, errors);
                    break;
            }
        }

        return errors;
    }

    /// <summary>
    /// Checks the nested properties and list elements of a complex or list attribute value against its
    /// definition, the same way <see cref="GetErrors"/> does for one attribute. A null nested property
    /// value or list element is always an error.
    /// </summary>
    internal static IReadOnlyList<string> GetNestedErrors(AttributeDefinition definition, AttributeValue attribute)
    {
        var errors = new List<string>();
        switch (definition.AttributeType)
        {
            case ComplexAttributeType complexType when attribute.UntypedValue is IReadOnlyDictionary<string, object> dict:
                CollectComplexValueErrors(attribute.Code, dict, complexType, errors);
                break;
            case ListAttributeType listType when attribute.UntypedValue is IReadOnlyList<object> list:
                CollectListValueErrors(attribute.Code, list, listType, errors);
                break;
        }

        return errors;
    }

    internal static void TryCollectComplexErrors(AttributeCode code, IReadOnlyDictionary<string, object> value, IReadOnlyAttributeSchema schema, List<string> errors)
    {
        if (!schema.AttributeDefinitions.TryGetValue(code, out var definition))
        {
            errors.Add($"Attribute '{code}' is not defined in the schema.");
            return;
        }

        if (definition.AttributeType is not ComplexAttributeType complexType)
        {
            errors.Add($"Attribute '{code}' is not a complex type.");
            return;
        }

        CollectComplexValueErrors(code, value, complexType, errors);
    }

    internal static void TryCollectListErrors(AttributeCode code, IReadOnlyList<object> value, IReadOnlyAttributeSchema schema, List<string> errors)
    {
        if (!schema.AttributeDefinitions.TryGetValue(code, out var definition))
        {
            errors.Add($"Attribute '{code}' is not defined in the schema.");
            return;
        }

        if (definition.AttributeType is not ListAttributeType listType)
        {
            errors.Add($"Attribute '{code}' is not a list type.");
            return;
        }

        CollectListValueErrors(code, value, listType, errors);
    }

    private static void CollectComplexValueErrors(AttributeCode code, IReadOnlyDictionary<string, object> value, ComplexAttributeType complexType, List<string> errors)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var (key, propValue) in value)
        {
            if (!complexType.TryGetProperty(key, out var canonicalKey, out var prop))
            {
                errors.Add($"Property '{key}' is not defined in complex attribute '{code}'.");
                continue;
            }

            if (!seen.Add(canonicalKey.Value))
            {
                errors.Add($"Property '{canonicalKey.Value}' in attribute '{code}' is set by more than one key.");
                continue;
            }

            var expectedType = GetExpectedTypeName(prop.Type);

            if (propValue is null)
            {
                errors.Add($"Property '{key}' in attribute '{code}' expects type '{expectedType}' but got 'null'.");
                continue;
            }

            if (!ValidateValueAgainstType(propValue, prop.Type))
            {
                var actualType = propValue.GetType().Name;
                errors.Add($"Property '{key}' in attribute '{code}' expects type '{expectedType}' but got '{actualType}'.");
            }
            else
            {
                CollectNestedDuplicateKeyErrors($"{code}.{canonicalKey.Value}", propValue, prop.Type, errors);
            }
        }
    }

    private static void CollectNestedDuplicateKeyErrors(string path, object value, AttributeType type, List<string> errors)
    {
        switch (type)
        {
            case ComplexAttributeType complexType when value is IReadOnlyDictionary<string, object> dict:
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var (key, propValue) in dict)
                {
                    if (!complexType.TryGetProperty(key, out var canonicalKey, out var prop))
                    {
                        continue;
                    }

                    if (!seen.Add(canonicalKey.Value))
                    {
                        errors.Add($"Property '{canonicalKey.Value}' in attribute '{path}' is set by more than one key.");
                        continue;
                    }

                    CollectNestedDuplicateKeyErrors($"{path}.{canonicalKey.Value}", propValue, prop.Type, errors);
                }

                break;
            case ListAttributeType listType when value is IReadOnlyList<object> list:
                for (var i = 0; i < list.Count; i++)
                {
                    CollectNestedDuplicateKeyErrors($"{path}[{i}]", list[i], listType.ElementType, errors);
                }

                break;
        }
    }

    private static void CollectListValueErrors(AttributeCode code, IReadOnlyList<object> value, ListAttributeType listType, List<string> errors)
    {
        for (var i = 0; i < value.Count; i++)
        {
            var element = value[i];

            if (listType.ElementType is ComplexAttributeType complexElementType)
            {
                if (element is null)
                {
                    errors.Add($"Element at index {i} in list attribute '{code}' expects type 'Complex' but got 'null'.");
                }
                else if (element is IReadOnlyDictionary<string, object> dict)
                {
                    var before = errors.Count;
                    CollectComplexValueErrors(code, dict, complexElementType, errors);
                    // Prefix element-level context to any errors added
                    for (var j = before; j < errors.Count; j++)
                    {
                        errors[j] = $"Element at index {i}: {errors[j]}";
                    }
                }
                else
                {
                    var actualType = element.GetType().Name;
                    errors.Add($"Element at index {i} in list attribute '{code}' expects type 'Complex' but got '{actualType}'.");
                }
            }
            else if (element is null)
            {
                var expectedType = GetExpectedTypeName(listType.ElementType);
                errors.Add($"Element at index {i} in list attribute '{code}' expects type '{expectedType}' but got 'null'.");
            }
            else if (!ValidateValueAgainstType(element, listType.ElementType))
            {
                var expectedType = GetExpectedTypeName(listType.ElementType);
                var actualType = element.GetType().Name;
                errors.Add($"Element at index {i} in list attribute '{code}' expects type '{expectedType}' but got '{actualType}'.");
            }
        }
    }

    private static string GetExpectedTypeName(AttributeType type) =>
        type switch
        {
            ScalarAttributeType scalar => scalar.DataType.ToString(),
            ComplexAttributeType => "Complex",
            ListAttributeType => "List",
            _ => type.GetType().Name
        };

    private static string ExpectedTypeName(AttributeDefinition definition) =>
        definition.AttributeType is ScalarAttributeType s ? s.DataType.ToString() : definition.AttributeType.GetType().Name;

    private static bool ValidateValueAgainstType(object? value, AttributeType type) =>
        value is not null &&
        type switch
        {
            ScalarAttributeType scalar => ValidateScalarValue(value, scalar.DataType),
            ComplexAttributeType complexType => value is IReadOnlyDictionary<string, object> dict && ValidateComplexValue(dict, complexType),
            ListAttributeType listType => value is IReadOnlyList<object> list && list.All(el => ValidateValueAgainstType(el, listType.ElementType)),
            _ => false
        };

    private static bool ValidateComplexValue(IReadOnlyDictionary<string, object> value, ComplexAttributeType complexType)
    {
        foreach (var (key, propValue) in value)
        {
            if (!complexType.TryGetProperty(key, out _, out var prop))
            {
                return false;
            }

            if (!ValidateValueAgainstType(propValue, prop.Type))
            {
                return false;
            }
        }

        return true;
    }

    private static bool ValidateScalarValue(object value, ScalarDataType dataType) =>
        dataType switch
        {
            ScalarDataType.Boolean => value is bool,
            ScalarDataType.Date => value is DateOnly,
            ScalarDataType.DateTime => value is DateTimeOffset,
            ScalarDataType.Decimal => value is decimal,
            ScalarDataType.Integer => value is int,
            ScalarDataType.String => value is string,
            _ => false
        };

    internal static bool AttributeTypeMatchesValue(AttributeDefinition definition, AttributeValue attribute) =>
        definition.AttributeType switch
        {
            ScalarAttributeType scalar => scalar.DataType switch
            {
                ScalarDataType.Boolean => attribute is AttributeValue<bool>,
                ScalarDataType.Date => attribute is AttributeValue<DateOnly>,
                ScalarDataType.DateTime => attribute is AttributeValue<DateTimeOffset>,
                ScalarDataType.Decimal => attribute is AttributeValue<decimal>,
                ScalarDataType.Integer => attribute is AttributeValue<int>,
                ScalarDataType.String => attribute is AttributeValue<string>,
                _ => false
            },
            ComplexAttributeType => attribute is AttributeValue<IReadOnlyDictionary<string, object>>,
            ListAttributeType => attribute is AttributeValue<IReadOnlyList<object>>,
            _ => false
        };
}
