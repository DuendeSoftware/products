// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.Storage;
using Duende.IdentityServer.DataExtensions;
using Duende.IdentityServer.DataExtensions.Internal.Storage;
using Duende.Storage.Internal;
using Duende.Storage.Internal.Filtering;
using Duende.Storage.Internal.Querying;
using Duende.Storage.Internal.Querying.Sorting;
using Duende.Storage.Internal.Pagination;
using Duende.UserManagement.Internal.Storage;
using Duende.UserManagement.Scim.Internal;
using QueryBuilder = Duende.Storage.Internal.Querying.Query;

namespace Duende.UserManagement.Profiles.Internal.Storage;

/// <summary>
/// Reads users from the store using SCIM filter expressions.
/// Translates SCIM filter strings into platform query expressions using the user's
/// dynamic schema to resolve attribute types.
/// </summary>
#pragma warning disable CA1812 // Avoid uninstantiated internal classes
internal sealed class UserProfileReader(IPartitionedStorageFactory partitionedStorageFactory, ISchemaStore schemaStore)
{
    /// <summary>
    /// Queries users using a SCIM filter expression with page-based pagination and sort support.
    /// </summary>
    /// <param name="filter">
    /// A SCIM filter expression string (e.g., <c>userName eq "john"</c>,
    /// <c>attribute_1 eq true</c>). Pass null or empty to return all users.
    /// </param>
    /// <param name="sortBy">The attribute name to sort by. Pass null for no sorting. An attribute that cannot be resolved throws <see cref="UnsupportedSortAttributeException"/>.</param>
    /// <param name="sortDirection">The sort direction.</param>
    /// <param name="pageNumber">The 1-based page number.</param>
    /// <param name="pageSize">The number of items per page. Clamped to [1, 200].</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>A paged result containing <see cref="UserProfileListItem"/> instances.</returns>
    internal async Task<QueryResult<UserProfileListItem>> QueryAsync(
        string? filter,
        string? sortBy,
        SortDirection sortDirection,
        int pageNumber,
        int pageSize,
        Ct ct)
    {
        // Clamp page parameters
        pageNumber = Math.Max(1, pageNumber);
        pageSize = Math.Clamp(pageSize, 1, 200);
        return await ExecuteQueryAsync(filter, sortBy, sortDirection, DataRange.FromPage(pageNumber, pageSize), ct);
    }

    /// <summary>
    /// Queries users using a SCIM filter expression with explicit data range pagination and sort support.
    /// Use <see cref="DataRange.FromOffset(OffsetSkip?, DataRangeSize?)"/> for SCIM-style offset-based pagination.
    /// </summary>
    /// <param name="filter">A SCIM filter expression string. Pass null or empty to return all users.</param>
    /// <param name="sortBy">The attribute name to sort by. Pass null for no sorting. An attribute that cannot be resolved throws <see cref="UnsupportedSortAttributeException"/>.</param>
    /// <param name="sortDirection">The sort direction.</param>
    /// <param name="dataRange">The data range controlling skip and take. Use <see cref="DataRange.FromOffset(OffsetSkip?, DataRangeSize?)"/> for SCIM offset pagination.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>A paged result containing <see cref="UserProfileListItem"/> instances.</returns>
    internal Task<QueryResult<UserProfileListItem>> QueryAsync(
        string? filter,
        string? sortBy,
        SortDirection sortDirection,
        DataRange dataRange,
        Ct ct) =>
        ExecuteQueryAsync(filter, sortBy, sortDirection, dataRange, ct);

    private async Task<QueryResult<UserProfileListItem>> ExecuteQueryAsync(
        string? filter,
        string? sortBy,
        SortDirection sortDirection,
        DataRange dataRange,
        Ct ct)
    {
        // Note: filtering and sorting only work on attributes that have IsQueryable = true in the schema.
        // Non-indexed attributes are stored only in the entity's JSON payload and cannot be used in
        // filter expressions or sort parameters — attempting to do so throws NotSupportedException.
        var queryPartitionedStorage = await partitionedStorageFactory.GetPartitionedStorageAsync(DataCategoryName.UserManagement, ct);
        var schema = await schemaStore.GetAsync(SchemaId.UserProfile, ct);

        var queryFilter = TranslateFilter(filter, schema.AttributeDefinitions);
        var sort = BuildSortParameter(sortBy, sortDirection, schema.AttributeDefinitions);

        var result = await queryPartitionedStorage.QueryAsync(
            UserProfileDso.EntityType,
            queryFilter,
            sort,
            dataRange,
            ct);

        return result.ConvertTo(e => ToListItem(UserProfileDso.ToCurrent(e.Value), schema, e.CreatedAt, e.LastUpdatedAt));
    }

    private static SortParameter BuildSortParameter(
        string? sortBy,
        SortDirection sortDirection,
        IReadOnlyDictionary<AttributeCode, AttributeDefinition> attributeDefinitions)
    {
        if (string.IsNullOrWhiteSpace(sortBy))
        {
            return SortParameter.Empty;
        }

        var resolver = new AttributeTypeResolver(attributeDefinitions);
        try
        {
            var field = resolver.ResolveField(ScimAttributeName.RemoveSchemaUrn(sortBy, ScimConstants.UserSchemaUrn));
            return new SortParameter(field, sortDirection);
        }
        catch (Duende.IdentityServer.Models.InvalidQueryException ex)
        {
            throw new UnsupportedSortAttributeException(sortBy, ex);
        }
    }

    private static IQueryExpression TranslateFilter(
        string? filter,
        IReadOnlyDictionary<AttributeCode, AttributeDefinition> attributeDefinitions)
    {
        if (string.IsNullOrWhiteSpace(filter))
        {
            return QueryBuilder.All();
        }

        var resolver = new AttributeTypeResolver(attributeDefinitions);
        var translator = new FilterTranslator(resolver);
        var translated = translator.Translate(ScimFilterParser.Parse(filter, ScimConstants.UserSchemaUrn));

        return translated is not null
            ? QueryBuilder.Where(AttributeTypeResolver.RewriteActiveComparisons(translated))
            : QueryBuilder.All();
    }

    private static UserProfileListItem ToListItem(UserProfileDso.V2 dso, IReadOnlyAttributeSchema? schema, DateTimeOffset created, DateTimeOffset lastUpdated)
    {
        var subjectId = UserSubjectId.Load(dso.SubjectId);

        // Build the attributes dictionary from the DSO's schema attributes
        var attributes = new Dictionary<string, object>();

        if (schema is not null)
        {
            foreach (var attrDso in dso.Attributes)
            {
                if (!AttributeCode.TryCreate(attrDso.Name, out var name) ||
                    !schema.AttributeDefinitions.TryGetValue(name, out var definition))
                {
                    continue;
                }

                var value = EavMapper.ConvertValue(attrDso.Value, definition.AttributeType);
                if (value is not null)
                {
                    _ = attributes.TryAdd(definition.Code.Value, value);
                }
            }
        }

        return new UserProfileListItem(subjectId, attributes, dso.IsActive, created, lastUpdated);
    }
}
