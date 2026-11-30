// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using Duende.Storage.Internal.Operations;
using Duende.Storage.Internal.Outbox;
using Duende.Storage.Internal.Pagination;
using Duende.Storage.Internal.Querying;
using Duende.Storage.Internal.Querying.Fields;
using Duende.Storage.Internal.Querying.SearchFields;
using Duende.Storage.Internal.Querying.Sorting;
using OutboxEventId = Duende.Storage.Internal.Outbox.OutboxEventId;

namespace Duende.Storage.Internal;

/// <summary>
/// Defines the core data store operations for entities, links, and outbox events.
/// </summary>
/// <remarks>
/// This type is for usage by Duende Software products, is not supported for end user consumption, and not subject to semantic versioning rules.
/// </remarks>
public interface IPartitionedStorage
{
    internal void SetPoolId(PoolId poolId);

    /// <summary>
    /// Creates a new entity in the store, writing outbox events atomically.
    /// If the resolved expiration is already in the past, the entity is not stored (noop) and
    /// <see cref="CreateResult.Success"/> is returned.
    /// </summary>
    /// <typeparam name="TDso">The type of the DSO to create.</typeparam>
    /// <param name="id">The unique identifier for the entity.</param>
    /// <param name="value">The DSO value to store.</param>
    /// <param name="keys">The collection of keys for alternate lookups.</param>
    /// <param name="searchFieldCollection">Optional search field values that can be used for querying.</param>
    /// <param name="expiration">The expiration policy for the entity.
    /// Use <see cref="Expiration.NoExpiration"/> for entities that should never expire.</param>
    /// <param name="outboxEvents">Outbox events to INSERT atomically within the same transaction.
    /// Pass <c>[]</c> when no events are needed.
    /// Silently ignored when the outbox is not enabled.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The result of the create operation.</returns>
    public Task<CreateResult> CreateAsync<TDso>(
        UuidV7 id,
        TDso value,
        IReadOnlyCollection<DataStorageKey> keys,
        SearchFieldCollection searchFieldCollection,
        Expiration expiration,
        IReadOnlyList<OutboxEvent> outboxEvents,
        Ct ct) where TDso : IDataStorageObject;

    /// <summary>
    /// Attempts to retrieve an entity from the store by its unique identifier.
    /// </summary>
    /// <param name="type">The type of entity to retrieve.</param>
    /// <param name="id">The unique identifier of the entity.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>A <see cref="StoreGetResult"/> indicating whether the entity was found and, if so, its value and version.</returns>
    public Task<StoreGetResult> TryReadAsync(
        EntityType type,
        UuidV7 id,
        Ct ct);

    /// <summary>
    /// Attempts to retrieve an entity from the store by an alternate key.
    /// </summary>
    /// <param name="type">The type of entity to retrieve.</param>
    /// <param name="key">The alternate key to look up.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>A <see cref="StoreGetResult"/> indicating whether the entity was found and, if so, its value and version.</returns>
    public Task<StoreGetResult> TryReadAsync(
        EntityType type,
        DataStorageKey key,
        Ct ct);

    /// <summary>
    /// Retrieves multiple entities from the store by their unique identifiers.
    /// Only entities that exist in the store are included in the result;
    /// IDs that do not match any stored entity are silently omitted.
    /// </summary>
    /// <param name="entityType">The type of entities to retrieve.</param>
    /// <param name="ids">The unique identifiers of the entities to retrieve. Using a set ensures no duplicate IDs are requested.</param>
    /// <param name="maximum">The maximum number of IDs allowed in a single request.
    /// An <see cref="InvalidOperationException"/> is thrown if the count of <paramref name="ids"/> exceeds this value.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>
    /// A list of <see cref="StoreGetResult"/> containing only the entities that were found.
    /// The result list may contain fewer items than <paramref name="ids"/> if some IDs
    /// do not exist in the store. Returns an empty list if no matching entities are found
    /// or if <paramref name="ids"/> is empty.
    /// </returns>
    public Task<IReadOnlyList<StoreGetResult>> TryReadManyAsync(
        EntityType entityType,
        IReadOnlySet<UuidV7> ids,
        int maximum,
        Ct ct);

    /// <summary>
    /// Retrieves multiple entities from the store by alternate keys of one key type.
    /// Only entities that exist in the store are included in the result;
    /// keys that do not match any stored entity are silently omitted.
    /// </summary>
    /// <param name="entityType">The type of entities to retrieve.</param>
    /// <param name="keys">The alternate keys to look up. All keys must have the same <see cref="DataStorageKey.DskVersion"/>;
    /// otherwise an <see cref="ArgumentException"/> is thrown. Using a set ensures no duplicate keys are requested.</param>
    /// <param name="maximum">The maximum number of keys allowed in a single request.
    /// An <see cref="InvalidOperationException"/> is thrown if the count of <paramref name="keys"/> exceeds this value.
    /// It may not exceed 1,000; an <see cref="ArgumentOutOfRangeException"/> is thrown above it.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>
    /// A dictionary with one <see cref="StoreGetResult"/> per key that found an entity, under the key instance passed in.
    /// The dictionary contains fewer items than <paramref name="keys"/> if some keys
    /// do not exist in the store. Returns an empty dictionary if no matching entities are found
    /// or if <paramref name="keys"/> is empty.
    /// </returns>
    public Task<IReadOnlyDictionary<DataStorageKey, StoreGetResult>> TryReadManyAsync(
        EntityType entityType,
        IReadOnlySet<DataStorageKey> keys,
        int maximum,
        Ct ct);

    /// <summary>
    /// Updates an existing entity in the store, writing outbox events atomically.
    /// The expiration value is stored as provided. Expired records remain visible on reads
    /// (TTL is best-effort) and are removed by the background purge job.
    /// </summary>
    /// <typeparam name="TDso">The type of the DSO to update.</typeparam>
    /// <param name="id">The unique identifier for the entity.</param>
    /// <param name="dso">The new DSO value to store.</param>
    /// <param name="expectedEntityVersion">The expected version for optimistic concurrency control.</param>
    /// <param name="keys">The collection of keys for alternate lookups.</param>
    /// <param name="searchFieldCollection">Optional search field values that can be used for querying. 
    /// These values replace any existing search fields for this entity.</param>
    /// <param name="expiration">The expiration policy for the entity.
    /// <c>null</c> means "don't change existing expiration".
    /// <see cref="Expiration.NoExpiration"/> explicitly clears any existing expiration.
    /// <see cref="Expiration.AtAbsolute"/> or <see cref="Expiration.InRelative"/> sets a new expiration.</param>
    /// <param name="outboxEvents">Outbox events to INSERT atomically within the same transaction.
    /// Pass <c>[]</c> when no events are needed.
    /// Silently ignored when the outbox is not enabled.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The result of the update operation.</returns>
    public Task<UpdateResult> UpdateAsync<TDso>(
        UuidV7 id,
        TDso dso,
        int expectedEntityVersion,
        IReadOnlyCollection<DataStorageKey> keys,
        SearchFieldCollection searchFieldCollection,
        Expiration? expiration,
        IReadOnlyList<OutboxEvent> outboxEvents,
        Ct ct) where TDso : IDataStorageObject;

    /// <summary>
    /// Deletes an entity from the store by its unique identifier, writing outbox events atomically.
    /// Fails with <see cref="DeleteResult.StillLinked"/>, with no change persisted, if the entity is the right
    /// side of a <see cref="LinkDeleteBehavior.Restrict"/> link that still exists.
    /// </summary>
    /// <param name="entityType">The type of entity to delete.</param>
    /// <param name="id">The unique identifier of the entity to delete.</param>
    /// <param name="outboxEvents">Outbox events to INSERT atomically within the same transaction.
    /// Pass <c>[]</c> when no events are needed.
    /// Silently ignored when the outbox is not enabled.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The result of the delete operation.</returns>
    public Task<DeleteResult> DeleteAsync(EntityType entityType, UuidV7 id, IReadOnlyList<OutboxEvent> outboxEvents, Ct ct);

    /// <summary>
    /// Deletes an entity from the store by an alternate key, writing outbox events atomically.
    /// Fails with <see cref="DeleteResult.StillLinked"/>, with no change persisted, if the entity is the right
    /// side of a <see cref="LinkDeleteBehavior.Restrict"/> link that still exists.
    /// </summary>
    /// <param name="entityType">The type of entity to delete.</param>
    /// <param name="key">The alternate key identifying the entity to delete.</param>
    /// <param name="outboxEvents">Outbox events to INSERT atomically within the same transaction.
    /// Pass <c>[]</c> when no events are needed.
    /// Silently ignored when the outbox is not enabled.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The result of the delete operation.</returns>
    public Task<DeleteResult> DeleteAsync(EntityType entityType, DataStorageKey key, IReadOnlyList<OutboxEvent> outboxEvents, Ct ct);

    /// <summary>
    /// Creates a link between two entities, writing outbox events atomically.
    /// The link is unique per (LinkType, LeftId, RightId).
    /// Both entities must already exist in this pool as the entity types the <paramref name="definition"/> names
    /// (a foreign key enforces this in the database); otherwise the link is rejected.
    /// </summary>
    /// <param name="definition">The link definition describing the relationship schema.</param>
    /// <param name="leftEntityId">The ID of the left-side entity.</param>
    /// <param name="rightEntityId">The ID of the right-side entity.</param>
    /// <param name="outboxEvents">Outbox events to INSERT atomically within the same transaction.
    /// Pass <c>[]</c> when no events are needed.
    /// Silently ignored when the outbox is not enabled.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns><see cref="LinkResult.Success"/> if created, <see cref="LinkResult.AlreadyLinked"/> if the exact link
    /// already exists, or <see cref="LinkResult.DoesNotExist"/> if one or both endpoints don't exist in this pool
    /// with the definition's entity types.</returns>
    Task<LinkResult> LinkAsync(LinkDefinition definition, UuidV7 leftEntityId, UuidV7 rightEntityId, IReadOnlyList<OutboxEvent> outboxEvents, Ct ct);

    /// <summary>
    /// Removes a link between two entities, writing outbox events atomically.
    /// Returns success even if the link did not exist (idempotent).
    /// </summary>
    /// <param name="definition">The link definition describing the relationship schema.</param>
    /// <param name="leftEntityId">The ID of the left-side entity.</param>
    /// <param name="rightEntityId">The ID of the right-side entity.</param>
    /// <param name="outboxEvents">Outbox events to INSERT atomically within the same transaction.
    /// Pass <c>[]</c> when no events are needed.
    /// Silently ignored when the outbox is not enabled.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>Always returns <see cref="UnlinkResult.Success"/>.</returns>
    Task<UnlinkResult> UnlinkAsync(LinkDefinition definition, UuidV7 leftEntityId, UuidV7 rightEntityId, IReadOnlyList<OutboxEvent> outboxEvents, Ct ct);

    /// <summary>
    /// Executes multiple operations atomically in a single transaction, writing outbox events atomically.
    /// Operations are executed in order until completion or first failure.
    /// If any operation fails, execution stops immediately and all operations are rolled back.
    /// Outbox events are INSERTed after all operations succeed but before the transaction is committed.
    /// A link operation fails with <see cref="OperationOutcome.DoesNotExist"/> when one or both endpoints
    /// don't exist in this pool with the link definition's entity types; a delete operation fails with
    /// <see cref="OperationOutcome.StillLinked"/> when the entity is the right side of a
    /// <see cref="LinkDeleteBehavior.Restrict"/> link that still exists. Create entities before linking them,
    /// and unlink or delete the left side before deleting a restricted right side, within the same batch.
    /// </summary>
    /// <param name="operations">The operations to execute.</param>
    /// <param name="outboxEvents">Outbox events to INSERT atomically within the same transaction,
    /// after all operations succeed. Pass <c>[]</c> when no events are needed.
    /// Silently ignored when the outbox is not enabled.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>
    /// A BatchResult indicating overall success/failure with per-operation outcomes.
    /// When Success is false, Results contains outcomes only for operations attempted
    /// (up to and including the failed operation). No changes have been persisted.
    /// </returns>
    Task<BatchResult> ExecuteBatchAsync(IReadOnlyList<IStorageOperation> operations, IReadOnlyList<OutboxEvent> outboxEvents, Ct ct);



    /// <summary>
    /// Queries entities with the specified pagination strategy.
    /// Each item is deserialized as the DSO type registered for the schema version it was stored with,
    /// the same as a direct read by id, so callers convert older versions themselves.
    /// </summary>
    /// <param name="entityType">The entity type to query.</param>
    /// <param name="filter">The filter expression to apply.</param>
    /// <param name="sort">Sort parameter. Use SortParameter.Empty if no sorting is required.</param>
    /// <param name="dataRange">The pagination strategy (page, offset, or continuation token).</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>A query result containing items and pagination metadata.</returns>
    Task<QueryResult<MetadataEnvelope>> QueryAsync(
        EntityType entityType,
        IQueryExpression filter,
        SortParameter sort,
        DataRange dataRange,
        Ct ct);

    /// <summary>
    /// Queries for specific field values with the specified pagination strategy.
    /// Returns projected results instead of full entities.
    /// </summary>
    /// <param name="entityType">The entity type to query.</param>
    /// <param name="fields">The fields to project in the results.</param>
    /// <param name="filter">The filter expression to apply.</param>
    /// <param name="sort">Sort parameter. Use SortParameter.Empty if no sorting is required.</param>
    /// <param name="dataRange">The pagination strategy (page, offset, or continuation token).</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>A query result containing projected field values and pagination metadata.</returns>
    /// <remarks>
    /// Only fields that are stored as search fields (indexed search-field values) can be projected.
    /// Non-indexed attribute values are not written to the search index and will not appear
    /// in projected results, even if the field path is included in <paramref name="fields"/>.
    /// </remarks>
    Task<QueryResult<ProjectedResult>> QueryFieldsAsync(
        EntityType entityType,
        IReadOnlyCollection<Field> fields,
        IQueryExpression filter,
        SortParameter sort,
        DataRange dataRange,
        Ct ct);

    /// <summary>
    /// Queries for entities reachable via a chain of link traversals.
    /// Each item is deserialized as the DSO type registered for the schema version it was stored with.
    /// </summary>
    /// <param name="query">The link query descriptor describing the traversal chain and filter.</param>
    /// <param name="dataRange">The pagination strategy.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>A query result containing entities of the source type reachable via the link chain.</returns>
    Task<QueryResult<MetadataEnvelope>> QueryLinksAsync(
        LinkQueryDescriptor query,
        DataRange dataRange,
        Ct ct);

    /// <summary>
    /// Queries the entities reachable from many <c>WhereAny</c> entities in one command, keeping track of
    /// which entity each result was reached from. Each item is deserialized as the DSO type registered for
    /// the schema version it was stored with.
    /// </summary>
    /// <param name="query">
    /// The link query descriptor. <see cref="LinkQueryDescriptor.WhereEntityIds"/> must be set;
    /// otherwise an <see cref="ArgumentException"/> is thrown. An empty set returns an empty result without
    /// querying the database.
    /// </param>
    /// <param name="dataRange">
    /// The pagination strategy. Only page and offset ranges are supported;
    /// a continuation token throws <see cref="NotSupportedException"/>.
    /// </param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>
    /// Distinct (anchor, entity) pairs, grouped by anchor. The order is stable across pages of the same query,
    /// but the order of anchors and entities is defined by the database provider and is not <see cref="UuidV7"/> order.
    /// Anchors without links are absent. <see cref="QueryResult{TItem}.HasPreviousData"/> is <c>true</c> only when the
    /// range skips items and the page contains items.
    /// <see cref="QueryResult{TItem}.TotalCount"/> and <see cref="QueryResult{TItem}.TotalPages"/> are <c>null</c>.
    /// </returns>
    Task<QueryResult<LinkedEnvelope>> QueryLinksByAnchorAsync(
        LinkQueryDescriptor query,
        DataRange dataRange,
        Ct ct);

    /// <summary>
    /// Counts the distinct source entities reachable from each <c>WhereAny</c> entity in one command.
    /// </summary>
    /// <param name="query">
    /// The link query descriptor. <see cref="LinkQueryDescriptor.WhereEntityIds"/> must be set;
    /// otherwise an <see cref="ArgumentException"/> is thrown. An empty set returns an empty dictionary
    /// without querying the database.
    /// </param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>A count for every requested id, <c>0</c> when it has no links.</returns>
    Task<IReadOnlyDictionary<UuidV7, long>> CountLinksAsync(
        LinkQueryDescriptor query,
        Ct ct);

    /// <summary>
    /// Counts entities matching the specified filter, or all entities if no filter is provided.
    /// </summary>
    /// <param name="entityType">The entity type to count.</param>
    /// <param name="filter">Optional filter expression. If null, counts all entities of the specified type.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The number of matching entities.</returns>
    Task<long> CountAsync(
        EntityType entityType,
        IQueryExpression? filter,
        Ct ct);
}

/// <summary>
/// Defines instance-level operations (outbox processing and purging) that operate across all
/// pools in a storage instance, independent of the ambient logical pool.
/// </summary>
/// <remarks>
/// This type is for usage by Duende Software products, is not supported for end user consumption, and not subject to semantic versioning rules.
/// </remarks>
public interface ICrossPartitionStorage
{

    /// <summary>
    /// Retrieves the oldest page of outbox events for a specific subscription, ordered by sequence number.
    /// The intended usage pattern is: get oldest page → process events → delete them → repeat.
    /// </summary>
    /// <param name="subscriptionName">The subscription name to filter events for.</param>
    /// <param name="count">The maximum number of events to return.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>A page of outbox events and whether more events exist beyond this page.</returns>
    Task<OutboxEventsPage> GetOutboxEventsForSubscriptionAsync(SubscriberName subscriptionName, int count, Ct ct);

    /// <summary>
    /// Deletes outbox events by their message IDs (the store-generated per-row identifiers).
    /// </summary>
    /// <param name="ids">The message IDs of the outbox events to delete.</param>
    /// <param name="ct">Cancellation token.</param>
    Task DeleteOutboxEventsAsync(IReadOnlyList<OutboxEventId> ids, Ct ct);

    /// <summary>
    /// Purges a batch of expired entities atomically. Within a single transaction:
    /// locks expired rows, deletes associated entity links, and deletes expired entities.
    /// </summary>
    /// <param name="batchSize">Max expired entities to process (1–1000).</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>Number of entities deleted.</returns>
    Task<int> PurgeExpiredAsync(int batchSize, Ct ct);

    /// <summary>
    /// Purges all data for the given pool in this storage instance: entities (which cascades to keys
    /// and search_values), entity_links, and outbox_subscriber_queue rows. This affects every
    /// <c>DataCategory</c> stored in this instance for that pool, and only this instance; other
    /// pools and other storage instances are untouched. This is a destructive, irreversible operation.
    /// Deletes are performed in batches to avoid transaction log exhaustion and lock escalation.
    /// Uses a default batch size of 10,000.
    /// </summary>
    /// <param name="poolId">The pool whose data is purged.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>A summary of purged row counts per table.</returns>
    Task<PurgeResult> PurgePoolAsync(PoolId poolId, Ct ct);

    /// <summary>
    /// Purges all data for the given pool in this storage instance: entities (which cascades to keys
    /// and search_values), entity_links, and outbox_subscriber_queue rows. This affects every
    /// <c>DataCategory</c> stored in this instance for that pool, and only this instance; other
    /// pools and other storage instances are untouched. This is a destructive, irreversible operation.
    /// Deletes are performed in batches to avoid transaction log exhaustion and lock escalation.
    /// </summary>
    /// <param name="poolId">The pool whose data is purged.</param>
    /// <param name="batchSize">Maximum number of rows to delete per table per batch iteration.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>A summary of purged row counts per table.</returns>
    Task<PurgeResult> PurgePoolAsync(PoolId poolId, int batchSize, Ct ct);
}
