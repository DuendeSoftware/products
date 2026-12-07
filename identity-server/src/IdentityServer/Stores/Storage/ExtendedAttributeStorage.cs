// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.IdentityServer.DataExtensions;
using Duende.IdentityServer.DataExtensions.Internal.Storage;
using Duende.IdentityServer.Models;
using Duende.Storage.Internal;
using Duende.Storage.Internal.Querying.SearchFields;

namespace Duende.IdentityServer.Stores.Storage;

/// <summary>
/// Indexes and enforces the extended attributes of configuration entities: queryable attributes become
/// search fields under their bare attribute code, unique attributes become unique keys of the entity type.
/// </summary>
internal static class ExtendedAttributeStorage
{
    /// <summary>
    /// The typed values of the extended attributes stored on a DSO, under <paramref name="schema"/>.
    /// Values the schema doesn't define are skipped.
    /// </summary>
    internal static IReadOnlyList<AttributeValue> ToValues(IReadOnlyList<AttributeValueDso.V1>? values, IReadOnlyAttributeSchema schema) =>
        values is null or { Count: 0 } ? [] : AttributeValueReader.ReadSilently(values, schema).Values;

    /// <summary>
    /// Adds the search fields of the queryable extended attributes to <paramref name="builder"/>.
    /// </summary>
    internal static SearchFieldsBuilder AddExtendedAttributes(
        this SearchFieldsBuilder builder, SchemaId schemaId, IReadOnlyList<AttributeValueDso.V1>? values, IReadOnlyAttributeSchema schema)
    {
        AttributeSearchFields.AddExtendedAttributes(builder, schemaId, schema, ToValues(values, schema));
        return builder;
    }

    /// <summary>
    /// The unique keys of the unique extended attributes.
    /// </summary>
    /// <param name="values">The DSO's extended attribute values.</param>
    /// <param name="schema">The schema whose unique attribute definitions select which values get a key.</param>
    /// <param name="scope">An optional scope; see <see cref="AttributeSearchFields.UniqueKeys"/>.</param>
    internal static IEnumerable<DataStorageKey> UniqueKeys(IReadOnlyList<AttributeValueDso.V1>? values, IReadOnlyAttributeSchema schema, string? scope = null) =>
        AttributeSearchFields.UniqueKeys(schema, ToValues(values, schema), scope);

    /// <summary>
    /// Returns the error to report when one of the unique extended attributes is already held by another
    /// entity of <paramref name="entityType"/>, or <see langword="null"/> when none is.
    /// Used to tell an attribute conflict apart from a conflict on the entity's own key after a
    /// <c>KeyConflict</c> outcome.
    /// </summary>
    /// <param name="storage">The storage to look up the conflicting entity in.</param>
    /// <param name="entityType">The entity type the unique keys index.</param>
    /// <param name="ownId">The id of the entity being created or updated, excluded from the conflict check.</param>
    /// <param name="values">The DSO's extended attribute values.</param>
    /// <param name="schema">The schema whose unique attribute definitions select which values are checked.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <param name="scope">An optional scope; see <see cref="AttributeSearchFields.UniqueKey"/>.</param>
    internal static async Task<StorageError?> FindUniqueConflictAsync(
        IPartitionedStorage storage,
        EntityType entityType,
        Guid ownId,
        IReadOnlyList<AttributeValueDso.V1>? values,
        IReadOnlyAttributeSchema schema,
        Ct ct,
        string? scope = null)
    {
        foreach (var attribute in ToValues(values, schema))
        {
            if (!schema.AttributeDefinitions.TryGetValue(attribute.Code, out var definition))
            {
                continue;
            }

            if (AttributeSearchFields.UniqueKey(schema, attribute.Code, attribute.UntypedValue, scope) is not { } key)
            {
                continue;
            }

            var holder = await storage.TryReadAsync(entityType, key, ct);
            if (holder.Found && holder.Id != ownId)
            {
                return StorageError.DuplicateValue(
                    $"ExtendedProperties.{definition.Code.Value}", AttributeValueDskV2.FormatValue(attribute.UntypedValue));
            }
        }

        return null;
    }

    /// <summary>
    /// Validates that every queryable extended attribute value can be stored in the search index, and that
    /// no attribute's top-level code collides with one of <paramref name="schemaId"/>'s built-in field names
    /// (see <see cref="ReservedBuiltInFieldNames"/>).
    /// </summary>
    internal static StorageError? ValidateIndexable(SchemaId schemaId, IReadOnlyAttributeSchema schema, IEnumerable<AttributeValue> attributes)
    {
        var materialized = attributes as IReadOnlyCollection<AttributeValue> ?? attributes.ToList();

        if (AttributeSearchFields.Validate(schemaId, schema, materialized, out var invalidCode) is not { } error)
        {
            return null;
        }

        return StorageError.ValidationFailed(
            error,
            invalidCode is { } code ? $"ExtendedProperties.{code.Value}" : "ExtendedProperties");
    }
}
