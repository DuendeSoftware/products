// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.IdentityServer.Internal;
using Duende.Storage;
using Duende.Storage.Internal;
using Duende.Storage.Internal.Operations;
using Duende.Storage.Internal.Pagination;
using Duende.Storage.Internal.Querying;
using Duende.Storage.Internal.Querying.Expressions;
using Duende.Storage.Internal.Querying.Fields;
using Duende.Storage.Internal.Querying.SearchFields;
using Duende.Storage.Internal.Querying.Sorting;
using Duende.UserManagement.Internal.Storage;
using Duende.UserManagement.Scim.Internal;
using SearchFieldsBuilder = Duende.Storage.Internal.Querying.SearchFields.SearchFieldsBuilder;

namespace Duende.UserManagement.Membership.Internal.Storage;

#pragma warning disable CA1812 // Avoid uninstantiated internal classes
internal sealed class GroupRepository(IPartitionedStorageFactory partitionedStorageFactory)
{
    internal enum Keys
    {
        GroupName = 1,
        GroupId = 2
    }

    internal static class SearchFieldDefinitions
    {
        public static readonly StringField Name = new("Name");
        public static readonly StringField Description = new("Description");

        /// <summary>
        /// Case-exact per RFC 7643 §4.2 (<c>externalId</c> is defined as caseExact).
        /// </summary>
        public static readonly StringField ExternalId = new("ExternalId", casing: StringCasing.Sensitive);
    }

    private const string NoSchemaReason = "Groups have no extended attributes.";

    /// <summary>
    /// Groups have no schema, so built-in names (including the system fields <c>created_at</c> and
    /// <c>last_updated_at</c>) are resolved by <see cref="GroupAttributeTypeResolver"/>, the resolver
    /// <see cref="GetSearchFields"/> and SCIM group filters use today, instead of a plain dictionary. This
    /// keeps "unknown group attribute" messages identical to today's.
    /// </summary>
    internal static readonly AdminQueryModel<GroupSortField> QueryModel = new(
        "group",
        new Dictionary<string, Field>(),
        field => field switch
        {
            GroupSortField.Name => SearchFieldDefinitions.Name,
            GroupSortField.Description => SearchFieldDefinitions.Description,
            GroupSortField.Created => SystemFields.CreatedAtField,
            GroupSortField.LastUpdated => SystemFields.LastUpdatedAtField,
            _ => throw new ArgumentOutOfRangeException(nameof(field), field, "Unknown sort field")
        },
        builtInResolver: new GroupAttributeTypeResolver());

    internal async Task<CreateResult> CreateAsync(Group group, Ct ct)
    {
        var partitionedStorage = await partitionedStorageFactory.GetPartitionedStorageAsync(DataCategoryName.UserManagement, ct);
        return await partitionedStorage.CreateAsync(
            group.StoreId,
            ToDso(group),
            GetKeys(group),
            GetSearchFields(group),
            Expiration.NoExpiration,
            [],
            ct);
    }

    internal async Task<(Group Group, int Version, EntityTimestamps Timestamps)?> TryReadAsync(GroupId id, Ct ct)
    {
        var partitionedStorage = await partitionedStorageFactory.GetPartitionedStorageAsync(DataCategoryName.UserManagement, ct);
        var result = await partitionedStorage.TryReadAsync(
            GroupDso.EntityType,
            DataStorageKey.Create(GroupIdDskV1.Create(id)),
            ct);
        return result.Found
            ? (ToEntity(result.Dso, result.Id.Value), result.Version.Value, EntityTimestamps.From(result))
            : null;
    }

    internal async Task<(Group Group, int Version, EntityTimestamps Timestamps)?> TryReadAsync(GroupName name, Ct ct)
    {
        var partitionedStorage = await partitionedStorageFactory.GetPartitionedStorageAsync(DataCategoryName.UserManagement, ct);
        var result = await partitionedStorage.TryReadAsync(
            GroupDso.EntityType,
            DataStorageKey.Create(GroupNameDskV1.Create(name)),
            ct);
        return result.Found
            ? (ToEntity(result.Dso, result.Id.Value), result.Version.Value, EntityTimestamps.From(result))
            : null;
    }

    internal async Task<UpdateResult> UpdateAsync(Group group, int expectedVersion, Ct ct)
    {
        var partitionedStorage = await partitionedStorageFactory.GetPartitionedStorageAsync(DataCategoryName.UserManagement, ct);
        return await partitionedStorage.UpdateAsync(
            group.StoreId,
            ToDso(group),
            expectedVersion,
            GetKeys(group),
            GetSearchFields(group),
            expiration: null,
            [],
            ct);
    }

    internal async Task<DeleteResult> DeleteAsync(GroupId id, Ct ct)
    {
        var partitionedStorage = await partitionedStorageFactory.GetPartitionedStorageAsync(DataCategoryName.UserManagement, ct);
        return await partitionedStorage.DeleteAsync(
            GroupDso.EntityType,
            DataStorageKey.Create(GroupIdDskV1.Create(id)),
            [],
            ct);
    }

    /// <summary>
    /// Creates a group and establishes member links atomically in a single batch.
    /// The <paramref name="userUuids"/> must be pre-resolved UserDso UUIDs.
    /// </summary>
    internal async Task<BatchResult> CreateWithMembersAsync(
        Group group,
        IReadOnlyList<UuidV7> userUuids,
        IReadOnlyList<CreateOperation> usersToCreate,
        Ct ct)
    {
        var partitionedStorage = await partitionedStorageFactory.GetPartitionedStorageAsync(DataCategoryName.UserManagement, ct);
        var groupUuid = group.StoreId;

        var ops = new List<IStorageOperation>
        {
            CreateOperation.For(groupUuid, ToDso(group), GetKeys(group), GetSearchFields(group), Expiration.NoExpiration)
        };

        ops.AddRange(usersToCreate);

        foreach (var userUuid in userUuids)
        {
            ops.Add(LinkOperation.For(MembershipLinkDefinitions.MembershipGroup, userUuid, groupUuid));
        }

        return await partitionedStorage.ExecuteBatchAsync(ops, [], ct);
    }

    /// <summary>
    /// Updates a group and applies membership changes atomically in a single batch.
    /// Pass empty collections for <paramref name="linksToAdd"/> / <paramref name="linksToRemove"/>
    /// when only the entity or only the links need to change.
    /// </summary>
    internal async Task<BatchResult> UpdateWithMembershipChangesAsync(
        Group group,
        int expectedVersion,
        IReadOnlyList<UuidV7> linksToAdd,
        IReadOnlyList<UuidV7> linksToRemove,
        IReadOnlyList<CreateOperation> usersToCreate,
        Ct ct)
    {
        var partitionedStorage = await partitionedStorageFactory.GetPartitionedStorageAsync(DataCategoryName.UserManagement, ct);
        var groupUuid = group.StoreId;

        var ops = new List<IStorageOperation>
        {
            UpdateOperation.For(groupUuid, ToDso(group), expectedVersion, GetKeys(group), GetSearchFields(group), expiration: null)
        };

        ops.AddRange(usersToCreate);

        foreach (var userUuid in linksToRemove)
        {
            ops.Add(UnlinkOperation.For(MembershipLinkDefinitions.MembershipGroup, userUuid, groupUuid));
        }

        foreach (var userUuid in linksToAdd)
        {
            ops.Add(LinkOperation.For(MembershipLinkDefinitions.MembershipGroup, userUuid, groupUuid));
        }

        return await partitionedStorage.ExecuteBatchAsync(ops, [], ct);
    }

    /// <summary>
    /// Applies membership link changes atomically without modifying the group entity.
    /// </summary>
    internal async Task<BatchResult> UpdateMembershipAsync(
        UuidV7 groupStoreId,
        IReadOnlyList<UuidV7> linksToAdd,
        IReadOnlyList<UuidV7> linksToRemove,
        Ct ct)
    {
        var partitionedStorage = await partitionedStorageFactory.GetPartitionedStorageAsync(DataCategoryName.UserManagement, ct);

        var ops = new List<IStorageOperation>();

        foreach (var userUuid in linksToRemove)
        {
            ops.Add(UnlinkOperation.For(MembershipLinkDefinitions.MembershipGroup, userUuid, groupStoreId));
        }

        foreach (var userUuid in linksToAdd)
        {
            ops.Add(LinkOperation.For(MembershipLinkDefinitions.MembershipGroup, userUuid, groupStoreId));
        }

        if (ops.Count == 0)
        {
            return BatchResult.Successful(0);
        }

        return await partitionedStorage.ExecuteBatchAsync(ops, [], ct);
    }

    internal async Task<QueryResult<(Group Group, EntityTimestamps Timestamps)>> QueryAsync(
        Duende.IdentityServer.Models.FilterBy<GroupFilter>? filterBy,
        Duende.IdentityServer.Models.SortBy<GroupSortField>? sortBy,
        DataRange? range,
        Ct ct)
    {
        var queryPartitionedStorage = await partitionedStorageFactory.GetPartitionedStorageAsync(DataCategoryName.UserManagement, ct);

        IQueryExpression queryFilter;
        if (filterBy?.SearchExpressionValue is { } expression)
        {
            queryFilter = QueryModel.TranslateExpression(
                expression,
                schema: null,
                NoSchemaReason,
                text => ScimFilterParser.Parse(text, ScimConstants.GroupSchemaUrn));
        }
        else
        {
            queryFilter = BuildFilter(filterBy?.FilterValue);
        }

        var defaultSort = range?.TokenValue is not null
            ? SortParameter.Empty
            : new SortParameter(SearchFieldDefinitions.Name);
        var sortParam = QueryModel.ResolveSort(sortBy, schema: null, defaultSort, NoSchemaReason);
        var dataRange = range ?? DataRange.FromPage(1, DataRangeSize.Default);

        var result = await queryPartitionedStorage.QueryAsync(
            GroupDso.EntityType,
            queryFilter,
            sortParam,
            dataRange,
            ct);

        return result.ConvertTo(e => (ToEntity(e.Value), EntityTimestamps.From(e)));
    }

    private static GroupDso.V2 ToDso(Group entity) => new(
        Id: entity.StoreId.Value,
        GroupId: entity.Id.Value,
        Name: entity.Name.Value,
        Description: entity.Description?.Value,
        ExternalId: entity.ExternalId?.Value);

    private static Group ToEntity(IDataStorageObject dso) => ToEntity(GroupDso.ToCurrent(dso));

    private static Group ToEntity(IDataStorageObject dso, Guid storeId) => ToEntity(GroupDso.ToCurrent(dso), storeId);

    private static Group ToEntity(GroupDso.V2 dso) =>
        Group.Load(
            UuidV7.From(dso.Id),
            GroupId.Load(dso.GroupId),
            GroupName.Load(dso.Name),
            dso.Description is not null ? GroupDescription.Load(dso.Description) : (GroupDescription?)null,
            dso.ExternalId is not null ? GroupExternalId.Load(dso.ExternalId) : (GroupExternalId?)null);

    private static Group ToEntity(GroupDso.V2 dso, Guid storeId) =>
        Group.Load(
            UuidV7.From(storeId),
            GroupId.Load(dso.GroupId),
            GroupName.Load(dso.Name),
            dso.Description is not null ? GroupDescription.Load(dso.Description) : (GroupDescription?)null,
            dso.ExternalId is not null ? GroupExternalId.Load(dso.ExternalId) : (GroupExternalId?)null);

    private static IReadOnlyList<DataStorageKey> GetKeys(Group entity) =>
    [
        DataStorageKey.Create(GroupNameDskV1.Create(entity.Name)),
        DataStorageKey.Create(GroupIdDskV1.Create(entity.Id))
    ];

    private static SearchFieldCollection GetSearchFields(Group entity)
    {
        var builder = new SearchFieldsBuilder()
            .Add(SearchFieldDefinitions.Name, entity.Name.Value);

        if (entity.Description is { } description)
        {
            _ = builder.Add(SearchFieldDefinitions.Description, description.Value);
        }

        if (entity.ExternalId is { } externalId)
        {
            _ = builder.Add(SearchFieldDefinitions.ExternalId, externalId.Value);
        }

        return builder.Build();
    }

    private static IQueryExpression BuildFilter(GroupFilter? filter) =>
        BuildPropertyFilter(filter) switch
        {
            null => AllExpression.Instance,
            { } propertyFilter => propertyFilter
        };

    private static IQueryFilterExpression? BuildPropertyFilter(GroupFilter? filter)
    {
        if (filter is null)
        {
            return null;
        }

        var expressions = new List<IQueryFilterExpression>();

        if (!string.IsNullOrWhiteSpace(filter.Name))
        {
            expressions.Add(SearchFieldDefinitions.Name.Contains(filter.Name));
        }

        if (!string.IsNullOrWhiteSpace(filter.Description))
        {
            expressions.Add(SearchFieldDefinitions.Description.Contains(filter.Description));
        }

        if (expressions.Count == 0)
        {
            return null;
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
