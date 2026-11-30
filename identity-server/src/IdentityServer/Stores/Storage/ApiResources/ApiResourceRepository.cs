// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.IdentityServer.Admin.ApiResources;
using Duende.IdentityServer.DataExtensions;
using Duende.IdentityServer.DataExtensions.Internal.Storage;
using Duende.IdentityServer.Internal;
using Duende.IdentityServer.Stores.Storage.ApiScopes;
using Duende.Storage;
using Duende.Storage.Internal;
using Duende.Storage.Internal.Operations;
using Duende.Storage.Internal.Querying;
using Duende.Storage.Internal.Querying.Expressions;
using Duende.Storage.Internal.Querying.Fields;
using Duende.Storage.Internal.Querying.SearchFields;
using Duende.Storage.Internal.Querying.Sorting;
using Duende.Storage.Internal.Pagination;

namespace Duende.IdentityServer.Stores.Storage.ApiResources;

/// <summary>
/// The outcome of a batch operation that creates or updates an API resource together with its scope links.
/// </summary>
internal enum ApiResourceBatchOutcomeKind
{
    Success,
    AlreadyExists,
    KeyConflict,
    UnexpectedVersion,
    ResourceDoesNotExist,
    ScopeDoesNotExist,

    /// <summary>
    /// Create or update failed: a unique extended attribute value is already held by another API resource.
    /// Reported instead of <see cref="AlreadyExists"/> or <see cref="KeyConflict"/> when both could apply.
    /// See <see cref="ApiResourceBatchOutcome.Error"/>.
    /// </summary>
    AttributeConflict,

    /// <summary>
    /// A queryable extended attribute value can no longer be stored in the search index (for example, a
    /// schema change made it too long or empty). See <see cref="ApiResourceBatchOutcome.Error"/>.
    /// </summary>
    AttributeNotIndexable
}

/// <summary>
/// The outcome of a batch operation, naming the scope when <see cref="Kind"/> is
/// <see cref="ApiResourceBatchOutcomeKind.ScopeDoesNotExist"/>, or carrying the error when <see cref="Kind"/>
/// is <see cref="ApiResourceBatchOutcomeKind.AttributeConflict"/>.
/// </summary>
internal readonly record struct ApiResourceBatchOutcome(ApiResourceBatchOutcomeKind Kind, string? ScopeName = null, Models.StorageError? Error = null)
{
    public static readonly ApiResourceBatchOutcome Success = new(ApiResourceBatchOutcomeKind.Success);
}

#pragma warning disable CA1812 // Avoid uninstantiated internal classes
internal sealed class ApiResourceRepository(IPartitionedStorageFactory partitionedStorageFactory, ApiScopeRepository apiScopeRepository, ISchemaStore schemaStore)
{
    private const int LinkPageSize = 200;

    private Task<IPartitionedStorage> GetPartitionedStorage(Ct ct) => partitionedStorageFactory.GetPartitionedStorageAsync(DataCategoryName.Configuration, ct);

    internal enum Keys
    {
        Name = 1
    }

    // The API resource's id, not a public query field: no admin filter/sort can name it, but it's still
    // written next to extended attributes, so it's reserved against schema attribute collisions.
    private static class InternalFieldNames
    {
        public const string ApiResourceId = "apiResourceId";
    }

    private static class Fields
    {
        public static readonly StringField Name = new(ApiResourceQueryFields.Name);
        public static readonly BooleanField Enabled = new(ApiResourceQueryFields.Enabled);
        public static readonly GuidField ApiResourceId = new(InternalFieldNames.ApiResourceId);
    }

    // The built-in search field names BuildSearchFields below writes, next to an API resource's extended
    // attributes. Read by ReservedBuiltInFieldNames so a schema attribute can't collide with one of them.
    internal static readonly IReadOnlyCollection<string> ReservedFieldNames =
    [
        ApiResourceQueryFields.Name, ApiResourceQueryFields.Enabled, InternalFieldNames.ApiResourceId,
    ];

    internal static readonly AdminQueryModel<ApiResourceSortField> QueryModel = new(
        "api resource",
        new Dictionary<string, Field>
        {
            [ApiResourceQueryFields.Name] = Fields.Name,
            [ApiResourceQueryFields.Enabled] = Fields.Enabled,
        },
        field => field switch
        {
            ApiResourceSortField.Name => Fields.Name,
            ApiResourceSortField.Enabled => Fields.Enabled,
            ApiResourceSortField.Created => SystemFields.CreatedAtField,
            ApiResourceSortField.LastUpdated => SystemFields.LastUpdatedAtField,
            _ => throw new ArgumentOutOfRangeException(nameof(field), field, "Unknown sort field")
        });

    private Task<IReadOnlyAttributeSchema> GetSchemaAsync(Ct ct) => schemaStore.GetAsync(SchemaId.ApiResource, ct);

    private static List<DataStorageKey> BuildKeys(ApiResourceDso.V1 dso, IReadOnlyAttributeSchema schema) =>
        [DataStorageKey.Create(ApiResourceNameDskV1.Create(dso.Name)), .. ExtendedAttributeStorage.UniqueKeys(dso.ExtendedAttributeValues, schema)];

    internal async Task<ApiResourceBatchOutcome> CreateAsync(UuidV7 id, ApiResourceDso.V1 dso, IReadOnlyList<(string Name, Guid Id)> scopes, Ct ct)
    {
        var schema = await GetSchemaAsync(ct);
        var operations = new List<IStorageOperation>
        {
            CreateOperation.For(id, dso, BuildKeys(dso, schema), BuildSearchFields(dso, schema), Expiration.NoExpiration)
        };

        foreach (var scope in scopes)
        {
            operations.Add(LinkOperation.For(ApiResourceLinkDefinitions.ApiResourceScope, id, UuidV7.From(scope.Id)));
        }

        var partitionedStorage = await GetPartitionedStorage(ct);
        var batchResult = await partitionedStorage.ExecuteBatchAsync(operations, [], ct);
        var outcome = MapBatchToCreateOutcome(batchResult, scopes);
        return await WithAttributeConflictAsync(outcome, partitionedStorage, id.Value, dso.ExtendedAttributeValues, schema, ct);
    }

    internal async Task<(ApiResourceDso.V1 Dso, int Version, EntityTimestamps Timestamps)?> TryReadByIdAsync(Guid id, Ct ct)
    {
        var partitionedStorage = await GetPartitionedStorage(ct);
        var result = await partitionedStorage.TryReadAsync(ApiResourceDso.EntityType, UuidV7.From(id), ct);
        return result.Found ? (ApiResourceDso.ToCurrent(result.Dso), result.Version.Value, EntityTimestamps.From(result)) : null;
    }

    internal async Task<(ApiResourceDso.V1 Dso, int Version, EntityTimestamps Timestamps)?> TryReadByNameAsync(string name, Ct ct)
    {
        var partitionedStorage = await GetPartitionedStorage(ct);
        var result = await partitionedStorage.TryReadAsync(
            ApiResourceDso.EntityType,
            DataStorageKey.Create(ApiResourceNameDskV1.Create(name)),
            ct);
        return result.Found ? (ApiResourceDso.ToCurrent(result.Dso), result.Version.Value, EntityTimestamps.From(result)) : null;
    }

    /// <summary>
    /// Reads the API resource that holds <paramref name="value"/> for the unique extended attribute
    /// <paramref name="code"/>, or <see langword="null"/> when none does or the schema doesn't define the
    /// attribute as unique.
    /// </summary>
    internal async Task<(ApiResourceDso.V1 Dso, int Version, EntityTimestamps Timestamps)?> TryReadByAttributeAsync(AttributeCode code, object value, Ct ct)
    {
        var schema = await GetSchemaAsync(ct);
        if (DataExtensions.Internal.Storage.AttributeSearchFields.UniqueKey(schema, code, value) is not { } key)
        {
            return null;
        }

        var partitionedStorage = await GetPartitionedStorage(ct);
        var result = await partitionedStorage.TryReadAsync(ApiResourceDso.EntityType, key, ct);
        return result.Found ? (ApiResourceDso.ToCurrent(result.Dso), result.Version.Value, EntityTimestamps.From(result)) : null;
    }

    internal async Task<UpdateResult> UpdateAsync(UuidV7 id, ApiResourceDso.V1 dso, int expectedVersion, Ct ct)
    {
        var schema = await GetSchemaAsync(ct);
        return await (await GetPartitionedStorage(ct)).UpdateAsync(
            id,
            dso,
            expectedVersion,
            BuildKeys(dso, schema),
            BuildSearchFields(dso, schema),
            expiration: Expiration.NoExpiration,
            outboxEvents: [],
            ct);
    }

    internal async Task<ApiResourceBatchOutcome> UpdateAsync(
        UuidV7 id,
        ApiResourceDso.V1 dso,
        int expectedVersion,
        IReadOnlyList<(string Name, Guid Id)> scopesToLink,
        IReadOnlyList<(string Name, Guid Id)> scopesToUnlink,
        Ct ct)
    {
        var schema = await GetSchemaAsync(ct);
        var operations = new List<IStorageOperation>
        {
            UpdateOperation.For(id, dso, expectedVersion, BuildKeys(dso, schema), BuildSearchFields(dso, schema), Expiration.NoExpiration)
        };

        // index 0 is the UpdateOperation above; everything after it is a link operation naming a scope.
        var scopeOperationNames = new List<string?> { null };

        foreach (var scope in scopesToUnlink)
        {
            operations.Add(UnlinkOperation.For(ApiResourceLinkDefinitions.ApiResourceScope, id, UuidV7.From(scope.Id)));
            scopeOperationNames.Add(scope.Name);
        }

        foreach (var scope in scopesToLink)
        {
            operations.Add(LinkOperation.For(ApiResourceLinkDefinitions.ApiResourceScope, id, UuidV7.From(scope.Id)));
            scopeOperationNames.Add(scope.Name);
        }

        var partitionedStorage = await GetPartitionedStorage(ct);
        var batchResult = await partitionedStorage.ExecuteBatchAsync(operations, [], ct);
        var outcome = MapBatchToUpdateOutcome(batchResult, scopeOperationNames);
        return await WithAttributeConflictAsync(outcome, partitionedStorage, id.Value, dso.ExtendedAttributeValues, schema, ct);
    }

    /// <summary>
    /// Rewrites an API resource's whole DSO (used by secret add/delete, which otherwise don't change
    /// the resource) with the same outcome handling as <see cref="UpdateAsync(UuidV7,ApiResourceDso.V1,int,IReadOnlyList{ValueTuple{string,Guid}},IReadOnlyList{ValueTuple{string,Guid}},Ct)"/>:
    /// a queryable extended attribute value that can no longer be indexed, or a key conflict on a
    /// unique extended attribute now held by another resource, is reported instead of thrown.
    /// </summary>
    internal async Task<ApiResourceBatchOutcome> UpdateWithAttributeConflictAsync(UuidV7 id, ApiResourceDso.V1 dso, int expectedVersion, Ct ct)
    {
        var schema = await GetSchemaAsync(ct);

        if (ExtendedAttributeStorage.ValidateIndexable(SchemaId.ApiResource, schema, ExtendedAttributeStorage.ToValues(dso.ExtendedAttributeValues, schema)) is { } indexError)
        {
            return new ApiResourceBatchOutcome(ApiResourceBatchOutcomeKind.AttributeNotIndexable, Error: indexError);
        }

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
            UpdateResult.Success => ApiResourceBatchOutcome.Success,
            UpdateResult.DoesNotExist => new ApiResourceBatchOutcome(ApiResourceBatchOutcomeKind.ResourceDoesNotExist),
            UpdateResult.UnexpectedVersion => new ApiResourceBatchOutcome(ApiResourceBatchOutcomeKind.UnexpectedVersion),
            UpdateResult.KeyConflict => new ApiResourceBatchOutcome(ApiResourceBatchOutcomeKind.KeyConflict),
            _ => throw new InvalidOperationException($"Unexpected UpdateResult: {result}")
        };

        return await WithAttributeConflictAsync(outcome, partitionedStorage, id.Value, dso.ExtendedAttributeValues, schema, ct);
    }

    internal async Task<DeleteResult> DeleteAsync(Guid id, Ct ct) =>
        await (await GetPartitionedStorage(ct)).DeleteAsync(ApiResourceDso.EntityType, UuidV7.From(id), [], ct);

    internal async Task<QueryResult<(ApiResourceDso.V1 Dso, EntityTimestamps Timestamps)>> QueryAsync(
        Models.FilterBy<ApiResourceFilter>? filterBy,
        Models.SortBy<ApiResourceSortField>? sortBy,
        DataRange? range,
        Ct ct)
    {
        var schema = await GetSchemaAsync(ct);

        IQueryExpression filter;
        if (filterBy?.SearchExpressionValue is { } expression)
        {
            // An expression replaces the typed filter entirely: the scope-relationship filter is only
            // available through the typed filter.
            filter = QueryModel.TranslateExpression(expression, schema);
        }
        else
        {
            var filterValue = filterBy?.FilterValue;
            IQueryFilterExpression? scopeLinkFilter = null;
            if (!string.IsNullOrWhiteSpace(filterValue?.Scope))
            {
                scopeLinkFilter = await BuildExactScopeNameLinkFilterAsync(filterValue.Scope, ct);
            }

            filter = BuildFilter(filterValue, scopeLinkFilter);
        }

        var sort = QueryModel.ResolveSort(sortBy, schema, new SortParameter(Fields.Name));
        range ??= DataRange.FromPage(1, DataRangeSize.Default);

        var partitionedStorage = await GetPartitionedStorage(ct);
        var result = await partitionedStorage.QueryAsync(
            ApiResourceDso.EntityType,
            filter,
            sort,
            range,
            ct);

        return result.ConvertTo(e => (ApiResourceDso.ToCurrent(e.Value), EntityTimestamps.From(e)));
    }

    internal async Task<List<ApiResourceDso.V1>> FindByNamesAsync(IEnumerable<string> names, Ct ct)
    {
        var nameSet = new HashSet<string>(names, StringComparer.Ordinal);

        if (nameSet.Count == 0)
        {
            return [];
        }

        var partitionedStorage = await GetPartitionedStorage(ct);
        var found = new List<ApiResourceDso.V1>();

        foreach (var chunk in nameSet.Chunk(NameFilterLimits.MaxNamesPerQuery))
        {
            var filter = Fields.Name.In(chunk);

            var page = 1;
            bool hasMoreData;
            do
            {
                var result = await partitionedStorage.QueryAsync(
                    ApiResourceDso.EntityType,
                    filter,
                    new SortParameter(Fields.Name),
                    DataRange.FromPage(page++, DataRangeSize.MaxValue),
                    ct);

                // Storage string filters ignore case, but API resource names are unique only by exact match,
                // so keep only exact ordinal matches.
                found.AddRange(result.Items
                    .Select(e => ApiResourceDso.ToCurrent(e.Value))
                    .Where(dso => nameSet.Contains(dso.Name)));

                hasMoreData = result.HasMoreData;
            }
            while (hasMoreData);
        }

        return found.OrderBy(dso => dso.Name, StringComparer.Ordinal).ToList();
    }

    internal async Task<List<ApiScopeDso.V1>> GetScopesAsync(Guid resourceId, Ct ct) =>
        await QueryAllLinkedAsync(ScopesByResourceQuery(resourceId), e => ApiScopeDso.ToCurrent(e.Value), ct);

    /// <summary>
    /// Loads the scopes of many API resources in one query per page of links.
    /// Every requested id has an entry, which is empty when the API resource has no scopes.
    /// </summary>
    internal async Task<Dictionary<Guid, List<ApiScopeDso.V1>>> GetScopesByResourceAsync(IEnumerable<Guid> resourceIds, Ct ct)
    {
        var scopesByResource = resourceIds.Distinct().ToDictionary(id => id, _ => new List<ApiScopeDso.V1>());
        if (scopesByResource.Count == 0)
        {
            return scopesByResource;
        }

        var partitionedStorage = await GetPartitionedStorage(ct);

        foreach (var chunk in scopesByResource.Keys.Chunk(LinkQueryBuilder.MaxWhereAnyEntityIds))
        {
            var query = ScopesByResourcesQuery(chunk);
            var pageNumber = 1;

            while (true)
            {
                var page = await partitionedStorage.QueryLinksByAnchorAsync(
                    query, DataRange.FromPage(pageNumber, (DataRangeSize)LinkPageSize), ct);

                foreach (var item in page.Items)
                {
                    scopesByResource[item.AnchorId.Value].Add(ApiScopeDso.ToCurrent(item.Entity.Value));
                }

                if (!page.HasMoreData)
                {
                    break;
                }

                pageNumber++;
            }
        }

        return scopesByResource;
    }

    /// <summary>
    /// Counts the scopes of many API resources in one query. Every requested id has an entry.
    /// </summary>
    internal async Task<Dictionary<Guid, int>> CountScopesByResourceAsync(IEnumerable<Guid> resourceIds, Ct ct)
    {
        var ids = resourceIds.Distinct().ToList();
        var counts = new Dictionary<Guid, int>(ids.Count);
        if (ids.Count == 0)
        {
            return counts;
        }

        var partitionedStorage = await GetPartitionedStorage(ct);

        foreach (var chunk in ids.Chunk(LinkQueryBuilder.MaxWhereAnyEntityIds))
        {
            var result = await partitionedStorage.CountLinksAsync(ScopesByResourcesQuery(chunk), ct);
            foreach (var (anchorId, count) in result)
            {
                counts[anchorId.Value] = (int)count;
            }
        }

        return counts;
    }

    internal async Task<QueryResult<ApiResourceDso.V1>> QueryByScopeIdAsync(Guid scopeId, DataRange range, Ct ct)
    {
        var partitionedStorage = await GetPartitionedStorage(ct);
        var result = await partitionedStorage.QueryLinksAsync(ResourcesByScopeQuery(scopeId), range, ct);
        return result.ConvertTo(e => ApiResourceDso.ToCurrent(e.Value));
    }

    /// <summary>
    /// Finds all API resources linked to any of the API scopes with the given exact, case-sensitive names.
    /// </summary>
    internal async Task<List<ApiResourceDso.V1>> FindByScopeNamesAsync(IReadOnlyCollection<string> scopeNames, Ct ct)
    {
        var scopesByName = await apiScopeRepository.FindByExactNamesAsync(scopeNames, ct);
        if (scopesByName.Count == 0)
        {
            return [];
        }

        var scopeIds = scopesByName.Values.Select(s => s.Id).ToList();
        var filter = LinkFilter.ToRight(ApiResourceLinkDefinitions.ApiResourceScope, ApiScopeRepository.Fields.Id.In(scopeIds));

        var partitionedStorage = await GetPartitionedStorage(ct);
        var resultsById = new Dictionary<Guid, ApiResourceDso.V1>();
        var pageNumber = 1;

        while (true)
        {
            var page = await partitionedStorage.QueryAsync(
                ApiResourceDso.EntityType,
                filter,
                new SortParameter(Fields.Name),
                DataRange.FromPage(pageNumber, (DataRangeSize)LinkPageSize),
                ct);

            foreach (var item in page.Items)
            {
                var resourceDso = ApiResourceDso.ToCurrent(item.Value);
                resultsById[resourceDso.Id] = resourceDso;
            }

            if (!page.HasMoreData)
            {
                return resultsById.Values.ToList();
            }

            pageNumber++;
        }
    }

    private static LinkQueryDescriptor ScopesByResourceQuery(Guid resourceId) =>
        StorageQuerying.LinkQuery
            .From(ApiScopeDso.EntityType)
            .Join(ApiResourceLinkDefinitions.ApiResourceScope)
            .Where(ApiResourceDso.EntityType, UuidV7.From(resourceId))
            .Build();

    private static LinkQueryDescriptor ScopesByResourcesQuery(IEnumerable<Guid> resourceIds) =>
        StorageQuerying.LinkQuery
            .From(ApiScopeDso.EntityType)
            .Join(ApiResourceLinkDefinitions.ApiResourceScope)
            .WhereAny(ApiResourceDso.EntityType, resourceIds.Select(UuidV7.From).ToHashSet())
            .Build();

    private static LinkQueryDescriptor ResourcesByScopeQuery(Guid scopeId) =>
        StorageQuerying.LinkQuery
            .From(ApiResourceDso.EntityType)
            .Join(ApiResourceLinkDefinitions.ApiResourceScope)
            .Where(ApiScopeDso.EntityType, UuidV7.From(scopeId))
            .Build();

    private async Task<List<TDso>> QueryAllLinkedAsync<TDso>(LinkQueryDescriptor query, Func<MetadataEnvelope, TDso> toCurrent, Ct ct)
    {
        var partitionedStorage = await GetPartitionedStorage(ct);
        var items = new List<TDso>();
        var pageNumber = 1;

        while (true)
        {
            var result = await partitionedStorage.QueryLinksAsync(query, DataRange.FromPage(pageNumber, (DataRangeSize)LinkPageSize), ct);
            items.AddRange(result.Items.Select(toCurrent));

            if (!result.HasMoreData)
            {
                return items;
            }

            pageNumber++;
        }
    }

    /// <summary>
    /// Builds a filter expression that matches API resources linked to the API scope with the given exact,
    /// case-sensitive name. If no scope has that exact name, the returned filter never matches, so the query
    /// still runs through the normal paged path (continuation tokens stay valid).
    /// </summary>
    private async Task<IQueryFilterExpression> BuildExactScopeNameLinkFilterAsync(string scopeName, Ct ct)
    {
        var scope = await apiScopeRepository.TryReadByNameAsync(scopeName, ct);
        if (scope is null)
        {
            return Fields.ApiResourceId.In(Array.Empty<Guid>());
        }

        return LinkFilter.ToRight(ApiResourceLinkDefinitions.ApiResourceScope, ApiScopeRepository.Fields.Id.Equals(scope.Value.Dso.Id));
    }

    // Internal (not private) so ReservedBuiltInFieldNamesTests can walk every path this writes and assert
    // ReservedBuiltInFieldNames.ApiResource covers it.
    internal static SearchFieldCollection BuildSearchFields(ApiResourceDso.V1 dso, IReadOnlyAttributeSchema schema) =>
        new SearchFieldsBuilder()
            .Add(Fields.Name, dso.Name)
            .Add(Fields.Enabled, dso.Enabled)
            .Add(Fields.ApiResourceId, dso.Id)
            .AddExtendedAttributes(SchemaId.ApiResource, dso.ExtendedAttributeValues, schema)
            .Build();

    /// <summary>
    /// When <paramref name="outcome"/> is <see cref="ApiResourceBatchOutcomeKind.AlreadyExists"/> or
    /// <see cref="ApiResourceBatchOutcomeKind.KeyConflict"/> (the resource's own key, e.g. its name, already
    /// indexes a key held by another resource), checks whether the conflict is actually on one of the
    /// resource's unique extended attributes, and if so, reports that conflict instead: it names the
    /// attribute, which the generic "already exists" error doesn't.
    /// </summary>
    private static async Task<ApiResourceBatchOutcome> WithAttributeConflictAsync(
        ApiResourceBatchOutcome outcome,
        IPartitionedStorage partitionedStorage,
        Guid ownId,
        IReadOnlyList<AttributeValueDso.V1>? extendedAttributeValues,
        IReadOnlyAttributeSchema schema,
        Ct ct)
    {
        if (outcome.Kind is not (ApiResourceBatchOutcomeKind.AlreadyExists or ApiResourceBatchOutcomeKind.KeyConflict))
        {
            return outcome;
        }

        var conflict = await ExtendedAttributeStorage.FindUniqueConflictAsync(
            partitionedStorage, ApiResourceDso.EntityType, ownId, extendedAttributeValues, schema, ct);
        return conflict is null ? outcome : new ApiResourceBatchOutcome(ApiResourceBatchOutcomeKind.AttributeConflict, Error: conflict);
    }

    private static ApiResourceBatchOutcome MapBatchToCreateOutcome(BatchResult batchResult, IReadOnlyList<(string Name, Guid Id)> scopes)
    {
        if (batchResult.Success)
        {
            return ApiResourceBatchOutcome.Success;
        }

        var failure = FirstFailure(batchResult);

        // Index 0 is the CreateOperation for the resource itself; anything after it is a scope link.
        if (failure.Index == 0)
        {
            return failure.Outcome switch
            {
                OperationOutcome.AlreadyExists => new ApiResourceBatchOutcome(ApiResourceBatchOutcomeKind.AlreadyExists),
                _ => new ApiResourceBatchOutcome(ApiResourceBatchOutcomeKind.KeyConflict)
            };
        }

        var scopeName = scopes[failure.Index - 1].Name;
        return failure.Outcome switch
        {
            OperationOutcome.DoesNotExist => new ApiResourceBatchOutcome(ApiResourceBatchOutcomeKind.ScopeDoesNotExist, scopeName),
            _ => new ApiResourceBatchOutcome(ApiResourceBatchOutcomeKind.KeyConflict)
        };
    }

    private static ApiResourceBatchOutcome MapBatchToUpdateOutcome(BatchResult batchResult, List<string?> scopeOperationNames)
    {
        if (batchResult.Success)
        {
            return ApiResourceBatchOutcome.Success;
        }

        var failure = FirstFailure(batchResult);

        // Index 0 is the UpdateOperation for the resource itself; anything after it is a scope link/unlink.
        if (failure.Index == 0)
        {
            return failure.Outcome switch
            {
                OperationOutcome.DoesNotExist => new ApiResourceBatchOutcome(ApiResourceBatchOutcomeKind.ResourceDoesNotExist),
                OperationOutcome.UnexpectedVersion => new ApiResourceBatchOutcome(ApiResourceBatchOutcomeKind.UnexpectedVersion),
                _ => new ApiResourceBatchOutcome(ApiResourceBatchOutcomeKind.KeyConflict)
            };
        }

        var scopeName = scopeOperationNames[failure.Index];
        return failure.Outcome switch
        {
            OperationOutcome.DoesNotExist => new ApiResourceBatchOutcome(ApiResourceBatchOutcomeKind.ScopeDoesNotExist, scopeName),
            _ => new ApiResourceBatchOutcome(ApiResourceBatchOutcomeKind.KeyConflict)
        };
    }

    private static OperationResult FirstFailure(BatchResult batchResult) =>
        batchResult.Results.First(r => r.Outcome is not (OperationOutcome.Success or OperationOutcome.AlreadyLinked));

    private static IQueryExpression BuildFilter(ApiResourceFilter? filter, IQueryFilterExpression? scopeLinkFilter)
    {
        if (filter is null && scopeLinkFilter is null)
        {
            return AllExpression.Instance;
        }

        var expressions = new List<IQueryFilterExpression>();

        if (!string.IsNullOrWhiteSpace(filter?.Name))
        {
            expressions.Add(Fields.Name.Contains(filter.Name));
        }

        if (filter?.Enabled is not null)
        {
            expressions.Add(Fields.Enabled.Equals(filter.Enabled.Value));
        }

        if (scopeLinkFilter is not null)
        {
            expressions.Add(scopeLinkFilter);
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
