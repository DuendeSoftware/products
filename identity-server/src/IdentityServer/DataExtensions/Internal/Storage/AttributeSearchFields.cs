// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.
#nullable enable

using Duende.Storage.Internal;
using Duende.Storage.Internal.Querying.Fields;
using Duende.Storage.Internal.Querying.SearchFields;

namespace Duende.IdentityServer.DataExtensions.Internal.Storage;

/// <summary>
/// Writes the search fields and unique keys of an entity's extended attributes, as its schema defines them:
/// a search field for each scalar inside a queryable attribute, and a unique key for each unique attribute.
/// Extended attributes are indexed under their bare attribute code, exactly like built-in fields, so the
/// field paths match what <see cref="AttributeTypeResolver.ResolveSchemaAttribute"/> resolves.
/// </summary>
internal static class AttributeSearchFields
{
    /// <summary>
    /// Adds a search field for every scalar inside every queryable attribute in <paramref name="attributes"/>.
    /// Rejects (via <paramref name="error"/>) any attribute whose top-level code collides, case-insensitively,
    /// with one of <paramref name="schemaId"/>'s built-in field names (see
    /// <see cref="ReservedBuiltInFieldNames"/>): this is the single enforcement point every write path of
    /// every entity type (configuration entities, spaces, user profiles) that stores extended attributes
    /// funnels through, so a schema stored before a name became reserved can't be used to write a value
    /// under that name.
    /// </summary>
    /// <returns><see langword="false"/> with <paramref name="error"/> set when a value can't be indexed.</returns>
    internal static bool TryAdd(
        SearchFieldsBuilder builder,
        string pathPrefix,
        SchemaId schemaId,
        IReadOnlyAttributeSchema schema,
        IEnumerable<AttributeValue> attributes,
        out string? error) =>
        TryAdd(builder, pathPrefix, schemaId, schema, attributes, out error, out _);

    /// <summary>
    /// Same as <see cref="TryAdd(SearchFieldsBuilder, string, SchemaId, IReadOnlyAttributeSchema, IEnumerable{AttributeValue}, out string?)"/>,
    /// additionally reporting the attribute code the error is about (for the reserved-name case), so a
    /// caller can point its own error shape (e.g. a validation property path) at that attribute.
    /// </summary>
    internal static bool TryAdd(
        SearchFieldsBuilder builder,
        string pathPrefix,
        SchemaId schemaId,
        IReadOnlyAttributeSchema schema,
        IEnumerable<AttributeValue> attributes,
        out string? error,
        out AttributeCode? invalidCode)
    {
        var materialized = attributes as IReadOnlyCollection<AttributeValue> ?? attributes.ToList();

        if (ReservedBuiltInFieldNames.TryFindReserved(schemaId, materialized, out var reservedCode, out var builtIn))
        {
            error = $"Attribute code '{reservedCode.Value}' can't be used: it is reserved for the built-in field '{builtIn}'.";
            invalidCode = reservedCode;
            return false;
        }

        foreach (var attribute in materialized)
        {
            if (!schema.AttributeDefinitions.TryGetValue(attribute.Code, out var definition))
            {
                continue;
            }

            if (!definition.IsQueryable)
            {
                continue;
            }

            if (!AddSearchFieldsForType(builder, pathPrefix, definition.Code.Value, definition.AttributeType, attribute.UntypedValue, itemIndex: null, out error))
            {
                invalidCode = attribute.Code;
                return false;
            }
        }

        error = null;
        invalidCode = null;
        return true;
    }

    /// <summary>
    /// Returns an error when a queryable attribute value can't be stored in the search index, or an
    /// attribute's code collides with one of <paramref name="schemaId"/>'s built-in field names; otherwise
    /// <see langword="null"/>.
    /// </summary>
    internal static string? Validate(SchemaId schemaId, IReadOnlyAttributeSchema schema, IEnumerable<AttributeValue> attributes) =>
        Validate(schemaId, schema, attributes, out _);

    /// <summary>
    /// Same as <see cref="Validate(SchemaId, IReadOnlyAttributeSchema, IEnumerable{AttributeValue})"/>,
    /// additionally reporting the attribute code the error is about.
    /// </summary>
    internal static string? Validate(SchemaId schemaId, IReadOnlyAttributeSchema schema, IEnumerable<AttributeValue> attributes, out AttributeCode? invalidCode)
    {
        _ = TryAdd(new SearchFieldsBuilder(), pathPrefix: "", schemaId, schema, attributes, out var error, out invalidCode);
        return error;
    }

    /// <summary>
    /// Builds the search fields of the extended attributes under their bare attribute code.
    /// </summary>
    /// <exception cref="ArgumentException">A value can't be indexed; validate with <see cref="Validate(SchemaId, IReadOnlyAttributeSchema, IEnumerable{AttributeValue})"/> first.</exception>
    internal static void AddExtendedAttributes(SearchFieldsBuilder builder, SchemaId schemaId, IReadOnlyAttributeSchema? schema, IEnumerable<AttributeValue> attributes)
    {
        if (schema is null)
        {
            return;
        }

        if (!TryAdd(builder, pathPrefix: "", schemaId, schema, attributes, out var error))
        {
            throw new ArgumentException(error, nameof(attributes));
        }
    }

    /// <summary>
    /// The unique keys of the unique attributes in <paramref name="attributes"/>. Skips a unique attribute
    /// whose type isn't scalar: schema registration rejects unique complex/list attributes, but a schema
    /// stored before that rule existed could still have one, and the unique-key writer formats a non-scalar
    /// value with <c>ToString()</c>, so two different lists or complex values could otherwise collide and
    /// produce a false duplicate-value error.
    /// </summary>
    /// <param name="schema">The schema whose unique attribute definitions select which values get a key.</param>
    /// <param name="attributes">The entity's extended attribute values.</param>
    /// <param name="scope">
    /// An optional scope that keeps these keys apart from the same name/value in a different scope; see
    /// <see cref="AttributeValueDskV2.Scope"/>.
    /// </param>
    internal static IEnumerable<DataStorageKey> UniqueKeys(IReadOnlyAttributeSchema? schema, IEnumerable<AttributeValue> attributes, string? scope = null)
    {
        if (schema is null)
        {
            yield break;
        }

        foreach (var attribute in attributes)
        {
            if (schema.AttributeDefinitions.TryGetValue(attribute.Code, out var definition) &&
                definition.IsUnique &&
                definition.AttributeType is ScalarAttributeType)
            {
                yield return DataStorageKey.Create(AttributeValueDskV2.Create(definition.Code, attribute.UntypedValue, IsCaseExact(definition), scope));
            }
        }
    }

    /// <summary>
    /// The unique key to look up the entity that holds <paramref name="value"/> for the unique attribute
    /// <paramref name="code"/>, or <see langword="null"/> when the schema doesn't define it as unique, it
    /// isn't a scalar attribute (a schema stored before unique non-scalar attributes were rejected could still
    /// have one; such a value never has a reliable unique key, so treat the lookup as not found), or
    /// <paramref name="value"/> can't be converted to the attribute's schema type (e.g. a non-numeric string
    /// looked up against a Decimal attribute).
    /// </summary>
    /// <param name="schema">The schema whose unique attribute definition selects whether <paramref name="code"/> gets a key.</param>
    /// <param name="code">The attribute code.</param>
    /// <param name="value">
    /// The attribute value, converted to the attribute's schema CLR type before the key is built (e.g. an
    /// <see langword="int"/> looked up against a Decimal attribute matches a stored decimal of the same
    /// numeric value), so the lookup key is formatted exactly like the key a matching stored value produces.
    /// </param>
    /// <param name="scope">
    /// An optional scope that keeps this key apart from the same name/value in a different scope; see
    /// <see cref="AttributeValueDskV2.Scope"/>.
    /// </param>
    internal static DataStorageKey? UniqueKey(IReadOnlyAttributeSchema schema, AttributeCode code, object value, string? scope = null)
    {
        if (!schema.AttributeDefinitions.TryGetValue(code, out var definition) ||
            !definition.IsUnique ||
            definition.AttributeType is not ScalarAttributeType scalarType)
        {
            return null;
        }

        // A lookup value may arrive as a different (but convertible) CLR type than the attribute's schema
        // type, e.g. an int 1 looked up against a Decimal attribute stored as 1.00m: convert first, so the
        // lookup is formatted the same canonical way as the stored key and finds it. A value that already
        // is the attribute's schema CLR type is used as-is: round-tripping it through EavMapper.CoerceLookupScalar's
        // string conversion would lose a DateTimeOffset's sub-second precision (its default ToString format
        // has only whole seconds).
        var converted = IsSchemaClrType(value, scalarType.DataType) ? value : EavMapper.CoerceLookupScalar(value, scalarType.DataType);
        if (converted is null)
        {
            return null;
        }

        return DataStorageKey.Create(AttributeValueDskV2.Create(definition.Code, converted, IsCaseExact(definition), scope));
    }

    private static bool IsSchemaClrType(object value, ScalarDataType dataType) =>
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

    private static bool IsCaseExact(AttributeDefinition definition) =>
        definition.AttributeType is ScalarAttributeType { Casing: AttributeCasing.Sensitive };

    private static bool AddSearchFieldsForType(
        SearchFieldsBuilder builder, string pathPrefix, string fieldPath, AttributeType type, object value, int? itemIndex, out string? error)
    {
        switch (type)
        {
            case ScalarAttributeType scalar:
                return AddScalarSearchField(builder, pathPrefix, fieldPath, scalar, value, itemIndex, out error);
            case ComplexAttributeType complex when value is IReadOnlyDictionary<string, object> dict:
                var propertyNames = new Dictionary<AttributeCode, string>();
                foreach (var (name, propValue) in dict)
                {
                    if (!complex.TryGetProperty(name, out var propCode, out var prop))
                    {
                        continue;
                    }

                    if (propertyNames.TryGetValue(propCode, out var existingName))
                    {
                        error = $"Invalid queryable attribute '{fieldPath}': properties '{existingName}' and '{name}' refer to the same property.";
                        return false;
                    }

                    propertyNames.Add(propCode, name);
                    if (!AddSearchFieldsForType(builder, pathPrefix, $"{fieldPath}.{propCode.Value}", prop.Type, propValue, itemIndex, out error))
                    {
                        return false;
                    }
                }
                break;
            case ListAttributeType list when value is IReadOnlyList<object> items:
                for (var i = 0; i < items.Count; i++)
                {
                    if (!AddSearchFieldsForType(builder, pathPrefix, fieldPath, list.ElementType, items[i], itemIndex: i, out error))
                    {
                        return false;
                    }
                }
                break;
        }

        error = null;
        return true;
    }

    private static bool AddScalarSearchField(
        SearchFieldsBuilder builder, string pathPrefix, string fieldPath, ScalarAttributeType scalarType, object value, int? itemIndex, out string? error)
    {
        var dataType = scalarType.DataType;
        var path = pathPrefix + fieldPath;
        switch (dataType)
        {
            case ScalarDataType.Boolean when value is bool boolValue:
                var booleanField = (BooleanField)AttributeFieldFactory.CreateField(dataType, path, itemIndex.HasValue);
                _ = itemIndex.HasValue ? builder.Add(booleanField, itemIndex.Value, boolValue) : builder.Add(booleanField, boolValue);
                break;
            case ScalarDataType.Date when value is DateOnly dateValue:
                var dateField = (DateTimeField)AttributeFieldFactory.CreateField(dataType, path, itemIndex.HasValue);
                var dto = new DateTimeOffset(dateValue.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
                _ = itemIndex.HasValue ? builder.Add(dateField, itemIndex.Value, dto) : builder.Add(dateField, dto);
                break;
            case ScalarDataType.DateTime when value is DateTimeOffset dateTimeValue:
                var dateTimeField = (DateTimeField)AttributeFieldFactory.CreateField(dataType, path, itemIndex.HasValue);
                _ = itemIndex.HasValue ? builder.Add(dateTimeField, itemIndex.Value, dateTimeValue) : builder.Add(dateTimeField, dateTimeValue);
                break;
            case ScalarDataType.Decimal when value is decimal decimalValue:
                var decimalField = (NumberField)AttributeFieldFactory.CreateField(dataType, path, itemIndex.HasValue);
                _ = itemIndex.HasValue ? builder.Add(decimalField, itemIndex.Value, decimalValue) : builder.Add(decimalField, decimalValue);
                break;
            case ScalarDataType.Integer when value is int intValue:
                var integerField = (NumberField)AttributeFieldFactory.CreateField(dataType, path, itemIndex.HasValue);
                _ = itemIndex.HasValue ? builder.Add(integerField, itemIndex.Value, intValue) : builder.Add(integerField, intValue);
                break;
            case ScalarDataType.String when value is string stringValue:
                var stringField = (StringField)AttributeFieldFactory.CreateField(dataType, path, itemIndex.HasValue, scalarType.Casing == AttributeCasing.Sensitive);
                try
                {
                    _ = itemIndex.HasValue ? builder.Add(stringField, itemIndex.Value, stringValue) : builder.Add(stringField, stringValue);
                }
                catch (ArgumentException ex) when (ex.ParamName == "value")
                {
                    error = $"Invalid queryable attribute '{fieldPath}': String values must be non-empty, contain no U+0000 character, and be at most 500 UTF-16 code units long (actual length: {stringValue.Length}).";
                    return false;
                }
                break;
        }

        error = null;
        return true;
    }
}
