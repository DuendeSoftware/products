// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.IdentityServer.Admin.IdentityResources;
using Duende.IdentityServer.DataExtensions;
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

namespace Duende.IdentityServer.Stores.Storage.IdentityResources;

#pragma warning disable CA1812 // Avoid uninstantiated internal classes
internal sealed class IdentityResourceRepository(IPartitionedStorageFactory partitionedStorageFactory, ISchemaStore schemaStore)
{
    private Task<IPartitionedStorage> GetPartitionedStorage(Ct ct) => partitionedStorageFactory.GetPartitionedStorageAsync(DataCategoryName.Configuration, ct);

    internal enum Keys
    {
        Name = 1
    }

    // The identity resource's id, not a public query field: no admin filter/sort can name it, but it's
    // still written next to extended attributes, so it's reserved against schema attribute collisions.
    internal static class InternalFieldNames
    {
        public const string Id = "id";
    }

    internal static class Fields
    {
        public static readonly StringField Name = new(IdentityResourceQueryFields.Name);
        public static readonly BooleanField Enabled = new(IdentityResourceQueryFields.Enabled);
        public static readonly GuidField Id = new(InternalFieldNames.Id);
    }

    // The built-in search field names BuildSearchFields below writes, next to an identity resource's
    // extended attributes. Read by ReservedBuiltInFieldNames so a schema attribute can't collide with one
    // of them.
    internal static readonly IReadOnlyCollection<string> ReservedFieldNames =
    [
        IdentityResourceQueryFields.Name, IdentityResourceQueryFields.Enabled, InternalFieldNames.Id,
    ];

    internal static readonly AdminQueryModel<IdentityResourceSortField> QueryModel = new(
        "identity resource",
        new Dictionary<string, Field>
        {
            [IdentityResourceQueryFields.Name] = Fields.Name,
            [IdentityResourceQueryFields.Enabled] = Fields.Enabled,
        },
        field => field switch
        {
            IdentityResourceSortField.Name => Fields.Name,
            IdentityResourceSortField.Enabled => Fields.Enabled,
            IdentityResourceSortField.Created => SystemFields.CreatedAtField,
            IdentityResourceSortField.LastUpdated => SystemFields.LastUpdatedAtField,
            _ => throw new ArgumentOutOfRangeException(nameof(field), field, "Unknown sort field")
        });

    private Task<IReadOnlyAttributeSchema> GetSchemaAsync(Ct ct) => schemaStore.GetAsync(SchemaId.IdentityResource, ct);

    private static List<DataStorageKey> BuildKeys(IdentityResourceDso.V1 dso, IReadOnlyAttributeSchema schema) =>
        [DataStorageKey.Create(IdentityResourceNameDskV1.Create(dso.Name)), .. ExtendedAttributeStorage.UniqueKeys(dso.ExtendedAttributeValues, schema)];

    internal async Task<ScopeNameBatchOutcome> CreateAsync(UuidV7 id, IdentityResourceDso.V1 dso, Ct ct)
    {
        var schema = await GetSchemaAsync(ct);
        var operations = new List<IStorageOperation>
        {
            CreateOperation.For(
                id,
                dso,
                BuildKeys(dso, schema),
                BuildSearchFields(dso, schema),
                Expiration.NoExpiration),
            ScopeNameRepository.CreateGuardOperation(id, dso.Name)
        };

        var partitionedStorage = await GetPartitionedStorage(ct);
        var batchResult = await partitionedStorage.ExecuteBatchAsync(operations, [], ct);
        var outcome = ScopeNameRepository.MapBatchOutcome(operations, batchResult);
        return await ScopeNameRepository.WithAttributeConflictAsync(outcome, partitionedStorage, IdentityResourceDso.EntityType, id.Value, dso.ExtendedAttributeValues, schema, ct);
    }

    internal async Task<(IdentityResourceDso.V1 Dso, int Version, EntityTimestamps Timestamps)?> TryReadByIdAsync(Guid id, Ct ct)
    {
        var partitionedStorage = await GetPartitionedStorage(ct);
        var result = await partitionedStorage.TryReadAsync(IdentityResourceDso.EntityType, UuidV7.From(id), ct);
        return result.Found ? (IdentityResourceDso.ToCurrent(result.Dso), result.Version.Value, EntityTimestamps.From(result)) : null;
    }

    internal async Task<(IdentityResourceDso.V1 Dso, int Version, EntityTimestamps Timestamps)?> TryReadByNameAsync(string name, Ct ct)
    {
        var partitionedStorage = await GetPartitionedStorage(ct);
        var result = await partitionedStorage.TryReadAsync(
            IdentityResourceDso.EntityType,
            DataStorageKey.Create(IdentityResourceNameDskV1.Create(name)),
            ct);
        return result.Found ? (IdentityResourceDso.ToCurrent(result.Dso), result.Version.Value, EntityTimestamps.From(result)) : null;
    }

    /// <summary>
    /// Reads the identity resource that holds <paramref name="value"/> for the unique extended attribute
    /// <paramref name="code"/>, or <see langword="null"/> when none does or the schema doesn't define the
    /// attribute as unique.
    /// </summary>
    internal async Task<(IdentityResourceDso.V1 Dso, int Version, EntityTimestamps Timestamps)?> TryReadByAttributeAsync(AttributeCode code, object value, Ct ct)
    {
        var schema = await GetSchemaAsync(ct);
        if (DataExtensions.Internal.Storage.AttributeSearchFields.UniqueKey(schema, code, value) is not { } key)
        {
            return null;
        }

        var partitionedStorage = await GetPartitionedStorage(ct);
        var result = await partitionedStorage.TryReadAsync(IdentityResourceDso.EntityType, key, ct);
        return result.Found ? (IdentityResourceDso.ToCurrent(result.Dso), result.Version.Value, EntityTimestamps.From(result)) : null;
    }

    internal async Task<ScopeNameBatchOutcome> UpdateAsync(UuidV7 id, IdentityResourceDso.V1 dso, int expectedVersion, string previousName, Ct ct)
    {
        var schema = await GetSchemaAsync(ct);
        var operations = new List<IStorageOperation>
        {
            UpdateOperation.For(
                id,
                dso,
                expectedVersion,
                BuildKeys(dso, schema),
                BuildSearchFields(dso, schema),
                Expiration.NoExpiration)
        };

        if (!string.Equals(previousName, dso.Name, StringComparison.Ordinal))
        {
            // Delete by ID, not by the old name key: a row saved before the guard existed has no guard
            // of its own, so deleting by the old name's key could remove a guard the other kind
            // legitimately holds for that name. Deleting by this entity's own ID only ever removes its
            // own guard (a no-op when it never had one).
            operations.Add(ScopeNameRepository.DeleteGuardOperation(id));
            operations.Add(ScopeNameRepository.CreateGuardOperation(id, dso.Name));
        }

        var partitionedStorage = await GetPartitionedStorage(ct);
        var batchResult = await partitionedStorage.ExecuteBatchAsync(operations, [], ct);
        var outcome = ScopeNameRepository.MapBatchOutcome(operations, batchResult);
        return await ScopeNameRepository.WithAttributeConflictAsync(outcome, partitionedStorage, IdentityResourceDso.EntityType, id.Value, dso.ExtendedAttributeValues, schema, ct);
    }

    internal async Task<DeleteResult> DeleteAsync(Guid id, Ct ct)
    {
        var operations = new List<IStorageOperation>
        {
            DeleteOperation.ById(IdentityResourceDso.EntityType, UuidV7.From(id)),
            ScopeNameRepository.DeleteGuardOperation(UuidV7.From(id))
        };

        var partitionedStorage = await GetPartitionedStorage(ct);
        var batchResult = await partitionedStorage.ExecuteBatchAsync(operations, [], ct);
        return batchResult.Results[0].Outcome switch
        {
            OperationOutcome.Success => DeleteResult.Success,
            OperationOutcome.StillLinked => DeleteResult.StillLinked,
            _ => throw new InvalidOperationException($"Unexpected OperationOutcome: {batchResult.Results[0].Outcome}")
        };
    }

    internal async Task<QueryResult<(IdentityResourceDso.V1 Dso, EntityTimestamps Timestamps)>> QueryAsync(
        Models.FilterBy<IdentityResourceFilter>? filterBy,
        Models.SortBy<IdentityResourceSortField>? sortBy,
        DataRange? range,
        Ct ct)
    {
        var schema = await GetSchemaAsync(ct);
        var filter = filterBy?.SearchExpressionValue is { } expression
            ? QueryModel.TranslateExpression(expression, schema)
            : BuildFilter(filterBy?.FilterValue);

        var sort = QueryModel.ResolveSort(sortBy, schema, new SortParameter(Fields.Name));
        range ??= DataRange.FromPage(1, DataRangeSize.Default);

        var partitionedStorage = await GetPartitionedStorage(ct);
        var result = await partitionedStorage.QueryAsync(
            IdentityResourceDso.EntityType,
            filter,
            sort,
            range,
            ct);

        return result.ConvertTo(e => (IdentityResourceDso.ToCurrent(e.Value), EntityTimestamps.From(e)));
    }

    internal async Task<Dictionary<string, IdentityResourceDso.V1>> FindByExactNamesAsync(IEnumerable<string> names, Ct ct)
    {
        var nameSet = new HashSet<string>(names, StringComparer.Ordinal);
        var found = new Dictionary<string, IdentityResourceDso.V1>(StringComparer.Ordinal);

        if (nameSet.Count == 0)
        {
            return found;
        }

        var partitionedStorage = await GetPartitionedStorage(ct);

        foreach (var chunk in nameSet.Chunk(NameFilterLimits.MaxNamesPerQuery))
        {
            var filter = Fields.Name.In(chunk);

            var page = 1;
            bool hasMoreData;
            do
            {
                var result = await partitionedStorage.QueryAsync(
                    IdentityResourceDso.EntityType,
                    filter,
                    SortParameter.Empty,
                    DataRange.FromPage(page++, DataRangeSize.MaxValue),
                    ct);

                foreach (var entity in result.Items)
                {
                    // Storage string filters ignore case, so keep only exact ordinal matches.
                    var dso = IdentityResourceDso.ToCurrent(entity.Value);
                    if (nameSet.Contains(dso.Name))
                    {
                        found[dso.Name] = dso;
                    }
                }

                hasMoreData = result.HasMoreData;
            }
            while (hasMoreData);
        }

        return found;
    }

    // Internal (not private) so ReservedBuiltInFieldNamesTests can walk every path this writes and assert
    // ReservedBuiltInFieldNames.IdentityResource covers it.
    internal static SearchFieldCollection BuildSearchFields(IdentityResourceDso.V1 dso, IReadOnlyAttributeSchema schema) =>
        new SearchFieldsBuilder()
            .Add(Fields.Name, dso.Name)
            .Add(Fields.Enabled, dso.Enabled)
            .Add(Fields.Id, dso.Id)
            .AddExtendedAttributes(SchemaId.IdentityResource, dso.ExtendedAttributeValues, schema)
            .Build();

    private static IQueryExpression BuildFilter(IdentityResourceFilter? filter)
    {
        if (filter is null)
        {
            return AllExpression.Instance;
        }

        var expressions = new List<IQueryFilterExpression>();

        if (!string.IsNullOrWhiteSpace(filter.Name))
        {
            expressions.Add(Fields.Name.Contains(filter.Name));
        }

        if (filter.Enabled.HasValue)
        {
            expressions.Add(Fields.Enabled.Equals(filter.Enabled.Value));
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
