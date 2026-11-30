// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using System.Text.Json;
using Duende.IdentityServer.DataExtensions;
using Duende.IdentityServer.DataExtensions.Internal;
using Duende.UserManagement.Scim.Internal.Endpoints.Users;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Duende.UserManagement.Scim.Internal;

/// <summary>
/// Maps SCIM request bodies to domain objects.
/// </summary>
internal static class ScimRequestMapper
{

    // Known top-level SCIM fields that are not schema attributes
    private static readonly HashSet<string> KnownTopLevelFields =
        new(StringComparer.OrdinalIgnoreCase)
        {
            "schemas", "id", "externalid", "username", "meta", "password", "groups", "active"
        };

    /// <summary>
    /// Result of mapping a SCIM user request to domain attributes.
    /// </summary>
    internal sealed class MappingResult
    {
        private MappingResult() { }

        internal bool IsSuccess { get; private set; }
        internal string? ErrorDetail { get; private set; }
        internal string? ErrorScimType { get; private set; }
        internal ValidatedAttributeValueCollection? Attributes { get; private set; }
        internal string? Password { get; private set; }

        /// <summary>
        /// The requested active state, taken from the native "active" attribute. Null means the
        /// request omitted it; the caller then applies the active-by-default convention.
        /// </summary>
        internal bool? IsActive { get; private set; }

        internal static MappingResult Success(
            ValidatedAttributeValueCollection attributes,
            string? password,
            bool? isActive) =>
            new() { IsSuccess = true, Attributes = attributes, Password = password, IsActive = isActive };
        internal static MappingResult Failure(string detail) =>
            new() { IsSuccess = false, ErrorDetail = detail };

        internal static MappingResult Failure(string detail, string scimType) =>
            new() { IsSuccess = false, ErrorDetail = detail, ErrorScimType = scimType };
    }

    /// <summary>
    /// Maps a <see cref="ScimUserRequest"/> to domain objects.
    /// Returns an error result if validation fails or attributes cannot be mapped.
    /// </summary>
    internal static MappingResult Map(ScimUserRequest request, IReadOnlyAttributeSchema? schema, ILogger? logger = null)
    {
        logger ??= NullLogger.Instance;

        // Build the attribute collection
        var collection = schema is not null
            ? new AttributeValueCollection(schema)
            : new AttributeValueCollection(AttributeSchemaFactory.Empty);

        LogUndefinedAttributes(request, schema, logger);

        var userName = request.UserName;
        if (userName is not null)
        {
            if (schema is null)
            {
                return MappingResult.Failure(
                    "userName is not defined in the schema.",
                    ScimConstants.ErrorTypes.InvalidValue);
            }

            if (AttributeCode.TryCreate(ScimConstants.UserNameAttributeName, out var userNameCode))
            {
                if (schema.AttributeDefinitions.TryGetValue(userNameCode, out var userNameDef))
                {
                    if (!userNameDef.IsUnique)
                    {
                        return MappingResult.Failure(
                            "userName attribute must be configured as unique.",
                            ScimConstants.ErrorTypes.InvalidValue);
                    }

                    collection.Set(userNameDef.Code, userName);
                    logger.ScimAttributeMapped(LogLevel.Trace, ScimConstants.Attributes.UserName, userNameDef.Code);
                }
                else
                {
                    return MappingResult.Failure(
                        "userName is not defined in the schema.",
                        ScimConstants.ErrorTypes.InvalidValue);
                }
            }
        }

        var externalId = request.ExternalId;
        if (externalId is not null)
        {
            if (schema is null
                || !AttributeCode.TryCreate(ScimConstants.ExternalIdAttributeName, out var extIdName)
                || !schema.AttributeDefinitions.TryGetValue(extIdName, out var extIdDefinition))
            {
                return MappingResult.Failure(
                    "externalId is not defined in the schema.",
                    ScimConstants.ErrorTypes.InvalidValue);
            }

            collection.Set(extIdDefinition.Code, externalId);
            logger.ScimAttributeMapped(LogLevel.Trace, ScimConstants.Attributes.ExternalId, extIdDefinition.Code);
        }

        // Native "active" state: not a profile attribute, extracted here instead of mapped below.
        bool? isActive = null;
        if (request.AdditionalAttributes is not null)
        {
            var activeEntry = request.AdditionalAttributes
                .FirstOrDefault(kvp => string.Equals(kvp.Key, "active", StringComparison.OrdinalIgnoreCase));
            if (activeEntry.Key is not null)
            {
                if (activeEntry.Value.ValueKind == JsonValueKind.Null)
                {
                    // RFC 7643 §2.5: "null" makes the attribute unassigned; the caller applies
                    // the active-by-default convention, same as when the request omits it.
                    isActive = null;
                }
                else if (!TryParseLenientBoolean(activeEntry.Value, out var parsedActive))
                {
                    return MappingResult.Failure(
                        "active must be a boolean value.",
                        ScimConstants.ErrorTypes.InvalidValue);
                }
                else
                {
                    isActive = parsedActive;
                }
            }
        }

        // Map additional JSON attributes to schema attributes
        if (request.AdditionalAttributes is not null && schema is not null)
        {
            foreach (var kvp in request.AdditionalAttributes)
            {
                // Skip known top-level fields
                if (KnownTopLevelFields.Contains(kvp.Key))
                {
                    logger.ScimAttributeIgnored(LogLevel.Trace, kvp.Key, "read-only or reserved SCIM attribute");
                    continue;
                }

                // AttributeCode trims, so a padded name would otherwise be stored under the name it was padded from.
                var nameHasWhitespace = kvp.Key.Any(char.IsWhiteSpace);
                if (nameHasWhitespace || !AttributeCode.TryCreate(kvp.Key, out var attrName))
                {
                    return MappingResult.Failure(
                        $"Unknown or invalid attribute name: '{kvp.Key}'.",
                        ScimConstants.ErrorTypes.InvalidValue);
                }

                if (!schema.AttributeDefinitions.TryGetValue(attrName, out var definition))
                {
                    return MappingResult.Failure(
                        $"Attribute '{kvp.Key}' is not defined in the schema.",
                        ScimConstants.ErrorTypes.InvalidValue);
                }

                var mapResult = MapJsonElement(kvp.Value, definition, definition, collection);
                if (mapResult is not null)
                {
                    return mapResult;
                }

                logger.ScimAttributeMapped(LogLevel.Trace, kvp.Key, attrName);
            }
        }
        else if (request.AdditionalAttributes is not null && schema is null)
        {
            // No schema registered; extra attributes not allowed
            var firstUnknown = request.AdditionalAttributes.Keys
                .FirstOrDefault(k => !KnownTopLevelFields.Contains(k));

            if (firstUnknown is not null)
            {
                return MappingResult.Failure(
                    $"Attribute '{firstUnknown}' is not defined in the schema.",
                    ScimConstants.ErrorTypes.InvalidValue);
            }
        }

        return MappingResult.Success(collection.Validate(), request.Password, isActive);
    }

    private static void LogUndefinedAttributes(
        ScimUserRequest request,
        IReadOnlyAttributeSchema? schema,
        ILogger logger)
    {
        if (!logger.IsEnabled(LogLevel.Information))
        {
            return;
        }

        List<string> undefinedAttributes = [];

        if (request.UserName is not null &&
            (schema is null ||
                !AttributeCode.TryCreate(ScimConstants.UserNameAttributeName, out var userNameCode) ||
                !schema.AttributeDefinitions.ContainsKey(userNameCode)))
        {
            undefinedAttributes.Add(ScimConstants.Attributes.UserName);
        }

        if (request.ExternalId is not null &&
            (schema is null ||
                !AttributeCode.TryCreate(ScimConstants.ExternalIdAttributeName, out var externalIdCode) ||
                !schema.AttributeDefinitions.ContainsKey(externalIdCode)))
        {
            undefinedAttributes.Add(ScimConstants.Attributes.ExternalId);
        }

        if (request.AdditionalAttributes is not null)
        {
            foreach (var attributeName in request.AdditionalAttributes.Keys)
            {
                if (KnownTopLevelFields.Contains(attributeName))
                {
                    continue;
                }

                if (schema is null ||
                    !AttributeCode.TryCreate(attributeName, out var attributeCode) ||
                    !schema.AttributeDefinitions.ContainsKey(attributeCode))
                {
                    undefinedAttributes.Add(attributeName);
                }
            }
        }

        if (undefinedAttributes.Count > 0)
        {
            logger.ScimUndefinedAttributes(LogLevel.Information, string.Join(", ", undefinedAttributes));
        }
    }

    private static MappingResult? MapJsonElement(
        JsonElement element,
        AttributeDefinition definition,
        AttributeCode attrCode,
        AttributeValueCollection collection)
    {
        try
        {
            var set = TrySetJsonElement(element, definition, attrCode, collection);
            if (!set)
            {
                return MappingResult.Failure(
                    $"Invalid value type for attribute '{attrCode}': expected {definition.AttributeType.GetType().Name}.",
                    ScimConstants.ErrorTypes.InvalidValue);
            }
        }
        catch (ArgumentException)
        {
            return MappingResult.Failure(
                $"Invalid value for attribute '{attrCode}'.",
                ScimConstants.ErrorTypes.InvalidValue);
        }

        return null; // no error
    }

    /// <summary>
    /// Sets a <see cref="JsonElement"/> value on <paramref name="collection"/> for the given attribute.
    /// Returns false if the element's JSON value kind does not match the expected type.
    /// </summary>
    /// <exception cref="ArgumentException">Thrown when the collection rejects the value.</exception>
    internal static bool TrySetJsonElement(
        JsonElement element,
        AttributeDefinition definition,
        AttributeCode attrCode,
        AttributeValueCollection collection)
    {
        switch (definition.AttributeType)
        {
            case ComplexAttributeType complexType:
                if (element.ValueKind != JsonValueKind.Object)
                {
                    return false;
                }
                var dict = ConvertComplexJsonToDict(element, complexType);
                if (dict is null)
                {
                    return false;
                }
                collection.Set(attrCode, (IReadOnlyDictionary<string, object>)dict);
                return true;

            case ListAttributeType listType:
                if (element.ValueKind != JsonValueKind.Array)
                {
                    return false;
                }
                var list = ConvertListJsonToList(element, listType);
                if (list is null)
                {
                    return false;
                }
                collection.Set(attrCode, (IReadOnlyList<object>)list);
                return true;

            case ScalarAttributeType scalarType:
                return TrySetScalarJsonElement(element, scalarType.DataType, attrCode, collection);

            default:
                return false;
        }
    }

    private static bool TrySetScalarJsonElement(
        JsonElement element,
        ScalarDataType dataType,
        AttributeCode attrCode,
        AttributeValueCollection collection)
    {
        switch (dataType)
        {
            case ScalarDataType.Boolean when TryParseLenientBoolean(element, out var boolValue):
                collection.Set(attrCode, boolValue);
                return true;
            case ScalarDataType.Integer when element.ValueKind == JsonValueKind.Number:
                if (!element.TryGetInt32(out var i))
                {
                    return false;
                }
                collection.Set(attrCode, i);
                return true;
            case ScalarDataType.Decimal when element.ValueKind == JsonValueKind.Number:
                if (!element.TryGetDecimal(out var dec))
                {
                    return false;
                }
                collection.Set(attrCode, dec);
                return true;
            case ScalarDataType.String when element.ValueKind == JsonValueKind.String:
                collection.Set(attrCode, element.GetString()!);
                return true;
            case ScalarDataType.Date when element.ValueKind == JsonValueKind.String:
                if (!DateOnly.TryParse(element.GetString(), out var d))
                {
                    return false;
                }
                collection.Set(attrCode, d);
                return true;
            case ScalarDataType.DateTime when element.ValueKind == JsonValueKind.String:
                if (!DateTimeOffset.TryParse(element.GetString(), out var dt))
                {
                    return false;
                }
                collection.Set(attrCode, dt);
                return true;
            default:
                return false;
        }
    }

    /// <summary>
    /// Converts a JSON object element to a <see cref="Dictionary{TKey,TValue}"/> for a <see cref="ComplexAttributeType"/>.
    /// Property names are compared case-insensitively. Returns null on type mismatch.
    /// </summary>
    private static Dictionary<string, object>? ConvertComplexJsonToDict(
        JsonElement element,
        ComplexAttributeType complexType)
    {
        var result = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);

        foreach (var prop in element.EnumerateObject())
        {
            if (!complexType.TryGetProperty(prop.Name, out var canonicalKey, out var complexProp))
            {
                // Unknown sub-property — return null to signal type mismatch (triggers 400)
                return null;
            }

            var converted = ConvertJsonValueByType(prop.Value, complexProp.Type);
            if (converted is null)
            {
                return null;
            }

            result[canonicalKey!.Value] = converted;
        }

        return result;
    }

    /// <summary>
    /// Converts a JSON array element to a <see cref="List{T}"/> for a <see cref="ListAttributeType"/>.
    /// Returns null on element type mismatch.
    /// </summary>
    private static List<object>? ConvertListJsonToList(
        JsonElement element,
        ListAttributeType listType)
    {
        var result = new List<object>();

        foreach (var item in element.EnumerateArray())
        {
            var converted = ConvertJsonValueByType(item, listType.ElementType);
            if (converted is null)
            {
                return null;
            }

            result.Add(converted);
        }

        return result;
    }

    /// <summary>
    /// Converts a <see cref="JsonElement"/> to the CLR value appropriate for the given <see cref="AttributeType"/>.
    /// Returns null on type mismatch.
    /// </summary>
    internal static object? ConvertJsonValueByType(JsonElement element, AttributeType attributeType) =>
        attributeType switch
        {
            ComplexAttributeType complexType when element.ValueKind == JsonValueKind.Object =>
                ConvertComplexJsonToDict(element, complexType),

            ListAttributeType listType when element.ValueKind == JsonValueKind.Array =>
                ConvertListJsonToList(element, listType),

            ScalarAttributeType scalarType => ConvertScalarJsonValue(element, scalarType.DataType),

            _ => null
        };

    private static object? ConvertScalarJsonValue(JsonElement element, ScalarDataType dataType) =>
        dataType switch
        {
            ScalarDataType.Boolean when TryParseLenientBoolean(element, out var boolValue) => (object)boolValue,
            ScalarDataType.Integer when element.ValueKind == JsonValueKind.Number =>
                element.TryGetInt32(out var i) ? (object)i : null,
            ScalarDataType.Decimal when element.ValueKind == JsonValueKind.Number =>
                element.TryGetDecimal(out var dec) ? (object)dec : null,
            ScalarDataType.String when element.ValueKind == JsonValueKind.String => element.GetString()!,
            ScalarDataType.Date when element.ValueKind == JsonValueKind.String =>
                DateOnly.TryParse(element.GetString(), out var d) ? (object)d : null,
            ScalarDataType.DateTime when element.ValueKind == JsonValueKind.String =>
                DateTimeOffset.TryParse(element.GetString(), out var dt) ? (object)dt : null,
            _ => null
        };

    /// <summary>
    /// Parses a boolean value from a <see cref="JsonElement"/>, accepting both a native JSON
    /// boolean and a JSON string containing "true"/"false". Some SCIM clients serialize boolean
    /// sub-attributes such as "primary" as JSON strings rather than JSON literals. String parsing
    /// delegates to <see cref="bool.TryParse(string?, out bool)"/>, so it is deliberately as
    /// lenient as that method: it accepts any casing (e.g. "TRUE") and leading/trailing whitespace
    /// (e.g. " true "). Any other string is rejected.
    /// </summary>
    internal static bool TryParseLenientBoolean(JsonElement element, out bool value)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.True:
                value = true;
                return true;
            case JsonValueKind.False:
                value = false;
                return true;
            case JsonValueKind.String when bool.TryParse(element.GetString(), out var parsed):
                value = parsed;
                return true;
            default:
                value = false;
                return false;
        }
    }
}
