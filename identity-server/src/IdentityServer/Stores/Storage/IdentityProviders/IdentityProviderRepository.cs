// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.IdentityServer.Admin.IdentityProviders;
using Duende.IdentityServer.DataExtensions;
using Duende.IdentityServer.DataExtensions.Internal.Storage;
using Duende.IdentityServer.Internal;
using Duende.Storage;
using Duende.Storage.Internal;
using Duende.Storage.Internal.Operations;
using Duende.Storage.Internal.Querying;
using Duende.Storage.Internal.Querying.Expressions;
using Duende.Storage.Internal.Querying.Fields;
using Duende.Storage.Internal.Querying.SearchFields;
using Duende.Storage.Internal.Querying.Sorting;
using Duende.Storage.Internal.Pagination;

namespace Duende.IdentityServer.Stores.Storage.IdentityProviders;

/// <summary>
/// The kind of outcome from creating or updating an identity provider.
/// </summary>
internal enum IdentityProviderBatchOutcomeKind
{
    Success,
    AlreadyExists,
    KeyConflict,
    UnexpectedVersion,
    DoesNotExist,

    /// <summary>
    /// Create or update failed: a unique extended attribute value is already held by another identity
    /// provider of the same type. Reported instead of <see cref="AlreadyExists"/> or
    /// <see cref="KeyConflict"/> when both could apply. See <see cref="IdentityProviderBatchOutcome.Error"/>.
    /// </summary>
    AttributeConflict
}

/// <summary>
/// The outcome of a create or update operation, carrying the error when <see cref="Kind"/> is
/// <see cref="IdentityProviderBatchOutcomeKind.AttributeConflict"/>.
/// </summary>
internal readonly record struct IdentityProviderBatchOutcome(IdentityProviderBatchOutcomeKind Kind, Models.StorageError? Error = null)
{
    public static readonly IdentityProviderBatchOutcome Success = new(IdentityProviderBatchOutcomeKind.Success);
}

#pragma warning disable CA1812 // Avoid uninstantiated internal classes
internal sealed class IdentityProviderRepository(IPartitionedStorageFactory partitionedStorageFactory, ISchemaStore schemaStore)
{
    private Task<IPartitionedStorage> GetPartitionedStorage(Ct ct) => partitionedStorageFactory.GetPartitionedStorageAsync(DataCategoryName.Configuration, ct);

    internal enum Keys
    {
        Scheme = 1
    }

    private static class Fields
    {
        public static readonly StringField Scheme = new(IdentityProviderQueryFields.Scheme);
        public static readonly StringField DisplayName = new(IdentityProviderQueryFields.DisplayName);
        public static readonly BooleanField Enabled = new(IdentityProviderQueryFields.Enabled);
        public static readonly StringField Type = new(IdentityProviderQueryFields.Type);
    }

    // The built-in search field names BuildSearchFields below writes, next to an identity provider's
    // extended attributes. Read by ReservedBuiltInFieldNames so a schema attribute can't collide with one
    // of them. Shared by every idp:* schema id, whatever the provider type.
    internal static readonly IReadOnlyCollection<string> ReservedFieldNames =
    [
        IdentityProviderQueryFields.Scheme, IdentityProviderQueryFields.DisplayName, IdentityProviderQueryFields.Enabled, IdentityProviderQueryFields.Type,
    ];

    internal static readonly AdminQueryModel<IdentityProviderSortField> QueryModel = new(
        "identity provider",
        new Dictionary<string, Field>
        {
            [IdentityProviderQueryFields.Scheme] = Fields.Scheme,
            [IdentityProviderQueryFields.DisplayName] = Fields.DisplayName,
            [IdentityProviderQueryFields.Enabled] = Fields.Enabled,
            [IdentityProviderQueryFields.Type] = Fields.Type,
        },
        field => field switch
        {
            IdentityProviderSortField.Scheme => Fields.Scheme,
            IdentityProviderSortField.DisplayName => Fields.DisplayName,
            IdentityProviderSortField.Enabled => Fields.Enabled,
            IdentityProviderSortField.Type => Fields.Type,
            IdentityProviderSortField.Created => SystemFields.CreatedAtField,
            IdentityProviderSortField.LastUpdated => SystemFields.LastUpdatedAtField,
            _ => throw new ArgumentOutOfRangeException(nameof(field), field, "Unknown sort field")
        });

    /// <summary>
    /// Extended attributes of identity providers can only be used when the query states a provider type:
    /// each type has its own schema, keyed under <see cref="Stores.Storage.SchemaIdExtensions.BuildIdentityProviderId"/>.
    /// </summary>
    private const string NoSchemaReason =
        "Extended attributes of identity providers can only be used when the query states a provider type: call QueryAsync(type, request, ct).";

    private Task<IReadOnlyAttributeSchema> GetSchemaOfTypeAsync(string type, Ct ct) => schemaStore.GetAsync(SchemaId.BuildIdentityProviderId(type), ct);

    private static List<DataStorageKey> BuildKeys(IdentityProviderDso.V1 dso, IReadOnlyAttributeSchema schema) =>
        [DataStorageKey.Create(IdentityProviderSchemeDskV1.Create(dso.Scheme)), .. ExtendedAttributeStorage.UniqueKeys(dso.ExtendedAttributeValues, schema, scope: dso.Type)];

    internal async Task<IdentityProviderBatchOutcome> CreateAsync(UuidV7 id, IdentityProviderDso.V1 dso, Ct ct)
    {
        var schema = await GetSchemaOfTypeAsync(dso.Type, ct);
        var partitionedStorage = await GetPartitionedStorage(ct);
        var result = await partitionedStorage.CreateAsync(
            id,
            dso,
            BuildKeys(dso, schema),
            BuildSearchFields(dso, schema),
            Expiration.NoExpiration,
            [],
            ct);

        var outcome = result switch
        {
            CreateResult.Success => IdentityProviderBatchOutcome.Success,
            CreateResult.AlreadyExists => new IdentityProviderBatchOutcome(IdentityProviderBatchOutcomeKind.AlreadyExists),
            _ => new IdentityProviderBatchOutcome(IdentityProviderBatchOutcomeKind.KeyConflict)
        };

        return await WithAttributeConflictAsync(outcome, partitionedStorage, id.Value, dso.ExtendedAttributeValues, schema, dso.Type, ct);
    }

    internal async Task<(IdentityProviderDso.V1 Dso, int Version, EntityTimestamps Timestamps)?> TryReadByIdAsync(Guid id, Ct ct)
    {
        var partitionedStorage = await GetPartitionedStorage(ct);
        var result = await partitionedStorage.TryReadAsync(IdentityProviderDso.EntityType, UuidV7.From(id), ct);
        return result.Found ? (IdentityProviderDso.ToCurrent(result.Dso), result.Version.Value, EntityTimestamps.From(result)) : null;
    }

    internal async Task<(IdentityProviderDso.V1 Dso, int Version, EntityTimestamps Timestamps)?> TryReadBySchemeAsync(string scheme, Ct ct)
    {
        var partitionedStorage = await GetPartitionedStorage(ct);
        var result = await partitionedStorage.TryReadAsync(
            IdentityProviderDso.EntityType,
            DataStorageKey.Create(IdentityProviderSchemeDskV1.Create(scheme)),
            ct);
        return result.Found ? (IdentityProviderDso.ToCurrent(result.Dso), result.Version.Value, EntityTimestamps.From(result)) : null;
    }

    /// <summary>
    /// Reads the identity provider of <paramref name="type"/> that holds <paramref name="value"/> for the
    /// unique extended attribute <paramref name="code"/>, or <see langword="null"/> when none does or the
    /// type's schema doesn't define the attribute as unique.
    /// </summary>
    /// <remarks>
    /// Unique attribute keys are scoped per provider type (case-insensitive), so two providers of different
    /// types may hold the same unique attribute value; the stored <c>Type</c> is also checked, as defense in
    /// depth against a key collision across types.
    /// </remarks>
    internal async Task<(IdentityProviderDso.V1 Dso, int Version, EntityTimestamps Timestamps)?> TryReadByAttributeAsync(string type, AttributeCode code, object value, Ct ct)
    {
        var schema = await GetSchemaOfTypeAsync(type, ct);
        if (DataExtensions.Internal.Storage.AttributeSearchFields.UniqueKey(schema, code, value, scope: type) is not { } key)
        {
            return null;
        }

        var partitionedStorage = await GetPartitionedStorage(ct);
        var result = await partitionedStorage.TryReadAsync(IdentityProviderDso.EntityType, key, ct);
        if (!result.Found)
        {
            return null;
        }

        var dso = IdentityProviderDso.ToCurrent(result.Dso);
        return string.Equals(dso.Type, type, StringComparison.OrdinalIgnoreCase) ? (dso, result.Version.Value, EntityTimestamps.From(result)) : null;
    }

    internal async Task<IdentityProviderBatchOutcome> UpdateAsync(UuidV7 id, IdentityProviderDso.V1 dso, int expectedVersion, Ct ct)
    {
        var schema = await GetSchemaOfTypeAsync(dso.Type, ct);
        var partitionedStorage = await GetPartitionedStorage(ct);
        var result = await partitionedStorage.UpdateAsync(
            id,
            dso,
            expectedVersion,
            BuildKeys(dso, schema),
            BuildSearchFields(dso, schema),
            expiration: Expiration.NoExpiration,
            outboxEvents: [],
            ct);

        var outcome = result switch
        {
            UpdateResult.Success => IdentityProviderBatchOutcome.Success,
            UpdateResult.UnexpectedVersion => new IdentityProviderBatchOutcome(IdentityProviderBatchOutcomeKind.UnexpectedVersion),
            UpdateResult.DoesNotExist => new IdentityProviderBatchOutcome(IdentityProviderBatchOutcomeKind.DoesNotExist),
            _ => new IdentityProviderBatchOutcome(IdentityProviderBatchOutcomeKind.KeyConflict)
        };

        return await WithAttributeConflictAsync(outcome, partitionedStorage, id.Value, dso.ExtendedAttributeValues, schema, dso.Type, ct);
    }

    internal async Task<DeleteResult> DeleteAsync(Guid id, Ct ct) =>
        await (await GetPartitionedStorage(ct)).DeleteAsync(IdentityProviderDso.EntityType, UuidV7.From(id), [], ct);

    /// <summary>
    /// Queries identity providers. When <paramref name="providerType"/> is <see langword="null"/>, only built-in
    /// fields can be used in <paramref name="filterBy"/>'s expression or in <paramref name="sortBy"/>'s
    /// attribute sort, because extended attributes live in a schema per provider type. When
    /// <paramref name="providerType"/> is given, the result is further restricted to providers of that type, and
    /// the expression/sort may use that type's schema (idp:{providerType}), which may be empty when the
    /// type has no registered schema.
    /// </summary>
    internal async Task<QueryResult<(IdentityProviderDso.V1 Dso, EntityTimestamps Timestamps)>> QueryAsync(
        string? providerType,
        Models.FilterBy<IdentityProviderFilter>? filterBy,
        Models.SortBy<IdentityProviderSortField>? sortBy,
        DataRange? range,
        Ct ct)
    {
        var schema = providerType is null ? null : await GetSchemaOfTypeAsync(providerType, ct);

        IQueryExpression filter;
        if (filterBy?.SearchExpressionValue is { } expression)
        {
            filter = QueryModel.TranslateExpression(expression, schema, NoSchemaReason, noSchemaInvalidReason: Models.InvalidQueryReason.SchemaTypeRequired);
        }
        else
        {
            filter = BuildFilter(filterBy?.FilterValue);
        }

        if (providerType is not null)
        {
            filter = filter is IQueryFilterExpression existing ? Fields.Type.Equals(providerType).And(existing) : Fields.Type.Equals(providerType);
        }

        var sort = QueryModel.ResolveSort(sortBy, schema, new SortParameter(Fields.Scheme), NoSchemaReason, noSchemaInvalidReason: Models.InvalidQueryReason.SchemaTypeRequired);
        range ??= DataRange.FromPage(1, DataRangeSize.Default);

        var partitionedStorage = await GetPartitionedStorage(ct);
        var result = await partitionedStorage.QueryAsync(
            IdentityProviderDso.EntityType,
            filter,
            sort,
            range,
            ct);

        return result.ConvertTo(e => (IdentityProviderDso.ToCurrent(e.Value), EntityTimestamps.From(e)));
    }

    // Internal (not private) so ReservedBuiltInFieldNamesTests can walk every path this writes and assert
    // ReservedBuiltInFieldNames.IdentityProvider covers it.
    internal static SearchFieldCollection BuildSearchFields(IdentityProviderDso.V1 dso, IReadOnlyAttributeSchema schema)
    {
        var builder = new SearchFieldsBuilder()
            .Add(Fields.Scheme, dso.Scheme)
            .Add(Fields.Enabled, dso.Enabled)
            .Add(Fields.Type, dso.Type);

        if (dso.DisplayName is not null)
        {
            _ = builder.Add(Fields.DisplayName, dso.DisplayName);
        }

        return builder.AddExtendedAttributes(SchemaId.BuildIdentityProviderId(dso.Type), dso.ExtendedAttributeValues, schema).Build();
    }

    /// <summary>
    /// When <paramref name="outcome"/> is <see cref="IdentityProviderBatchOutcomeKind.AlreadyExists"/> or
    /// <see cref="IdentityProviderBatchOutcomeKind.KeyConflict"/> (the provider's own key, e.g. its scheme,
    /// already indexes a key held by another provider), checks whether the conflict is actually on one of
    /// the provider's unique extended attributes, and if so, reports that conflict instead: it names the
    /// attribute, which the generic "already exists" error doesn't.
    /// </summary>
    private static async Task<IdentityProviderBatchOutcome> WithAttributeConflictAsync(
        IdentityProviderBatchOutcome outcome,
        IPartitionedStorage partitionedStorage,
        Guid ownId,
        IReadOnlyList<AttributeValueDso.V1>? extendedAttributeValues,
        IReadOnlyAttributeSchema schema,
        string type,
        Ct ct)
    {
        if (outcome.Kind is not (IdentityProviderBatchOutcomeKind.AlreadyExists or IdentityProviderBatchOutcomeKind.KeyConflict))
        {
            return outcome;
        }

        var conflict = await ExtendedAttributeStorage.FindUniqueConflictAsync(
            partitionedStorage, IdentityProviderDso.EntityType, ownId, extendedAttributeValues, schema, ct, scope: type);
        return conflict is null ? outcome : new IdentityProviderBatchOutcome(IdentityProviderBatchOutcomeKind.AttributeConflict, conflict);
    }

    private static IQueryExpression BuildFilter(IdentityProviderFilter? filter)
    {
        if (filter is null)
        {
            return AllExpression.Instance;
        }

        var expressions = new List<IQueryFilterExpression>();

        if (!string.IsNullOrWhiteSpace(filter.Scheme))
        {
            expressions.Add(Fields.Scheme.Contains(filter.Scheme));
        }

        if (!string.IsNullOrWhiteSpace(filter.DisplayName))
        {
            expressions.Add(Fields.DisplayName.Contains(filter.DisplayName));
        }

        if (filter.Enabled.HasValue)
        {
            expressions.Add(Fields.Enabled.Equals(filter.Enabled.Value));
        }

        if (!string.IsNullOrWhiteSpace(filter.Type))
        {
            expressions.Add(Fields.Type.Contains(filter.Type));
        }

        if (expressions.Count == 0)
        {
            return AllExpression.Instance;
        }

        if (expressions.Count == 1)
        {
            return expressions[0];
        }

        var result = expressions[0];
        for (var i = 1; i < expressions.Count; i++)
        {
            result = result.And(expressions[i]);
        }

        return result;
    }
}
