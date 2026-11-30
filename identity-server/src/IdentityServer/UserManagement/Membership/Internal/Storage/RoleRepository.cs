// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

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
using Duende.UserManagement.Internal.Storage;
using SearchFieldsBuilder = Duende.Storage.Internal.Querying.SearchFields.SearchFieldsBuilder;

namespace Duende.UserManagement.Membership.Internal.Storage;

#pragma warning disable CA1812 // Avoid uninstantiated internal classes
internal sealed class RoleRepository(IPartitionedStorageFactory partitionedStorageFactory)
{
    internal enum Keys
    {
        RoleName = 1,
        RoleId = 2
    }

    private static class SearchFieldDefinitions
    {
        public static readonly StringField Name = new("Name");
        public static readonly StringField Description = new("Description");
    }

    // Create
    internal async Task<CreateResult> CreateAsync(Role role, Ct ct)
    {
        var partitionedStorage = await partitionedStorageFactory.GetPartitionedStorageAsync(DataCategoryName.UserManagement, ct);
        return await partitionedStorage.CreateAsync(
            role.StoreId,
            ToDso(role),
            GetKeys(role),
            GetSearchFields(role),
            Expiration.NoExpiration,
            [],
            ct);
    }

    // Read by RoleId (DSK lookup)
    internal async Task<(Role Role, int Version, EntityTimestamps Timestamps)?> TryReadAsync(RoleId id, Ct ct)
    {
        var partitionedStorage = await partitionedStorageFactory.GetPartitionedStorageAsync(DataCategoryName.UserManagement, ct);
        var result = await partitionedStorage.TryReadAsync(
            RoleDso.EntityType,
            DataStorageKey.Create(RoleIdDskV1.Create(id)),
            ct);
        return result.Found
            ? (ToEntity(result.Dso, result.Id.Value), result.Version.Value, EntityTimestamps.From(result))
            : null;
    }

    // Read by Name
    internal async Task<(Role Role, int Version, EntityTimestamps Timestamps)?> TryReadAsync(RoleName name, Ct ct)
    {
        var partitionedStorage = await partitionedStorageFactory.GetPartitionedStorageAsync(DataCategoryName.UserManagement, ct);
        var result = await partitionedStorage.TryReadAsync(
            RoleDso.EntityType,
            DataStorageKey.Create(RoleNameDskV1.Create(name)),
            ct);
        return result.Found
            ? (ToEntity(result.Dso, result.Id.Value), result.Version.Value, EntityTimestamps.From(result))
            : null;
    }

    // Update
    internal async Task<UpdateResult> UpdateAsync(Role role, int expectedVersion, Ct ct)
    {
        var partitionedStorage = await partitionedStorageFactory.GetPartitionedStorageAsync(DataCategoryName.UserManagement, ct);
        return await partitionedStorage.UpdateAsync(
            role.StoreId,
            ToDso(role),
            expectedVersion,
            GetKeys(role),
            GetSearchFields(role),
            expiration: null,
            [],
            ct);
    }

    // Delete by RoleId (DSK-based)
    internal async Task<DeleteResult> DeleteAsync(RoleId id, Ct ct)
    {
        var partitionedStorage = await partitionedStorageFactory.GetPartitionedStorageAsync(DataCategoryName.UserManagement, ct);
        return await partitionedStorage.DeleteAsync(
            RoleDso.EntityType,
            DataStorageKey.Create(RoleIdDskV1.Create(id)),
            [],
            ct);
    }

    private const string NoSchemaReason = "Roles have no extended attributes.";

    internal static readonly AdminQueryModel<RoleSortField> QueryModel = new(
        "role",
        new Dictionary<string, Field>
        {
            [RoleQueryFields.Name] = SearchFieldDefinitions.Name,
            [RoleQueryFields.Description] = SearchFieldDefinitions.Description,
        },
        field => field switch
        {
            RoleSortField.Name => SearchFieldDefinitions.Name,
            RoleSortField.Description => SearchFieldDefinitions.Description,
            RoleSortField.Created => SystemFields.CreatedAtField,
            RoleSortField.LastUpdated => SystemFields.LastUpdatedAtField,
            _ => throw new ArgumentOutOfRangeException(nameof(field), field, "Unknown sort field")
        });

    // Query
    internal async Task<QueryResult<(Role Role, EntityTimestamps Timestamps)>> QueryAsync(
        Duende.IdentityServer.Models.FilterBy<RoleFilter>? filterBy,
        Duende.IdentityServer.Models.SortBy<RoleSortField>? sortBy,
        DataRange? range,
        Ct ct)
    {
        var queryPartitionedStorage = await partitionedStorageFactory.GetPartitionedStorageAsync(DataCategoryName.UserManagement, ct);
        var queryFilter = filterBy?.SearchExpressionValue is { } expression
            ? QueryModel.TranslateExpression(expression, schema: null, NoSchemaReason)
            : BuildFilter(filterBy?.FilterValue);
        var sortParam = QueryModel.ResolveSort(sortBy, schema: null, new SortParameter(SearchFieldDefinitions.Name), NoSchemaReason);
        var dataRange = range ?? DataRange.FromPage(1, DataRangeSize.Default);

        var result = await queryPartitionedStorage.QueryAsync(
            RoleDso.EntityType,
            queryFilter,
            sortParam,
            dataRange,
            ct);

        return result.ConvertTo(e => (ToEntity(e.Value), EntityTimestamps.From(e)));
    }

    // Mapping: Entity to DSO
    private static RoleDso.V1 ToDso(Role entity) => new(
        Id: entity.StoreId.Value,
        RoleId: entity.Id.Value,
        Name: entity.Name.Value,
        Description: entity.Description?.Value);

    // Mapping: DSO to Entity (from query results where we only have the DSO)
    private static Role ToEntity(IDataStorageObject dso) => ToEntity(RoleDso.ToCurrent(dso));

    // Mapping: DSO to Entity with known store ID (from get results)
    private static Role ToEntity(IDataStorageObject dso, Guid storeId) => ToEntity(RoleDso.ToCurrent(dso), storeId);

    private static Role ToEntity(RoleDso.V1 dso) =>
        Role.Load(
            UuidV7.From(dso.Id),
            RoleId.Load(dso.RoleId),
            RoleName.Load(dso.Name),
            dso.Description is not null ? RoleDescription.Load(dso.Description) : (RoleDescription?)null);

    private static Role ToEntity(RoleDso.V1 dso, Guid storeId) =>
        Role.Load(
            UuidV7.From(storeId),
            RoleId.Load(dso.RoleId),
            RoleName.Load(dso.Name),
            dso.Description is not null ? RoleDescription.Load(dso.Description) : (RoleDescription?)null);

    // partitionedStorage helpers
    private static IReadOnlyList<DataStorageKey> GetKeys(Role entity) =>
    [
        DataStorageKey.Create(RoleNameDskV1.Create(entity.Name)),
        DataStorageKey.Create(RoleIdDskV1.Create(entity.Id))
    ];

    private static SearchFieldCollection GetSearchFields(Role entity)
    {
        var builder = new SearchFieldsBuilder()
            .Add(SearchFieldDefinitions.Name, entity.Name.Value);

        if (entity.Description is { } description)
        {
            _ = builder.Add(SearchFieldDefinitions.Description, description.Value);
        }

        return builder.Build();
    }

    // Query helpers
    private static IQueryExpression BuildFilter(RoleFilter? filter)
    {
        if (filter is null)
        {
            return AllExpression.Instance;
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
